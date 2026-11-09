namespace NewsBiu.Configuration;

public sealed class AppOptions
{
    public const string SectionName = "App";

    public bool PushWhenNoNews { get; set; }

    public int MaxTitleLength { get; set; } = 60;
}

public sealed class NewsNowOptions
{
    public const string SectionName = "NewsNow";

    public string BaseUrl { get; set; } = "https://newsnow.busiyi.world";

    public int TimeoutSeconds { get; set; } = 30;

    public int MaxRetries { get; set; } = 3;

    public ColumnConfig Realtime { get; set; } = new();

    public ColumnConfig Hottest { get; set; } = new();

    public ColumnConfig Updated { get; set; } = new();
}

public sealed class ColumnConfig
{
    public string? Name { get; set; }

    public List<SourceConfig> Sources { get; set; } = [];
}

public sealed class SourceConfig
{
    public string Id { get; set; } = "";

    public string? Name { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name!;
}

public sealed class WeChatWorkOptions
{
    public const string SectionName = "WeChatWork";

    public string WebhookUrl { get; set; } = "";

    public int MaxBytesPerMessage { get; set; } = 3800;

    public int BatchIntervalMs { get; set; } = 3500;

    public int MaxRetries { get; set; } = 3;
}

public sealed class IncrementalOptions
{
    public const string SectionName = "Incremental";

    public string StateFilePath { get; set; } = "state.json";

    public int LookbackHours { get; set; } = 24;

    public int KeepStateDays { get; set; } = 7;

    public bool FirstRunSeedOnly { get; set; } = true;
}

public sealed class RunOptions
{
    public const string SectionName = "Run";

    public bool LoopMode { get; set; }

    public int LoopIntervalMinutes { get; set; } = 30;
}
