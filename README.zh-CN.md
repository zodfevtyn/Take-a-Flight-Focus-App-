# TakeAFlight

**把专注时间，变成一段抵达。**

TakeAFlight 是一款原生 Windows 专注计时应用。它把一次专注会话变成一段飞行：选择出发地和目的地，查询临近出发时间，沿大圆航线观察飞机前进，并在抵达后把机票与航程收入个人飞行护照。

[English](README.md) · [地图自定义指南](docs/MAP_CUSTOMIZATION.md) · [数据与第三方声明](src/TakeAFlight.App/Assets/DATA_SOURCES.txt)

![TakeAFlight 主界面](docs/images/home.png)

## 主要特性

- **原生 Windows 体验** — 基于 .NET 8 与 WPF，采用 Windows 11 圆角窗口、macOS 风格红绿灯、连续曲率面板和细腻动效。
- **层叠航班卡组** — 最近航程像一叠登机牌：更早的航班在顶部逐层露出航司与航班号，更晚的航班在底部露出薄边；卡组底部固定距侧栏 16px，窗口变高时自动增加中间卡片。
- **沉浸式飞行地图** — 全窗口 MapLibre 地图，包含地球放大开场、视口内加权航线、随机起飞飞机，以及 SkiaSharp 离线地球降级方案。
- **全球地点搜索** — 支持国家、城市、机场名称、IATA、ICAO、GPS 和地方代码；结果按真实直飞航线过滤，并支持国家／城市／机场交叉匹配。
- **先确认航线，再查询时间** — 国家或城市会先解析为具体机场对，再查询临近航班时间；国家和城市支持 A–Z 正序、倒序。
- **专注即飞行** — 选定航线后生成登机牌，飞行页显示实时进度，抵达后自动记录到护照。
- **随时间变化的主题** — 根据航班所处地方时切换白天、黄金时刻、蓝调时刻和夜晚配色。
- **本地航司图标** — 43 套航司图标随应用打包，支持深色变体；缺失时自动降级为代码徽章。
- **常驻性能浮层** — 右上角实时显示 WPF 渲染 FPS、单帧耗时和最近 12 秒波动曲线。
- **离线核心可用** — 机场、航线、图标和降级地球均随应用打包；在线矢量底图需要网络。

## 使用流程

1. 选择专注时长和期望出发时间。
2. 将出发地、目的地选择为国家、城市或机场。
3. 应用查询本地无向航线图，列出可直达的机场对。
4. 确认航线，再查询离线演示时间或可选的 AirLabs 实时航班。
5. 开始专注，飞机沿大圆航线飞行并显示已飞进度。
6. 会话结束后，机票和航程距离保存到本地护照。

内置航线表是静态快照，不是实时航班表。离线时间仅用于演示或估算，不可用于真实出行决策。

## 技术栈

| 模块 | 技术 |
|---|---|
| 应用 | C# / .NET 8 / WPF |
| 地图渲染 | WebView2 中的 MapLibre GL JS 6.20.0 |
| WebView2 | Microsoft.Web.WebView2 1.0.4370.26 |
| 离线地球 | SkiaSharp 2.88.9 / SkiaSharp.Views.WPF 2.88.9 |
| 在线底图 | 基于 OpenStreetMap 的 OpenFreeMap 矢量瓦片 |
| 投影与航线 | Globe / Mercator 平滑过渡、大圆插值 |
| 本地数据 | 嵌入式文本资源与随包 JSON |
| 可选实时数据 | AirLabs Schedules API，用户自带 Key |
| 密钥存储 | Windows DPAPI，通过 `ProtectedData` 加密 |
| 航司图标 | Soaring Symbols 0.6.1，本地转换为 PNG |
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
| [Natural Earth](https://www.naturalearthdata.com/about/terms-of-use/) | 离线地球陆地轮廓 | Public domain |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | 离线地球渲染 | MIT |
| [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) | WPF 地图合成宿主 | MIT |
| [Soaring Symbols](https://github.com/soaring-symbols/soaring-symbols) | 航司 Logo 与元数据 | 代码／数据 MIT；航司商标归各公司所有 |
| [AirLabs](https://airlabs.co/docs/) | 可选实时航班查询 | 遵循 AirLabs API 条款，需要用户提供 Key |

当前内置数据快照：

- **86,418** 个机场与起降点
- **3,416** 个有机场航线记录的机场
- **19,235** 条唯一无向直飞航线对
- **43** 套本地航司图标

完整声明见 [DATA_SOURCES.txt](src/TakeAFlight.App/Assets/DATA_SOURCES.txt)，其中也包含 Soaring Symbols 的授权与商标免责声明。

## 项目结构

```text
TakeAFlight/
├─ src/
│  └─ TakeAFlight.App/
│     ├─ Assets/
│     │  ├─ Airlines/       本地航司 PNG 图标与授权文件
│     │  ├─ Map/            MapLibre HTML、CSS、JS 与授权
│     │  └─ WorldData/      生成的机场与航线数据
│     ├─ Models/            航班、地点与航线模型
│     ├─ Services/          搜索、目录、数据访问与 API
│     ├─ Rendering/         SkiaSharp 地球与几何算法
│     ├─ ViewModels/        专注与飞行状态
│     ├─ MainWindow.xaml    WPF 主界面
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
- 航司 PNG 资源可通过 `tools/build_airline_icons.mjs` 重新生成。

原始 `data/` 目录和下载的图标包已被 Git 忽略；正常构建所需的生成资源位于 `src/TakeAFlight.App/Assets/`，并已提交到仓库。

## 隐私与离线行为

- 专注历史、最近航线和设置保存在 `%LOCALAPPDATA%\TakeAFlight`。
- 可选 AirLabs Key 使用 Windows DPAPI 为当前用户加密。
- 航司图标和全球航线数据均从本地加载，运行时不会请求图标 CDN。
- 在线地图会访问 OpenFreeMap；无网络时继续使用内置地球。
- 不需要账号，也不进行云同步。

## 已知限制

- 全球航线图是 2026-11-29 的静态快照，不保证当前实际运营情况。
- 离线航班时间仅用于演示或估算。接入 AirLabs 并填写自己的 Key 后可查询实时航班，但受免费套餐限制。
- 矢量地图需要 WebView2 和网络连接。
- 航司图标尚未覆盖所有公司，缺失时显示紧凑的代码徽章。
- 渲染浮层测量的是 WPF 渲染循环，不是 WebView2 地图内部 FPS。
- 当前仅支持 Windows x64。

## 第三方商标

航空公司名称、Logo 与涂装归各自权利人所有，仅用于识别，不代表获得背书。商业分发前请查阅对应品牌的商标与媒体使用规范。
