# TakeAFlight 地图样式自定义清单

## 当前基线

- 渲染引擎：MapLibre GL JS 6.20.0，随应用打包。
- 数据源：OpenFreeMap 矢量瓦片，底层数据来自 OpenStreetMap。
- 当前基础样式：白天 `Liberty`，夜间 `Dark`。
- 投影：低缩放 Globe，高缩放 Mercator，中间平滑过渡。
- 主题：界面色板同步修改海洋、陆地、边界、标签与航线颜色。
- 归因：`© OpenFreeMap · © OpenStreetMap contributors`。
- 地图铺满整个窗口，WPF 侧边栏与飞行信息覆盖在地图上；相机 padding 让首页中心位于侧边栏右侧，飞行页中心位于底部信息区上方。
- 首页航线常驻，仅在整条航线离开视口后回收；地图每 11 秒缓慢漂移一次。
- Ambient 航线从当前视口内随机抽取最多 100 个有航线机场，再按 OpenFlights 航线频次的平方加权抽取无向直飞航线，包含国内航线。
- 全球机场数据包含 86,418 个机场/起降点；有航线的 3,416 个机场在 zoom 4.5 后显示为小圆点并支持悬浮代码，其他机场在 zoom 8 的城市级细节中才显示。飞行页自动隐藏机场标记。
- 全球 19,235 条无向直飞航线对作为本地静态图数据准备，首页按视口与频次抽取显示。

## 可自定义项

### 1. 基础地图颜色

通过各图层的 `paint` 属性调整：

- 海洋：`background-color`、`water.fill-color`
- 陆地与绿地：`landcover_*`、`landuse_*` 的 `fill-color`
- 行政边界：`boundary_*` 的 `line-color`、`line-width`、`line-opacity`
- 道路：`transportation_*` 的 `line-color`、`line-width`、`line-dasharray`
- 建筑：`building` 的 `fill-color`、`fill-opacity`、`fill-outline-color`
- 地名与 POI：`text-color`、`text-halo-color`、`text-halo-width`
- 航线：`line-color`、`line-width`、`line-opacity`、`line-dasharray`
- 飞机：SDF 图标的 `icon-color`、`icon-size`、`icon-opacity`

### 2. 字体与标签

- 字体栈：`text-font`
- 字号：`text-size`
- 颜色：`text-color`
- 描边：`text-halo-color`、`text-halo-width`、`text-halo-blur`
- 偏移与旋转：`text-offset`、`text-rotation-alignment`
- 避让：`text-allow-overlap`、`text-ignore-placement`
- 字符集：Glyph URL 模板或本地 `font-faces`

注意：SF Pro / SF Mono 为 Apple 商业字体。当前演示版将 SF 字体文件嵌入应用以保证离线一致渲染，字体授权与再分发限制见 `src/TakeAFlight.App/Assets/Fonts/NOTICE.txt`；对外发布前请确认授权，或改用 Inter、Noto Sans 等开源字体。

### 3. 图标与符号

- 支持 Sprite、PNG、SVG 与程序化 SDF。
- SDF 图标可使用 `icon-color` 动态着色。
- 可调整图标大小、旋转、锚点、重叠与放置策略。
- 当前飞机图标由代码生成，不依赖外部图片。

### 4. 缩放层级与细节

- 国家级边界、省州边界、城市、 district、道路、POI 可按 `minzoom` / `maxzoom` 分级显示。
- 可用 `filter` 按要素属性筛选。
- 可用 `line-width`、`circle-radius`、`text-size` 的 zoom 表达式实现平滑缩放。
- 可隐藏低价值图层以提升性能。

### 5. 投影与镜头

- Globe / Mercator 自适应投影。
- 开场镜头、中心点、缩放、俯仰、旋转与缓动曲线。
- 后续可加入地形、建筑挤出、天空与雾效。

### 6. 性能

- WebView2 默认启用 GPU 硬件加速，并传入 `--force_high_performance_gpu`、D3D11 与 GPU 光栅化参数，优先使用高性能显卡。
- 控制 `maxzoom` 与可见图层数量。
- 静态航线与移动飞机分开更新；航线完成绘制后不再逐帧重算。
- Ambient 航线限制为 100 条，单条航线使用 24 个采样点；已选航线使用 48 个采样点。
- 同一条航线可有多架飞机，数量按航线长度加权随机；所有飞机使用相同的 140 秒归一化飞行时长，并平滑起飞、降落与淡出。
- 飞机按随机时间补充起飞，同航线起飞间隔不低于 4.5 秒，数量始终受航线长度上限约束。
- 对航线 GeoJSON 做批量更新，避免逐帧重建全部数据；视口回收每 600ms 检查一次。
- 机场与航线图数据在本地缓存，选中航线时才生成大圆几何；飞行进度仅发送轻量更新，不再重复序列化全部航线。
- 复用图标与字体资源。
- 限制常驻航线数量，仅在整条航线离开视口后回收。
- 低动态模式下减少或关闭漂移与连续动画。

## 后续配置化建议

- 将颜色、字体、图层可见性与航线数量整理为 JSON 配置。
- 提供 `Daylight`、`Golden hour`、`Blue hour`、`Night` 四套地图样式参数。
- 增加样式预览页，实时调整颜色、标签、道路与边界。
- 为用户提供“简洁 / 标准 / 详细”三档地图细节。

## 参考

- MapLibre Style Spec：<https://maplibre.org/maplibre-style-spec/>
- MapLibre Layers：<https://maplibre.org/maplibre-style-spec/layers/>
- MapLibre Glyphs：<https://www.maplibre.org/maplibre-style-spec/glyphs/>
- OpenFreeMap：<https://openfreemap.org/quick_start/>
- OpenStreetMap 版权说明：<https://www.openstreetmap.org/copyright>
