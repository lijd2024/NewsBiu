# NewsBiu

将 [NewsNow](https://newsnow.busiyi.world) 数据源的新闻**增量**推送到**企业微信群机器人**的 .NET 控制台程序。

数据获取思路参考 [TrendRadar](https://github.com/sansan0/TrendRadar)，做了简化：只做「每天获取最新新闻 → 增量去重 → 推送企业微信」这一件事，不依赖 AI 分析、不依赖数据库。

## 功能

- 从 NewsNow 获取可配置的新闻源，三个栏目对应站点三个页面、独立配置：
  - **实时**（[/c/realtime](https://newsnow.busiyi.world/c/realtime)）：财联社电报、华尔街见闻快讯、金十、IT之家等快讯类
  - **最热**（[首页](https://newsnow.busiyi.world)）：微博、百度、知乎、爱奇艺等热榜类
  - **更新**（[/c/updated](https://newsnow.busiyi.world/c/updated)）：freebuf、hackernews、kaopu 等官方更新列表
- 推送消息按栏目分组渲染，支持跨栏目去重（同一源多处配置只推一次）
- 基于本地状态文件的增量去重，只推送**没推过**的新闻
- 24 小时回看窗口，过滤陈旧新闻
- 企业微信 markdown 消息推送，超长自动分批（4096 字节限制）
- 推送失败自动重试；失败时不保存状态，下一轮自动补发
- 首次运行只记录基线不推送（可关），避免首次推送海量旧闻
- 单次运行 / 循环运行两种模式，适配计划任务或常驻部署

## 快速开始

要求 .NET 10 SDK。

```bash
git clone <repo> && cd NewsBiu
dotnet build -c Release

# 1. 配置企业微信 Webhook（见下节）
# 2. 验证推送链路
dotnet run -c Release -- --test-wechat
# 3. 预览会推送的内容（不真正推送）
dotnet run -c Release -- --dry-run
# 4. 正式运行（首次只记录基线）
dotnet run -c Release --
```

## 配置

编辑 `appsettings.json`（支持 `//` 注释）：

| 节 | 键 | 说明 | 默认 |
|---|---|---|---|
| `NewsNow` | `BaseUrl` | NewsNow 站点地址 | `https://newsnow.busiyi.world` |
| | `Realtime` / `Hottest` / `Updated` | 三个栏目各自独立配置：`Name` 为推送消息中的栏目标题（默认 ⚡ 实时 / 🔥 最热 / 🔄 更新），`Sources` 为该栏目的新闻源列表（`Id` 必填、`Name` 为显示名） | 各 3 个源 |
| | `TimeoutSeconds` / `MaxRetries` | HTTP 超时与重试 | 30 / 3 |
| `WeChatWork` | `WebhookUrl` | 企业微信机器人 Webhook 地址 | 空 |
| | `MaxBytesPerMessage` | 单条消息字节上限（微信限制 4096） | 3800 |
| | `BatchIntervalMs` | 分批发送间隔（机器人限 20 条/分钟） | 3500 |
| `Incremental` | `StateFilePath` | 增量状态文件路径（相对路径基于程序目录） | `state.json` |
| | `LookbackHours` | 只推送该时间窗内发布的新闻（无时间戳的热榜源不受限） | 24 |
| | `KeepStateDays` | 已推送 ID 的保留天数，过期自动清理 | 7 |
| | `FirstRunSeedOnly` | 首次运行仅记录基线不推送 | true |
| `Run` | `LoopMode` | 常驻循环模式 | false |
| | `LoopIntervalMinutes` | 循环间隔分钟数 | 30 |
| `App` | `PushWhenNoNews` | 无新闻时也发一条提示 | false |
| | `MaxTitleLength` | 标题最大长度（超长截断） | 60 |

### 企业微信 Webhook 配置

在群里：右键群 → 设置 → 添加群机器人 → 复制 Webhook 地址（形如 `https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=xxx`）。

三种注入方式任选（避免把 key 提交进仓库）：

```bash
# 1. 环境变量
export WeChatWork__WebhookUrl="https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=xxx"

# 2. appsettings.Production.json（已加入 .gitignore）
echo '{ "WeChatWork": { "WebhookUrl": "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=xxx" } }' > appsettings.Production.json

# 3. 直接填入 appsettings.json（自用机器可接受）
```

## 可用新闻源 ID

三个栏目对应 NewsNow 三个页面，源可自由放入任一栏目（同一源多处配置只会推送一次）。完整目录也写在 `appsettings.json` 注释中。

### ⚡ 实时（`Realtime`，对应 /c/realtime）

| ID | 名称 |
|---|---|
| `cls-telegraph` | 财联社电报 |
| `wallstreetcn-quick` | 华尔街见闻快讯 |
| `jin10` | 金十数据 |
| `ithome` | IT之家 |
| `zaobao` | 联合早报 |
| `aihot` | AI热榜 |
| `gelonghui` | 格隆汇 |
| `fastbull-express` | 法布财经快讯 |
| `dongqiudi` | 懂球帝 |
| `pcbeta-windows11` | 远景论坛 Win11 |

### 🔥 最热（`Hottest`，对应首页）

| ID | 名称 |
|---|---|
| `weibo` / `baidu` / `douyin` / `toutiao` / `zhihu` | 微博 / 百度 / 抖音 / 头条 / 知乎 |
| `thepaper` / `ifeng` / `tencent-hot` / `bilibili-hot-search` / `tieba` | 澎湃 / 凤凰 / 腾讯新闻 / B站热搜 / 贴吧 |
| `iqiyi-hot-ranklist` / `qqvideo-tv-hotsearch` / `douban` | 爱奇艺 / 腾讯视频 / 豆瓣电影 |
| `xueqiu-hotstock` / `cls-hot` / `wallstreetcn-hot` | 雪球热股 / 财联社热门 / 华尔街见闻最热 |
| `hackernews` / `producthunt` / `sspai` / `juejin` / `nowcoder` | HN / PH / 少数派 / 掘金 / 牛客 |
| `hupu` / `steam` / `coolapk` / `freebuf` / `chongbuluo-hot` | 虎扑 / Steam / 酷安 / Freebuf / 虫部落 |
| `github-trending-today` | GitHub Trending |

### 🔄 更新（`Updated`，对应 /c/updated，NewsNow 官方更新列表）

`freebuf`、`hackernews`、`kaopu`、`pcbeta-windows11`、`sputniknewscn`、`aihot`、`dongqiudi`、`producthunt`

### 其他源（可放入任一栏目）

`solidot`、`cankaoxiaoxi` 参考消息、`v2ex-share`、`chongbuluo-latest`、`mktnews-flash`、`wallstreetcn-news`、`fastbull-news`、`cls-depth` 财联社深度

注意：`36kr`、`kuaishou`、`linuxdo`、`bilibili-hot-video`/`bilibili-ranking` 等源在该部署被禁用（服务端 500），请勿配置。

## 推送效果

企业微信群里收到的 markdown 消息（超长自动分批，跨批带「续」标记）：

```
## 📰 NewsBiu 新闻增量
> 2026-11-09 12:58 · 3 个栏目 · 8 个来源 · 202 条新增
### ⚡ 实时（90 条新增）
**财联社电报（30 条新增）**
1. [明新旭腾：水性超纤产品已进入量产阶段](https://www.cls.cn/detail/2528735) <font color="comment">12:38</font>
2. ...
**华尔街见闻快讯（30 条新增）**
1. ...
### 🔥 最热（62 条新增）
**微博热点（30 条新增）**
1. ...
### 🔄 更新（50 条新增）
**Hacker News（20 条新增）**
1. ...
```

## 命令

```
NewsBiu                 # 单次运行（配合计划任务）
NewsBiu --loop          # 常驻循环，间隔 Run:LoopIntervalMinutes
NewsBiu --dry-run       # 只获取并预览，不推送、不保存状态
NewsBiu --sources a,b   # 临时覆盖配置中的新闻源
NewsBiu --test-wechat   # 发送测试消息验证 webhook
NewsBiu --reset         # 清空增量状态（下次运行视为首次）
NewsBiu --help
```

退出码：`0` 成功，`1` 配置错误，`2` 推送失败（状态未保存，下轮自动补发）。

## 部署

### 发布

```bash
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
# publish/NewsBiu.exe + appsettings.json 即可拷贝部署（机器需安装 .NET 10 运行时）
# 自包含部署（目标机器无需运行时）：
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

### Windows 计划任务（推荐，每天推送）

```powershell
$act = New-ScheduledTaskAction -Execute 'D:\Apps\NewsBiu\NewsBiu.exe' -WorkingDirectory 'D:\Apps\NewsBiu'
$trg = New-ScheduledTaskTrigger -Daily -At '09:00'
Register-ScheduledTask -TaskName 'NewsBiu' -Action $act -Trigger $trg
```

配合日志重定向可再包一层 bat：`NewsBiu.exe >> run.log 2>&1`

### Linux systemd（循环常驻）

```ini
# /etc/systemd/system/newsbiu.service
[Unit]
Description=NewsBiu news pusher

[Service]
WorkingDirectory=/opt/newsbiu
Environment=WeChatWork__WebhookUrl=https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=xxx
ExecStart=/opt/newsbiu/NewsBiu --loop
Restart=always

[Install]
WantedBy=multi-user.target
```

## 增量原理

1. 每次运行先调 `POST /api/s/entire` 批量取各源缓存，失败的源自动退回 `GET /api/s?id=x` 逐个获取（带重试）
2. 与状态文件中已见过的新闻 ID 对比，得出本轮新增；同一源配置在多个栏目时只推送一次
3. 有 `pubDate` 的源只保留 `LookbackHours` 窗口内的新闻；热榜类源（无时间戳）纯按 ID 去重
4. 新增新闻按「栏目 → 来源」两级分组渲染为 markdown，按 4096 字节限制拆批推送
5. 全部推送成功才落盘状态；失败则保留旧状态，下一轮重发（宁可重复、不可漏发）
6. 状态文件自动清理超过 `KeepStateDays` 的记录

## 说明

- NewsNow 是第三方公益部署，请合理控制拉取频率（循环间隔建议 ≥ 10 分钟）
- 推荐通过环境变量或 `appsettings.Production.json` 保管 Webhook key，二者均已在 `.gitignore` 中排除
