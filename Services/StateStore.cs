using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NewsBiu.Configuration;

namespace NewsBiu.Services;

public sealed class SeenEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("seenAtUtc")]
    public DateTime SeenAtUtc { get; set; }
}

public sealed class SourceState
{
    [JsonPropertyName("seen")]
    public List<SeenEntry> Seen { get; set; } = [];
}

public sealed class StateFile
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("lastRunUtc")]
    public DateTime? LastRunUtc { get; set; }

    [JsonPropertyName("sources")]
    public Dictionary<string, SourceState> Sources { get; set; } = [];
}

public sealed class StateStore
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IncrementalOptions _options;
    private readonly ILogger<StateStore> _logger;
    private readonly string _path;
    private StateFile _file;

    public StateStore(IOptions<IncrementalOptions> options, ILogger<StateStore> logger)
    {
        _options = options.Value;
        _logger = logger;
        _path = ResolvePath(_options.StateFilePath);
        _file = Load();
    }

    public string ResolvedPath => _path;

    public bool IsFirstRun(string sourceId) => !_file.Sources.ContainsKey(sourceId);

    public HashSet<string> GetSeenIds(string sourceId)
        => _file.Sources.TryGetValue(sourceId, out var state)
            ? [.. state.Seen.Select(e => e.Id)]
            : [];

    public void MarkSeen(string sourceId, IEnumerable<string> keys)
    {
        if (!_file.Sources.TryGetValue(sourceId, out var state))
        {
            state = new SourceState();
            _file.Sources[sourceId] = state;
        }

        var existing = state.Seen.Select(e => e.Id).ToHashSet();
        var now = DateTime.UtcNow;
        foreach (var key in keys)
        {
            if (existing.Add(key))
            {
                state.Seen.Add(new SeenEntry { Id = key, SeenAtUtc = now });
            }
        }
    }

    public void Save(DateTimeOffset runAt)
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, _options.KeepStateDays));
            foreach (var state in _file.Sources.Values)
            {
                state.Seen.RemoveAll(e => e.SeenAtUtc < cutoff);
                if (state.Seen.Count > 20000)
                {
                    state.Seen = state.Seen.Skip(state.Seen.Count - 20000).ToList();
                }
            }

            _file.LastRunUtc = runAt.UtcDateTime;
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_file, s_json));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存状态文件失败：{Path}", _path);
        }
    }

    public void Reset()
    {
        _file = new StateFile();
        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "删除状态文件失败：{Path}", _path);
        }
    }

    private StateFile Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new StateFile();
            }

            var file = JsonSerializer.Deserialize<StateFile>(File.ReadAllText(_path), s_json);
            return file ?? new StateFile();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "状态文件读取失败，已重置：{Path}", _path);
            try
            {
                if (File.Exists(_path))
                {
                    File.Copy(_path, _path + ".corrupt.bak", overwrite: true);
                }
            }
            catch
            {
            }
            return new StateFile();
        }
    }

    private static string ResolvePath(string path)
        => Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
}
