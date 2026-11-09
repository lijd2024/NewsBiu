using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NewsBiu.Configuration;
using NewsBiu.Models;

namespace NewsBiu.Services;

public sealed class NewsNowClient
{
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 NewsBiu/1.0";

    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly HttpClient _http;
    private readonly NewsNowOptions _options;
    private readonly ILogger<NewsNowClient> _logger;

    public NewsNowClient(HttpClient http, IOptions<NewsNowOptions> options, ILogger<NewsNowClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public async Task<Dictionary<string, List<SourceItem>>> FetchAllAsync(IReadOnlyList<string> sourceIds, CancellationToken ct)
    {
        var result = new Dictionary<string, List<SourceItem>>();
        var baseUri = _options.BaseUrl.TrimEnd('/');

        try
        {
            var body = JsonSerializer.Serialize(new { sources = sourceIds });
            using var response = await _http.PostAsync(
                $"{baseUri}/api/s/entire",
                new StringContent(body, Encoding.UTF8, "application/json"),
                ct);
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync(ct);
                var list = JsonSerializer.Deserialize<List<SourceResponse>>(json, s_json);
                if (list is not null)
                {
                    foreach (var entry in list)
                    {
                        if (!string.IsNullOrEmpty(entry.Id) && entry.Items is { Count: > 0 })
                        {
                            result[entry.Id] = entry.Items;
                        }
                    }
                }
            }
            _logger.LogInformation("批量接口获取 {Count}/{Total} 个源", result.Count, sourceIds.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("批量接口失败，改为逐个获取：{Message}", ex.Message);
        }

        var missing = sourceIds.Where(id => !result.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            using var semaphore = new SemaphoreSlim(4);
            var tasks = missing.Select(id => FetchOneIntoAsync(id, result, semaphore, ct)).ToArray();
            await Task.WhenAll(tasks);
        }

        return result;
    }

    private async Task FetchOneIntoAsync(string id, Dictionary<string, List<SourceItem>> result, SemaphoreSlim semaphore, CancellationToken ct)
    {
        await semaphore.WaitAsync(ct);
        try
        {
            var items = await FetchOneAsync(id, ct);
            if (items is not null)
            {
                lock (result)
                {
                    result[id] = items;
                }
            }
        }
        finally
        {
            semaphore.Release();
        }
    }

    private async Task<List<SourceItem>?> FetchOneAsync(string id, CancellationToken ct)
    {
        var baseUri = _options.BaseUrl.TrimEnd('/');
        var maxRetries = Math.Max(1, _options.MaxRetries);
        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                using var response = await _http.GetAsync($"{baseUri}/api/s?id={Uri.EscapeDataString(id)}", ct);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(ct);
                    var data = JsonSerializer.Deserialize<SourceResponse>(json, s_json);
                    if (data?.Items is not null)
                    {
                        return data.Items;
                    }
                }
                else
                {
                    _logger.LogWarning("源 {Id} 返回 HTTP {Status}（第 {Attempt}/{Max} 次）", id, (int)response.StatusCode, attempt, maxRetries);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("源 {Id} 请求异常：{Message}（第 {Attempt}/{Max} 次）", id, ex.Message, attempt, maxRetries);
            }

            if (attempt < maxRetries)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
            }
        }

        _logger.LogError("源 {Id} 获取失败（已重试 {Max} 次）", id, maxRetries);
        return null;
    }
}
