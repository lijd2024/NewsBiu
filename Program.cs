using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NewsBiu.Configuration;
using NewsBiu.Services;

namespace NewsBiu;

internal static class Program
{
    internal static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
        }

        var cli = CliArgs.Parse(args);
        if (cli.ShowHelp)
        {
            PrintHelp();
            return 0;
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
        });
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        builder.Services.Configure<NewsNowOptions>(builder.Configuration.GetSection(NewsNowOptions.SectionName));
        builder.Services.Configure<WeChatWorkOptions>(builder.Configuration.GetSection(WeChatWorkOptions.SectionName));
        builder.Services.Configure<IncrementalOptions>(builder.Configuration.GetSection(IncrementalOptions.SectionName));
        builder.Services.Configure<RunOptions>(builder.Configuration.GetSection(RunOptions.SectionName));
        builder.Services.Configure<AppOptions>(builder.Configuration.GetSection(AppOptions.SectionName));

        var newsNow = builder.Configuration.GetSection(NewsNowOptions.SectionName).Get<NewsNowOptions>() ?? new();
        var timeout = TimeSpan.FromSeconds(Math.Clamp(newsNow.TimeoutSeconds, 5, 300));

        builder.Services.AddSingleton(_ =>
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AutomaticDecompression = DecompressionMethods.All,
            };
            return new HttpClient(handler) { Timeout = timeout };
        });
        builder.Services.AddSingleton<NewsNowClient>();
        builder.Services.AddSingleton<StateStore>();
        builder.Services.AddSingleton<MarkdownBuilder>();
        builder.Services.AddSingleton<WeChatWorkPusher>();
        builder.Services.AddSingleton<PushPipeline>();

        using var host = builder.Build();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("NewsBiu");

        if (cli.Reset)
        {
            var state = host.Services.GetRequiredService<StateStore>();
            state.Reset();
            logger.LogInformation("增量状态已清空：{Path}", state.ResolvedPath);
            return 0;
        }

        if (cli.TestWeChat)
        {
            var pusher = host.Services.GetRequiredService<WeChatWorkPusher>();
            if (!pusher.IsConfigured)
            {
                logger.LogError("企业微信 Webhook 未配置（WeChatWork:WebhookUrl）");
                return 2;
            }

            var content = $"## 📰 NewsBiu 测试消息\n> {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}\n\n企业微信推送配置成功。";
            var ok = await pusher.SendMarkdownAsync(content, CancellationToken.None);
            logger.LogInformation("{Result}", ok ? "测试消息发送成功" : "测试消息发送失败");
            return ok ? 0 : 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var runOptions = host.Services.GetRequiredService<IOptions<RunOptions>>().Value;
        var loop = cli.Loop ?? runOptions.LoopMode;
        var intervalMinutes = Math.Max(1, runOptions.LoopIntervalMinutes);
        var pipeline = host.Services.GetRequiredService<PushPipeline>();
        var exitCode = 0;

        while (true)
        {
            try
            {
                exitCode = await pipeline.RunAsync(cli.DryRun, cli.SourceOverride, cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (!loop || cts.IsCancellationRequested)
            {
                break;
            }

            logger.LogInformation("循环模式：{Minutes} 分钟后进行下一轮", intervalMinutes);
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return exitCode;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            NewsBiu - 将 NewsNow 新闻增量推送到企业微信

            用法: NewsBiu [选项]

            选项:
              --once              单次运行（默认，适合计划任务/定时器）
              --loop, -l          循环运行，间隔为 Run:LoopIntervalMinutes（默认 30 分钟）
              --dry-run           仅获取并预览推送内容，不推送、不保存状态
              --sources id1,id2   临时覆盖配置文件中的新闻源
              --test-wechat       发送一条测试消息验证企业微信配置
              --reset             清空增量状态文件（下次运行视为首次）
              --help, -h          显示本帮助

            配置: appsettings.json，支持环境变量覆盖（如 WeChatWork__WebhookUrl）
            """);
    }
}

internal sealed class CliArgs
{
    public bool? Loop { get; private set; }

    public bool DryRun { get; private set; }

    public bool Reset { get; private set; }

    public bool TestWeChat { get; private set; }

    public bool ShowHelp { get; private set; }

    public IReadOnlyList<string>? SourceOverride { get; private set; }

    public static CliArgs Parse(string[] args)
    {
        var result = new CliArgs();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--loop":
                case "-l":
                    result.Loop = true;
                    break;
                case "--once":
                    result.Loop = false;
                    break;
                case "--dry-run":
                    result.DryRun = true;
                    break;
                case "--reset":
                    result.Reset = true;
                    break;
                case "--test-wechat":
                    result.TestWeChat = true;
                    break;
                case "--help":
                case "-h":
                    result.ShowHelp = true;
                    break;
                case "--sources" when i + 1 < args.Length:
                    result.SourceOverride = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    break;
                default:
                    Console.Error.WriteLine($"未知参数：{args[i]}（使用 --help 查看帮助）");
                    break;
            }
        }

        return result;
    }
}
