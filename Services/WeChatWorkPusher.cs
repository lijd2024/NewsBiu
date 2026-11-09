using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NewsBiu.Configuration;

namespace NewsBiu.Services;

public sealed class WeChatWorkPusher
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _http;
    private readonly WeChatWorkOptions _options;
    private readonly ILogger<WeChatWorkPusher> _logger;

    public WeChatWorkPusher(HttpClient http, IOptions<WeChatWorkOptions> options, ILogger<WeChatWorkPusher> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.WebhookUrl)
        && !_options.WebhookUrl.Contains("YOUR", StringComparison.OrdinalIgnoreCase)
        && _options.WebhookUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    public async Task<bool> SendMarkdownAsync(string content, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            _logger.LogError("企业微信 Webhook 未配置（WeChatWork:WebhookUrl）");
            return false;
        }

        var payload = new WeChatPayload { Markdown = new WeChatMarkdown { Content = content } };
        var json = JsonSerializer.Serialize(payload, s_json);
        var maxRetries = Math.Max(1, _options.MaxRetries);

        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                using var response = await _http.PostAsync(
                    _options.WebhookUrl,
                    new StringContent(json, Encoding.UTF8, "application/json"),
                    ct);
                var body = await response.Content.ReadAsStringAsync(ct);
                var result = TryDeserialize(body);

                if (response.IsSuccessStatusCode && result is { ErrCode: 0 })
                {
                    return true;
                }

                _logger.LogWarning(
                    "企业微信推送失败：HTTP {Status} errcode={ErrCode} errmsg={ErrMsg}（第 {Attempt}/{Max} 次）",
                    (int)response.StatusCode,
                    result?.ErrCode,
                    result?.ErrMsg ?? Truncate(body),
                    attempt,
                    maxRetries);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "企业微信推送异常：{Message}（第 {Attempt}/{Max} 次）",
                    ex.Message,
                    attempt,
                    maxRetries);
            }

            if (attempt < maxRetries)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }

        return false;
    }

    private static WeChatResponse? TryDeserialize(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<WeChatResponse>(body, s_json);
        }
        catch
        {
            return null;
        }
    }

    private static string Truncate(string value)
        => value.Length <= 200 ? value : value[..200] + "…";
}

internal sealed class WeChatPayload
{
    [JsonPropertyName("msgtype")]
    public string MsgType { get; set; } = "markdown";

    [JsonPropertyName("markdown")]
    public WeChatMarkdown Markdown { get; set; } = new();
}

internal sealed class WeChatMarkdown
{
    [JsonPropertyName("content")]
    public string Content { get; set; } = "";
}

internal sealed class WeChatResponse
{
    [JsonPropertyName("errcode")]
    public int? ErrCode { get; set; }

    [JsonPropertyName("errmsg")]
    public string? ErrMsg { get; set; }
}
