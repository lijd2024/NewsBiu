using System.Text;
using NewsBiu.Models;

namespace NewsBiu.Services;

public sealed class NewsGroup
{
    public required string SourceName { get; init; }

    public required IReadOnlyList<SourceItem> Items { get; init; }
}

public sealed class MarkdownBuilder
{
    private const int MessageHeaderReserveBytes = 220;

    public List<string> BuildBatches(IReadOnlyList<NewsGroup> groups, DateTimeOffset now, int maxBytes, int maxTitleLength)
    {
        var limit = Math.Clamp(maxBytes, 1000, 4000);
        var budget = limit - MessageHeaderReserveBytes;
        var totalItems = groups.Sum(g => g.Items.Count);
        var time = now.ToString("yyyy-MM-dd HH:mm");

        var batches = new List<List<string>>();
        var current = new List<string>();
        var currentBytes = 0;

        foreach (var group in groups)
        {
            var groupHeader = $"### {group.SourceName}（{group.Items.Count} 条新增）";
            var firstInGroup = true;
            for (var i = 0; i < group.Items.Count; i++)
            {
                var line = ItemLine(group.Items[i], i + 1, maxTitleLength, now);
                var piece = firstInGroup ? $"{groupHeader}\n{line}" : line;
                var pieceBytes = Encoding.UTF8.GetByteCount(piece);
                var separatorBytes = currentBytes > 0 ? 2 : 0;

                if (currentBytes > 0 && currentBytes + separatorBytes + pieceBytes > budget)
                {
                    batches.Add(current);
                    current = new List<string>();
                    currentBytes = 0;
                    if (!firstInGroup)
                    {
                        piece = $"### {group.SourceName}（续）\n{line}";
                        pieceBytes = Encoding.UTF8.GetByteCount(piece);
                    }
                    separatorBytes = 0;
                }

                current.Add(piece);
                currentBytes += (currentBytes > 0 ? 2 : 0) + pieceBytes;
                firstInGroup = false;
            }
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        var messages = new List<string>();
        for (var i = 0; i < batches.Count; i++)
        {
            var header = i == 0
                ? $"## 📰 NewsBiu 新闻增量\n> {time} · {groups.Count} 个来源 · {totalItems} 条新增"
                : $"## 📰 NewsBiu 新闻增量（{i + 1}/{batches.Count}）";
            messages.Add(header + "\n" + string.Join("\n\n", batches[i]));
        }

        return messages;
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
