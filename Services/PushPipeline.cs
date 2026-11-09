using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NewsBiu.Configuration;
using NewsBiu.Models;

namespace NewsBiu.Services;

public sealed class PushPipeline
{
    private readonly NewsNowClient _client;
    private readonly StateStore _state;
    private readonly MarkdownBuilder _builder;
    private readonly WeChatWorkPusher _pusher;
    private readonly IOptions<NewsNowOptions> _newsNow;
    private readonly IOptions<WeChatWorkOptions> _wechat;
    private readonly IOptions<IncrementalOptions> _incremental;
    private readonly IOptions<AppOptions> _app;
    private readonly ILogger<PushPipeline> _logger;

    public PushPipeline(
        NewsNowClient client,
        StateStore state,
        MarkdownBuilder builder,
        WeChatWorkPusher pusher,
        IOptions<NewsNowOptions> newsNow,
        IOptions<WeChatWorkOptions> wechat,
        IOptions<IncrementalOptions> incremental,
        IOptions<AppOptions> app,
        ILogger<PushPipeline> logger)
    {
        _client = client;
        _state = state;
        _builder = builder;
        _pusher = pusher;
        _newsNow = newsNow;
        _wechat = wechat;
        _incremental = incremental;
        _app = app;
        _logger = logger;
    }

    public async Task<int> RunAsync(bool dryRun, IReadOnlyList<string>? sourceOverride, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var columns = ResolveColumns(sourceOverride);
        var allSourceIds = columns
            .SelectMany(c => c.Sources)
            .Select(s => s.Id)
            .Distinct()
            .ToList();
        if (allSourceIds.Count == 0)
        {
            _logger.LogError("未配置任何新闻源，请检查 appsettings.json 的 NewsNow:Realtime/Hottest/Updated");
            return 1;
        }

        if (!dryRun && !_pusher.IsConfigured)
        {
            _logger.LogWarning("企业微信 Webhook 未配置，本轮按 dry-run 执行（不推送、不保存状态）");
            dryRun = true;
        }

        var inc = _incremental.Value;
        var app = _app.Value;
        var now = DateTimeOffset.Now;
        var cutoff = now.AddHours(-Math.Max(1, inc.LookbackHours));

        _logger.LogInformation("开始运行：{Columns} 个栏目 {Sources} 个新闻源，回看 {Hours} 小时，状态文件 {Path}",
            columns.Count, allSourceIds.Count, inc.LookbackHours, _state.ResolvedPath);

        var fetched = await _client.FetchAllAsync(allSourceIds, ct);

        var runCollected = new Dictionary<string, HashSet<string>>();
        var newsColumns = new List<NewsColumn>();
        foreach (var column in columns)
        {
            var groups = new List<NewsGroup>();
            var columnNewCount = 0;
            foreach (var source in column.Sources)
            {
                if (!fetched.TryGetValue(source.Id, out var items) || items.Count == 0)
                {
                    _logger.LogWarning("源 {Name}（{Id}）本轮获取失败或为空，跳过", source.DisplayName, source.Id);
                    continue;
                }

                var seen = _state.GetSeenIds(source.Id);
                if (!runCollected.TryGetValue(source.Id, out var collected))
                {
                    collected = [];
                    runCollected[source.Id] = collected;
                }

                var fresh = new List<(SourceItem Item, string Key)>();
                foreach (var item in items)
                {
                    if (string.IsNullOrWhiteSpace(item.Title))
                    {
                        continue;
                    }

                    var key = ItemKey(item);
                    if (!seen.Contains(key) && !collected.Contains(key))
                    {
                        fresh.Add((item, key));
                    }
                }

                var toPush = fresh
                    .Where(f => !f.Item.PubDate.HasValue || f.Item.PubDate.Value >= cutoff)
                    .ToList();

                if (_state.IsFirstRun(source.Id) && inc.FirstRunSeedOnly)
                {
                    _logger.LogInformation("源 {Name}：首次运行，记录 {Total} 条基线，不推送", source.DisplayName, items.Count);
                }
                else if (toPush.Count > 0)
                {
                    groups.Add(new NewsGroup { SourceName = source.DisplayName, Items = toPush.Select(f => f.Item).ToList() });
                    columnNewCount += toPush.Count;
                    _logger.LogInformation("源 {Name}：共 {Total} 条，新增 {New} 条", source.DisplayName, items.Count, toPush.Count);
                }
                else
                {
                    _logger.LogInformation("源 {Name}：共 {Total} 条，无新增", source.DisplayName, items.Count);
                }

                if (!dryRun)
                {
                    _state.MarkSeen(source.Id, fresh.Select(f => f.Key));
                }

                foreach (var f in fresh)
                {
                    collected.Add(f.Key);
                }
            }

            if (groups.Count > 0)
            {
                newsColumns.Add(new NewsColumn { ColumnName = column.DisplayName, Groups = groups });
                if (column.DisplayName is not null)
                {
                    _logger.LogInformation("栏目 {Column}：{Sources} 个来源，新增 {Count} 条", column.DisplayName, groups.Count, columnNewCount);
                }
            }
        }

        var newItemCount = newsColumns.SelectMany(c => c.Groups).Sum(g => g.Items.Count);
        if (newItemCount == 0)
        {
            _logger.LogInformation("本轮无新增新闻");
            if (!dryRun)
            {
                if (app.PushWhenNoNews)
                {
                    await _pusher.SendMarkdownAsync(BuildNoNewsMessage(now), ct);
                }

                _state.Save(now);
            }

            _logger.LogInformation("运行完成，耗时 {Seconds:F1} 秒", sw.Elapsed.TotalSeconds);
            return 0;
        }

        var batches = _builder.BuildBatches(newsColumns, now, _wechat.Value.MaxBytesPerMessage, app.MaxTitleLength);
        _logger.LogInformation("共 {Count} 条新增，拆分为 {Batches} 条消息", newItemCount, batches.Count);

        if (dryRun)
        {
            for (var i = 0; i < batches.Count; i++)
            {
                Console.WriteLine($"\n──────── 预览消息 {i + 1}/{batches.Count}（{Encoding.UTF8.GetByteCount(batches[i])} 字节）────────");
                Console.WriteLine(batches[i]);
            }

            Console.WriteLine("\n──────── dry-run：未推送、未保存状态 ────────");
            _logger.LogInformation("运行完成，耗时 {Seconds:F1} 秒", sw.Elapsed.TotalSeconds);
            return 0;
        }

        var allOk = true;
        for (var i = 0; i < batches.Count; i++)
        {
            var ok = await _pusher.SendMarkdownAsync(batches[i], ct);
            if (!ok)
            {
                allOk = false;
                break;
            }

            if (i < batches.Count - 1)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, _wechat.Value.BatchIntervalMs)), ct);
            }
        }

        if (allOk)
        {
            _state.Save(now);
            _logger.LogInformation("推送成功并已保存状态，耗时 {Seconds:F1} 秒", sw.Elapsed.TotalSeconds);
            return 0;
        }

        _logger.LogError("推送失败，状态未保存，下一轮将重新推送本轮新闻");
        return 2;
    }

    private IReadOnlyList<ColumnSources> ResolveColumns(IReadOnlyList<string>? sourceOverride)
    {
        if (sourceOverride is { Count: > 0 })
        {
            var sources = sourceOverride
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => new SourceConfig { Id = id })
                .ToList();
            return [new ColumnSources(null, sources)];
        }

        var options = _newsNow.Value;
        return
        [
            new(options.Realtime.Name ?? "⚡ 实时", Valid(options.Realtime.Sources)),
            new(options.Hottest.Name ?? "🔥 最热", Valid(options.Hottest.Sources)),
            new(options.Updated.Name ?? "🔄 更新", Valid(options.Updated.Sources)),
        ];
    }

    private static List<SourceConfig> Valid(List<SourceConfig> sources)
        => sources.Where(s => !string.IsNullOrWhiteSpace(s.Id)).ToList();

    private static string ItemKey(SourceItem item)
    {
        if (!string.IsNullOrEmpty(item.Id))
        {
            return item.Id!;
        }

        var raw = $"{item.Title}|{item.Url ?? item.MobileUrl ?? ""}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }

    private static string BuildNoNewsMessage(DateTimeOffset now)
        => $"## 📰 NewsBiu 新闻增量\n> {now:yyyy-MM-dd HH:mm}\n\n本轮无新增新闻。";

    private sealed record ColumnSources(string? DisplayName, IReadOnlyList<SourceConfig> Sources);
}
