# TakeAFlight

**把专注时间，变成一段抵达。**

TakeAFlight 是一款原生 Windows 专注计时应用。它把一次专注会话变成一段飞行：选择出发地和目的地，查询临近出发时间，沿大圆航线观察飞机前进，并在抵达后把机票与航程收入个人飞行护照。

[English](README.md) · [地图自定义指南](docs/MAP_CUSTOMIZATION.md) · [数据与第三方声明](src/TakeAFlight.App/Assets/DATA_SOURCES.txt)

![TakeAFlight 主界面](docs/images/home.png)

## 主要特性

- **原生 Windows 体验** — 基于 .NET 8 与 WPF，采用 Windows 11 圆角窗口、macOS 风格红绿灯、连续曲率面板和细腻动效。
- **层叠航班卡片** — 最近航班卡组底部距侧栏 16 px，窗口变高时显示更多完整卡片。搜索结果沿用层叠滚动，并提供独立的航班选择和 Start 按钮。
- **沉浸式飞行地图** — 全窗口 MapLibre 地图，包含地球放大开场、视口内加权航线、随机起飞飞机，以及 SkiaSharp 离线地球降级方案。
- **全球地点选择** — 可按首字母浏览国家、城市和机场，也可按名称、IATA、ICAO、GPS 或地方代码搜索。地图会预览已选的两端，并在搜索后绘制航线。
- **直飞航班搜索** — 国家和城市会解析为具体机场对。可从内置历史航班中选一趟，也可使用自己的 AirLabs Key 查询实时航班。
- **专注即飞行** — 选定航线后生成登机牌，飞行页显示实时进度，抵达后自动记录到护照。
- **随时间变化的主题** — 根据航班所处地方时切换白天、黄金时刻、蓝调时刻和夜晚配色。
- **本地航司图标** — 内置 173 套航司图标或 Logo，可用时显示深色变体，其他航司显示代码徽章。
- **性能浮层** — 分别显示 WPF 渲染循环和 WebView2 地图的 FPS，两条曲线使用不同颜色，并显示 WPF 帧耗时。
- **离线核心可用** — 机场、直飞航线、历史航班、航司图标和离线地球均随应用打包。在线矢量底图需要网络。

## 使用流程

1. 选择专注时长和期望出发时间。
2. 将出发地、目的地选择为国家、城市或机场。
3. 点击 **Search flights**，查看直飞机场对的可用航班。
4. 选中航班卡片后点击 **Start**，或双击卡片开始。
5. 专注期间可查看飞机沿大圆航线飞行的进度。
6. 会话结束后，机票和航程距离保存到本地护照。

离线搜索优先展示有记录的历史班次，其余结果可使用演示班表或估算时间。这些数据用于专注会话，无法确认当前运营情况。

## 技术栈

| 模块 | 技术 |
|---|---|
| 应用 | C# / .NET 8 / WPF |
| 地图渲染 | WebView2 中的 MapLibre GL JS 6.20.0 |
| WebView2 | Microsoft.Web.WebView2 1.0.4370.26 |
| 离线地球 | SkiaSharp 2.88.9 / SkiaSharp.Views.WPF 2.88.9 |
| 在线底图 | 基于 OpenStreetMap 的 OpenFreeMap 矢量瓦片 |
| 投影与航线 | Globe / Mercator 平滑过渡、大圆插值 |
| 本地数据 | 嵌入式文本、压缩航班快照与随包 JSON |
| 可选实时数据 | AirLabs Schedules API，用户自带 Key |
| 密钥存储 | Windows DPAPI，通过 `ProtectedData` 加密 |
| 航司图标 | Soaring Symbols 0.6.2，本地转换为 PNG |
| 字体 | 优先使用已安装的 SF Pro / SF Mono，降级为 Segoe UI / Consolas |

应用没有打包 SF 商业字体文件。

## 快速开始

### 环境要求

- Windows 10 或 Windows 11，x64
- 源码构建需要 .NET 8 SDK
- 在线矢量地图需要 Microsoft Edge WebView2 Runtime
- 建议启用硬件加速 GPU

### 构建并运行

```bash
git clone https://github.com/zodfevtyn/Take-a-Flight-Focus-App-.git
cd Take-a-Flight-Focus-App-
dotnet restore TakeAFlight.sln
dotnet build TakeAFlight.sln -c Release
dotnet run --project src/TakeAFlight.App/TakeAFlight.App.csproj -c Release
```

如果 WebView2 不可用，应用会继续使用内置 SkiaSharp 地球作为降级方案。

日常重建可运行 `powershell -ExecutionPolicy Bypass -File .\tools\build-app.ps1`。脚本会在 `artifacts/app-a/` 和 `artifacts/app-b/` 之间轮换，并打印 EXE 路径。

### 运行测试

```bash
dotnet run --project tests/TakeAFlight.Tests/TakeAFlight.Tests.csproj -c Release
```

测试覆盖航班目录、全球机场与航线数据、地点搜索、跨层级航线解析、航司图标查询、几何算法、主题和 UI 几何。

### 发布单文件版本

```bash
dotnet publish src/TakeAFlight.App/TakeAFlight.App.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -o artifacts/publish
```

发布结果写入已被 Git 忽略的 `artifacts/` 目录。

## 数据与资源

| 资源 | 用途 | 授权／声明 |
|---|---|---|
| [OurAirports](https://davidmegginson.github.io/ourairports-data/) | 全球机场与国家数据 | Public domain |
| [OpenFlights](https://openflights.org/data.html) | 静态直飞航线图与机场查询 | Open Database License，ODbL |
| [OpenFreeMap](https://openfreemap.org/) | 在线矢量瓦片 | 免费瓦片服务；地图数据 © OpenStreetMap contributors，ODbL |
| [OpenStreetMap](https://www.openstreetmap.org/copyright) | 基础地图数据 | ODbL 1.0 |
| [MapLibre GL JS](https://maplibre.org/) | 矢量地图渲染 | BSD-3-Clause |
| [Natural Earth](https://www.naturalearthdata.com/about/terms-of-use/) | 地球轮廓及国家和地区高亮 | Public domain |
| 香港国际机场、美国 BTS、巴西 ANAC | 离线历史航班 | 来源和快照日期见 [DATA_SOURCES.txt](src/TakeAFlight.App/Assets/DATA_SOURCES.txt) |
| [Mictronics Aircraft Database](https://github.com/Mictronics/aircraft-database) | 按美国 BTS 的飞机注册号匹配机型 | Open Data Commons Attribution License 1.0 |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | 离线地球渲染 | MIT |
| [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) | WPF 地图合成宿主 | MIT |
| [Soaring Symbols](https://github.com/soaring-symbols/soaring-symbols) | 航司 Logo 与元数据 | 代码／数据 MIT；航司商标归各公司所有 |
| [AirLabs](https://airlabs.co/docs/) | 可选实时航班查询 | 遵循 AirLabs API 条款，需要用户提供 Key |

当前内置数据快照：

- **86,418** 个机场与起降点
- **3,416** 个有机场航线记录的机场
- **19,235** 条唯一无向直飞航线对
- **49,447** 条历史航班记录，覆盖 **7,118** 个单向机场对
- **44,305** 条美国航班记录匹配了机型
- **173** 套本地航司图标或 Logo

完整声明见 [DATA_SOURCES.txt](src/TakeAFlight.App/Assets/DATA_SOURCES.txt)，其中也包含 Soaring Symbols 的授权与商标免责声明。

## 项目结构

```text
TakeAFlight/
├─ src/
│  └─ TakeAFlight.App/
│     ├─ Assets/
│     │  ├─ Airlines/       本地航司 PNG 图标与授权文件
│     │  ├─ Map/            MapLibre HTML、CSS、JS 与授权
│     │  └─ WorldData/      机场、航线、国家与地区边界及历史航班
│     ├─ Models/            航班、地点与航线模型
│     ├─ Services/          搜索、目录、数据访问与 API
│     ├─ Rendering/         SkiaSharp 地球与几何算法
│     ├─ ViewModels/        专注与飞行状态
│     ├─ MainWindow.xaml    WPF 主界面
│     ├─ AirportPicker      国家、城市和机场选择
│     ├─ FlightSearchResults  航班选择与 Start
│     ├─ FlightTicketCard   登机牌样式的航班卡片
│     ├─ RecentFlightsPanel 可拖拽的层叠航班卡组
│     └─ RenderStatsOverlay FPS 与帧耗时浮层
├─ tests/TakeAFlight.Tests/
├─ tools/                   数据与航司图标生成脚本
└─ docs/
   ├─ MAP_CUSTOMIZATION.md
   └─ images/home.png
```

## 自定义

- 地图颜色、图层、标签、投影与性能参数见 [MAP_CUSTOMIZATION.md](docs/MAP_CUSTOMIZATION.md)。
- 主题色板位于 `src/TakeAFlight.App/Services/TimeTheme.cs`。
- 环境航线抽取与地图动画位于 `src/TakeAFlight.App/Assets/Map/app.js`。
- 全球机场和航线数据可通过 `tools/build_world_data.py` 重新生成。
- 航司 PNG 可通过 `tools/build_airline_icons.mjs` 重新生成，配色可通过 `tools/build_airline_colors.py` 重新生成。
- 历史航班数据可用 `tools/build_flight_snapshot.py` 从准备好的源文件重新生成。

`data/` 下的原始下载文件和仅供本地使用的素材已由 Git 忽略。仓库包含正常构建所需的生成资源。

## 隐私与离线行为

- 专注历史、最近航线和设置保存在 `%LOCALAPPDATA%\TakeAFlight`。
- 可选 AirLabs Key 使用 Windows DPAPI 为当前用户加密。
- 航司图标和全球航线数据均从本地加载，运行时不会请求图标 CDN。
- 在线地图会访问 OpenFreeMap；无网络时继续使用内置地球。
- 不需要账号，也不进行云同步。

## 已知限制

- 全球航线图是 2026-11-29 的静态快照，不保证当前实际运营情况。
- 历史班表目前覆盖美国国内航班、涉及巴西的航班和香港客运航班。香港来源提供 HKG 一端的时间，另一端时间和飞行时长为估算。
- 有数据时显示机型。来自演示目录的参考机型带 `≈`。
- 按国家或城市搜索最多返回 100 条结果。实时搜索需要自备 AirLabs Key，并受套餐限制。
- 矢量地图需要 WebView2 和网络连接。
- 航司图标尚未覆盖所有公司，缺失时显示紧凑的代码徽章。
- 当前仅支持 Windows x64。

## 第三方商标

航空公司名称、Logo 与涂装归各自权利人所有，仅用于识别，不代表获得背书。商业分发前请查阅对应品牌的商标与媒体使用规范。
