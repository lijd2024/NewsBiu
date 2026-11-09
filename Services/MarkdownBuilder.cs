using System.Text;
using NewsBiu.Models;

namespace NewsBiu.Services;

public sealed class NewsGroup
{
    public required string SourceName { get; init; }

    public required IReadOnlyList<SourceItem> Items { get; init; }
}

public sealed class NewsColumn
{
    public string? ColumnName { get; init; }

    public required IReadOnlyList<NewsGroup> Groups { get; init; }
}

public sealed class MarkdownBuilder
{
    private const int MessageHeaderReserveBytes = 240;

    private readonly record struct Line(string? Column, string Source, string Text);

    public List<string> BuildBatches(IReadOnlyList<NewsColumn> columns, DateTimeOffset now, int maxBytes, int maxTitleLength)
    {
        var limit = Math.Clamp(maxBytes, 1000, 4000);
        var budget = limit - MessageHeaderReserveBytes;
        var totalItems = columns.SelectMany(c => c.Groups).Sum(g => g.Items.Count);
        var sourceCount = columns.Sum(c => c.Groups.Count);
        var columnCount = columns.Count(c => c.ColumnName is not null && c.Groups.Count > 0);
        var time = now.ToString("yyyy-MM-dd HH:mm");

        var sourceItemCounts = new Dictionary<string, int>();
        var columnItemCounts = new Dictionary<string, int>();
        var lines = new List<Line>();
        foreach (var column in columns)
        {
            foreach (var group in column.Groups)
            {
                for (var i = 0; i < group.Items.Count; i++)
                {
                    lines.Add(new Line(column.ColumnName, group.SourceName, ItemLine(group.Items[i], i + 1, maxTitleLength, now)));
                }

                sourceItemCounts[group.SourceName] = group.Items.Count;
                if (column.ColumnName is not null)
                {
                    columnItemCounts[column.ColumnName] = columnItemCounts.GetValueOrDefault(column.ColumnName) + group.Items.Count;
                }
            }
        }

        var batches = new List<List<string>>();
        var current = new List<string>();
        var currentBytes = 0;
        string? colInBatch = null;
        (string? Col, string Src)? srcInBatch = null;
        var colEmitted = new HashSet<string>();
        var srcEmitted = new HashSet<(string?, string)>();

        foreach (var line in lines)
        {
            var piece = BuildPiece(line, colInBatch, srcInBatch, colEmitted, srcEmitted, sourceItemCounts, columnItemCounts);
            var pieceBytes = Encoding.UTF8.GetByteCount(piece);
            var separatorBytes = currentBytes > 0 ? 2 : 0;

            if (currentBytes > 0 && currentBytes + separatorBytes + pieceBytes > budget)
            {
                batches.Add(current);
                current = new List<string>();
                currentBytes = 0;
                colInBatch = null;
                srcInBatch = null;
                piece = BuildPiece(line, null, null, colEmitted, srcEmitted, sourceItemCounts, columnItemCounts);
                pieceBytes = Encoding.UTF8.GetByteCount(piece);
                separatorBytes = 0;
            }

            current.Add(piece);
            currentBytes += (currentBytes > 0 ? 2 : 0) + pieceBytes;
            if (line.Column is not null)
            {
                colEmitted.Add(line.Column);
                colInBatch = line.Column;
            }

            srcEmitted.Add((line.Column, line.Source));
            srcInBatch = (line.Column, line.Source);
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        var messages = new List<string>();
        for (var i = 0; i < batches.Count; i++)
        {
            var summary = columnCount > 0
                ? $"{time} · {columnCount} 个栏目 · {sourceCount} 个来源 · {totalItems} 条新增"
                : $"{time} · {sourceCount} 个来源 · {totalItems} 条新增";
            var header = i == 0
                ? $"## 📰 NewsBiu 新闻增量\n> {summary}"
                : $"## 📰 NewsBiu 新闻增量（{i + 1}/{batches.Count}）";
            messages.Add(header + "\n" + string.Join("\n\n", batches[i]));
        }

        return messages;
    }

    private static string BuildPiece(
        Line line,
        string? colInBatch,
        (string? Col, string Src)? srcInBatch,
        HashSet<string> colEmitted,
        HashSet<(string?, string)> srcEmitted,
        Dictionary<string, int> sourceItemCounts,
        Dictionary<string, int> columnItemCounts)
    {
        var text = line.Text;

        var needSource = srcInBatch is null || srcInBatch.Value.Col != line.Column || srcInBatch.Value.Src != line.Source;
        if (needSource)
        {
            var continued = srcEmitted.Contains((line.Column, line.Source));
            var title = continued
                ? $"{line.Source}（续）"
                : $"{line.Source}（{sourceItemCounts[line.Source]} 条新增）";
            text = $"**{title}**\n{text}";
        }

        var needColumn = line.Column is not null && colInBatch != line.Column;
        if (needColumn)
        {
            var continued = colEmitted.Contains(line.Column!);
            var title = continued
                ? $"{line.Column}（续）"
                : $"{line.Column}（{columnItemCounts[line.Column]} 条新增）";
            text = $"### {title}\n{text}";
        }

        return text;
    }

    private static string ItemLine(SourceItem item, int index, int maxTitleLength, DateTimeOffset now)
    {
        var title = CleanTitle(item.Title, maxTitleLength);
        var url = item.Url ?? item.MobileUrl;
        var text = string.IsNullOrEmpty(url) ? title : $"[{title}]({url})";
        if (item.PubDate.HasValue)
        {
            var local = item.PubDate.Value.ToLocalTime();
            var label = local.Date == now.Date ? local.ToString("HH:mm") : local.ToString("MM-dd HH:mm");
            text += $" <font color=\"comment\">{label}</font>";
        }

        return $"{index}. {text}";
    }

    private static string CleanTitle(string title, int maxTitleLength)
    {
        var chars = title.Where(c => c is not '\n' and not '\r' and not '\t').ToArray();
        var text = new string(chars).Trim();
        if (text.Length > maxTitleLength)
        {
            text = text[..maxTitleLength].TrimEnd() + "…";
        }

        return text
            .Replace('[', '【')
            .Replace(']', '】')
            .Replace('<', '＜')
            .Replace('>', '＞');
    }
}
