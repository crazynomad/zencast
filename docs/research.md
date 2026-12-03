# Zencast 技术与生态调研报告

> 本文档沉淀了面向 **三星 Tizen OS 智能电视（覆盖 Tizen 5.0/5.5 至 9.0+）** 与 **国内主流视频 App（B 站、爱奇艺、腾讯视频、优酷）** 的平台边界、竞品架构、协议防盗链怪癖及现有骨架差距分析，作为后续改造与演进的技术基线。

---

## 1. 调研目标与基线约束

| 维度 | 基线目标 | 说明 |
| :--- | :--- | :--- |
| **硬件与系统范围** | **Tizen 5.0 / 5.5（2019–2020 款）→ Tizen 9.0+（2025+ 款）** | 覆盖较老机型意味着不能仅以现代 `net8.0-tizen` / 高 API 级别作为唯一打包目标，必须兼顾低 API 基线前向兼容。 |
| **优先适配投屏源** | **B 站、爱奇艺、腾讯视频、优酷**（手机端标准 DLNA） | 重点解决 403 防盗链、M3U8 分片鉴权、畸形 DIDL-Lite XML 与快速连发状态机竞态。 |
| **分发与侧载方式** | **Apps2Samsung** 签名侧载 `.tpk` | 无需用户自建 Tizen Studio；待稳定后可评估向 `Apps2Samsung/tizen-community-packages` 提交收录。 |
| **开发联调模式** | Mac/PC 本机 `DesktopHost` 联调 + GitHub Actions 出包 + 真机 `/logs` | 规避 Apple Silicon Mac 无官方 x86 Tizen TV 模拟器的限制。 |

---

## 2. 竞品与开源参考项目对比

### 2.1 主流方案与生态项目横向对比

| 项目 / 方案 | 形态与包格式 | 核心协议栈 | 国内主流 App 适配情况 | 广告 / 闭源限制 | 对 Zencast 的核心借鉴点 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Macast** (`xfangfang/Macast` + `Macast-plugins`) | 桌面端（Python + `mpv` / IINA / PotPlayer） | 标准 DLNA/UPnP + 协议插件（如 B 站 Nirvana） | 需配合定制 Header / 插件解决 403；默认 `mpv` 直接拉流常被 CDN 拒绝 | 开源（GPLv3），无广告，但不直接跑在 Tizen TV 上 | **核心思路源头**：按域名动态注入 `Referer`/`UA`、本地流代理、协议插件扩展（Nirvana/WebBrowser）。 |
| **乐播投屏（Lelink）** | 商业闭源 TV App（多平台） | 私有 Lelink 协议 + DLNA/AirPlay 兼容 | 与国内 App 深度合作，兼容性高（部分走私有握手） | 闭源、开屏/贴片/暂停广告多、部分高码率/功能付费 | 验证了“纯标准 DLNA 无法覆盖全部私有扩展”，但开源侧聚焦标准 DLNA + 代理 + FCast 更务实。 |
| **TizenTube** (`reisxd/TizenTube`) | Tizen Web Widget（`.wgt` / TizenBrew 模块） | Chromium WebView + 请求拦截/脚本注入 | 专注 YouTube 去广告与 SponsorBlock，不负责国内 DLNA 投屏 | 开源免费，无广告 | 验证了三星电视用户对**纯净侧载客户端**的强需求，以及社区通过 `.wgt` / 侧载工具分发的成熟度。 |
| **Jellyfin for Tizen** (`jellyfin/jellyfin-tizen`) | Tizen Web Widget（`.wgt`） | Jellyfin REST API + HTML5 `<video>` / MSE-EME | 仅用于自建媒体库直连，不接收手机 App 投屏 | 开源免费，但受限于 Web Runtime | 其配套生态直接催生了 `Jellyfin2Samsung` → `Apps2Samsung`，打通了一键证书签名与侧载链路。 |
| **FCast** (`futo-org/fcast`) | 跨平台开源接收端/发送端（Android / Desktop / Web） | 自研开放 WebSocket + HTTP 控制协议 | 国内商业 App 不内置，但配合开源客户端（如 Grayjay、自建伴侣）稳定无限制 | 完全开源，无厂商锁定 | **Phase 2 扩展方向**：在标准 DLNA 被国内 App 限流或强制贴片时，可作为电脑/浏览器/自建伴侣的高清直推补充协议。 |
| **Apps2Samsung 生态** (`Apps2Samsung` / `tizen-community-packages`) | 跨平台侧载器 + TV-Store 社区包仓库 | TV Developer Mode + 自动化证书签发 + `sdb` 推送 | 支持一键签名并安装 `.wgt` 与 `.tpk` | 开源工具链，大幅降低普通用户侧载门槛 | Zencast 的主力分发通道；构建出的 `.tpk` 需确保在较低 Tizen API 版本电视上也能被正常签名与安装。 |

### 2.2 关键架构结论

1. **为什么 Zencast 必须采用 `.tpk`（.NET / Native），而不能做成纯 `.wgt` Web 应用？**
   - Tizen Web 应用运行在受限的 Chromium WebView 沙箱中，**标准 JS 无法绑定原始 UDP 1900 组播套接字**（SSDP 发现无法实现），也无法监听对外提供 `/proxy` 和 SOAP 服务的原始 TCP HTTP 端口（Tizen Sockets Extension 仅面向 Wasm Worker 中的特定 RTP/RTSP 场景，且跨版本兼容复杂）。
   - `.tpk` 原生/.NET 运行时拥有完整 POSIX/Socket 能力（配合 `internet` 权限），可直接承载 `SsdpServer` + `DlnaHttpServer` + `MediaProxyHandler` + 硬解播放器。
2. **为什么必须内置本地反向代理（`/proxy`）而不是直接把 URL 交给播放器？**
   - 手机端发来的直链通常缺少特定 `Referer` / `User-Agent`；电视原生播放器（`Tizen.Multimedia.Player`）发起请求时既不会自动补全平台防盗链头，也难以对 302 跳转和 M3U8 子分片持续携带自定义请求头。本地 `/proxy` 是把跨平台代理策略沉淀在 `Zencast.Core` 中的唯一解法。

---

## 3. 三星 Tizen TV 平台技术边界（Tizen 5.0 – 10.0+）

### 3.1 Tizen OS ↔ API Level ↔ .NET TFM 兼容矩阵

| Tizen TV OS | 出厂年份（约） | Tizen API Level | 传统 TFM（`Tizen.NET.Sdk`） | 现代 .NET TFM（Workload） | 关键运行时与 API 差异 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Tizen 5.0** | 2019 | **API 5** | `tizen50`（`Tizen.NET.API5`） | *不支持单目标 `net8.0-tizen`* | `.NET Core 2.0` / `netstandard2.0` 基线；NUI 主窗口使用 **`Window.Instance`** |
| **Tizen 5.5** | 2020 | **API 6 / 7** | `tizen60` / `tizen70` | *不支持单目标 `net8.0-tizen`* | `.NET Core 3.0` 基线；引入多窗口与 **`Window.Default`**（逐步废弃 `Window.Instance`） |
| **Tizen 6.0** | 2021 | **API 8** | `tizen80` | *不支持单目标 `net8.0-tizen`* | HLS 字幕与 NUI 稳定性增强 |
| **Tizen 6.5** | 2022 | **API 9** | `tizen90` | *不支持单目标 `net8.0-tizen`* | — |
| **Tizen 7.0** | 2023 | **API 10** | `tizen10.0` | *过渡期* | — |
| **Tizen 8.0** | 2024 | **API 11** | — | `net6.0-tizen8.0` / **`net8.0-tizen8.0`** | 现代 .NET Tizen Workload 工具链 |
| **Tizen 9.0** | 2025 | **API 12** | — | **`net8.0-tizen9.0`** | 现代 .NET Tizen Workload 工具链 |
| **Tizen 10.0+** | 2026+ | **API 13+** | — | **`net8.0-tizen10.0`** | 高版本专属包无法在旧系统电视安装 |

#### 前向兼容原则与关键风险
- **前向兼容成立，后向兼容不成立**：按低 API 级别（如 `tizen50`、`api-version="5.0"`）编译打包的 `.tpk` 可在 Tizen 5.0 及之后各代电视（5.5 / 6.0 / 7.0 / 8.0 / 9.0+）上安装并运行；反之，针对高 API 编译的包（例如当前仓库的 `net8.0-tizen` + `api-version="13"`）在 Tizen 5.0–9.0 电视上都会在安装阶段直接被系统拒绝。
- **窗口与生命周期破坏性变更**：Tizen 5.0（API 5）中 NUI 主窗口仅提供静态单例 `Window.Instance`，而 Tizen 5.5+（API 6+）转向 `Window.Default`。同时 `new Display(Window)` 在 API 5 与 API 6+ 上的构造重载及原生句柄要求需在真机/SDK 编译时严格核验。
- **建议的兼容构建策略**：
  1. 将核心协议库 `Zencast.Core` 改造为多目标：`<TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks>`（或直接以 `netstandard2.0` 覆盖所有 Tizen 与桌面宿主），把不兼容 `netstandard2.0` 的 C# 特性（如部分隐式索引、新集合表达式或 HTTP API）通过 polyfill / 条件编译隔离。
  2. 为 `Zencast.TizenApp` 建立 **`tizen50`（API 5）通用兼容包**（基于 `Tizen.NET.Sdk`，可在 Linux GitHub Actions Runner 上直接编译出 `.tpk`，无需重型 Tizen Studio）；用 `#if TIZEN50` 条件编译处理 `Window.Instance` vs `Window.Default` 等少量平台差异。
  3. 可选保留一条现代 `net8.0-tizen8.0`（API 11）或更高版本构建目标，实现“通用兼容版（Tizen 5.0+）+ 现代版（Tizen 8.0+）”双产物输出。

### 3.2 媒体播放引擎与字幕方案

| 方案 | 底层机制 | MP4 / MKV 直链 | HLS (`.m3u8`) 表现 | 字幕与 UI 控制 | 结论 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **`Tizen.Multimedia.Player`**（当前选型） | Tizen .NET 原生多媒体硬解管线 | 稳定、低延迟、支持硬解与 Seek | Tizen 6.0+ 较稳；**Tizen 5.0/5.5 对部分 TS/fMP4 分片和变体清单兼容性参差不齐** | 原生外挂字幕能力有限 | **Phase 1 主力方案**，配合 `/proxy` 解决拉流鉴权与清单重写。 |
| **`webapis.avplay`** | 三星 Web App 专属底层播放器 | 稳定 | 对 HLS/DASH 与商业格式适配成熟，但需在 `.tpk` 中桥接或转回 WebView | 原生字幕渲染存在经典排版 Bug（多行重叠出现超大垂直间距） | 仅作备选，不作为当前 .NET NUI 架构首选。 |
| **NUI `WebView` + `hls.js` / JuvoPlayer** | MSE 软/硬解或内置 FFmpeg 解封装 | 受浏览器容器限制（MKV 较弱） | 对非标 `.m3u8` 容错极高 | 完全由前端/C# 控制 | **Phase 2 降级兜底**：当老机型遇到 `Tizen.Multimedia.Player` 无法解析的奇葩 `.m3u8` 时可评估。 |

- **字幕架构建议（Phase 2）**：不要依赖系统原生字幕渲染器；建议在 C# 层解析外挂 `SRT` / `VTT` / `ASS` 时间轴，定时轮询 `player.GetPlayPosition()`，直接在 NUI 顶层用 `TextLabel` 自绘字幕叠加层，彻底规避跨年份固件的字体与排版 Bug。

### 3.3 网络权限、UDP 1900 端口复用与生命周期

1. **必备权限（`tizen-manifest.xml`）**：
   - `http://tizen.org/privilege/internet`：所有 TCP/UDP 监听及本地代理请求的基础前提，缺失会被系统内核直接拦截。
   - `http://tizen.org/privilege/network.get`：获取本机网卡与局域网 IP 信息，用于构造 SSDP `LOCATION` 与 UPnP `URLBase`。
2. **UDP 1900 端口冲突与 Linux Socket 差异**：
   - 三星电视内置 SmartThings / 系统级 DLNA 守护进程常驻占用 UDP `1900`。
   - 仅设 `SO_REUSEADDR` 在部分 Linux 内核配置下仍可能因端口已被不同 UID 或未设 `SO_REUSEPORT` 的进程绑定而触发 `AddressAlreadyInUse`。应尽量在 `SO_REUSEADDR` 之后尝试通过 `Socket.SetSocketOption(SocketOptionLevel.Socket, (SocketOptionName)15 /* SO_REUSEPORT */, 1)` 容错设置；同时避免在 Linux 上依赖 Windows 特有的 `ExclusiveAddressUse = false` 行为。
   - 若电视系统仍拦截 1900 组播监听，需保留当前的降级日志提醒与 `/cast` 手动推链兜底能力。
3. **后台挂起与官方商店策略**：
   - Tizen TV 对切入后台的 UI 应用会立即挂起（Suspend）网络线程，无常驻后台投屏 Service 的可行路径，因此保持**“打开应用即进入极简待机页，支持投屏与实时查看地址”**的前台模型是正确的。
   - 三星官方 Seller Office 对本地代理、网络转发与后台 Socket 审核极为严格，Zencast 应明确坚持 **开源自用 + Apps2Samsung 开发者模式侧载** 路线，不迎合官方商店过审约束而阉割本地代理能力。

---

## 4. 国内四大视频 App DLNA 协议怪癖与防盗链清单

### 4.1 四大平台行为总览

| 平台 | 常见 CDN 域名后缀 | Referer 策略 | User-Agent 策略 | 主流封装格式 | 典型坑点与应对 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **哔哩哔哩（B 站，已实测）** | `bilivideo.com`、`bilivideo.cn`、`hdslb.com`、`akamaized.net`、`upos-*.bilivideo.com` | `https://www.bilibili.com/`（部分线路可不强校验，但建议必带） | 桌面 Chrome UA 或 `Bilibili Freedoooooom/MarkII` / 移动端 UA；**不能使用空白或 `Lavf`/`libmpv` UA** | MP4 / FLV（部分投屏端推 HLS/DASH） | 1. **Mac + `DesktopHost` + `--player iina` 已实测起播通过**；<br>2. B 站移动端内置私有 **Nirvana** 扩展（支持弹幕/选集交互），纯标准 DLNA 仅能推送基础视频流；<br>3. 链接中携带大量 `&` 查询参数，DIDL-Lite/SOAP XML 易出现转义问题。 |
| **爱奇艺（已实测）** | `iqiyi.com`、`qiyi.com`、`71.am`、`qy.net`、`cache.video.iqiyi.com` | `https://www.iqiyi.com/`（部分移动接口不强校验 Referer，主要卡 UA 与时效 Token） | **移动端 UA（iOS/Android）通过率通常高于桌面 UA** | 签名 `.m3u8`（HLS）或分段 MP4 | 1. **Mac + `DesktopHost` + `--player iina` 已实测起播通过**；<br>2. 经常在正片前先推一段**投屏贴片广告 URL**，广告快结束时连续再发一次 `SetAVTransportURI` 切换正片；<br>3. 手机端高频轮询 `GetTransportInfo` / `GetPositionInfo`，若状态机未及时返回 `PLAYING` / `STOPPED`，手机端会卡死或中断切换。 |
| **腾讯视频（已实测）** | `v.qq.com`、`qq.com`、`tc.qq.com`、`gtimg.com`、`myqcloud.com`、`ugcbsy.qq.com` | `https://v.qq.com/` | 移动端/浏览器 UA 均可，部分 CDN 节点对空 UA 直接 403 | 签名 `.m3u8` 或带 `vkey` 的 `.mp4` | 1. **Mac + `DesktopHost` + `--player iina` 已实测起播通过**；<br>2. 直链带有极短时效 `vkey` / `sdtfrom` 签名，且对 HTTP `302` 跳转后的目标节点有校验；<br>3. 对 `GetPositionInfo` 返回的 `RelTime`/`TrackDuration` 格式敏感（必须严格 `HH:MM:SS`）；<br>4. 会员/DRM 片源在 DLNA 通道可能降级为试看片段或报错。 |
| **优酷** | `youku.com`、`alicdn.com`、`ykimg.com`、`cibntv.net`、`valipl.cp31.ott.cibntv.net` | `https://www.youku.com/` | 移动端 UA（或阿里云 CDN 白名单 UA） | 签名 `.m3u8` / MP4 | 1. 常通过牌照方域名（如 `*.cibntv.net`、`*.alicdn.com`）下发流地址；<br>2. 切集/起播时经常连续快速发送 `Stop` → `SetAVTransportURI` → `Play`，若播放器状态机未加互斥锁串行化，容易出现 `InvalidState` 异常。 |
| **咪咕视频（已实测）** | `miguvideo.com`、`migu.cn`（实测 `mgsp-hs.vod.miguvideo.com:8088`） | 实测无 Referer 直接返回 `206`（未 403） | 默认桌面/通用 UA 可过 | 带动态加密参数的 HLS `.m3u8` + 相对路径 `.ts` 分片 | 1. `.m3u8` 内部 `.ts` 分片均为相对路径（含 `msisdn`、`encrypt`、`SecurityKey` 等参数），**必须通过代理重写 `.m3u8`**，否则播放器向本地 `127.0.0.1` 请求相对分片全部 404；<br>2. 实测 Mac + `DesktopHost` + `--player iina` 已成功起播。 |

### 4.2 五类共性协议与代理深坑（必解项）

1. **M3U8 清单未重写导致“首包 200、分片 403”**：
   - 国内平台下发的很多投屏链接是 `.m3u8` 索引文件。如果 `/proxy` 仅透明转发 `.m3u8` 本身而不改写其内容，电视播放器拿到清单后，会**直接向远程 CDN 请求内部的 `.ts` / `.m4s` 相对或绝对分片 URL（以及 `#EXT-X-KEY` 密钥、`#EXT-X-MAP` 初始化段）**，从而绕过本地代理丢失 `Referer`/`UA` 并立刻触发 403。
   - **解法**：当上游响应 `Content-Type` 为 `application/vnd.apple.mpegurl` / `application/x-mpegurl` 或请求路径为 `.m3u8` 时，代理层必须在内存中逐行解析并重写所有分片 URI、嵌套子清单 URI、`URI="..."` 属性为 `http://127.0.0.1:<port>/proxy?url=<resolved_encoded_url>`。
2. **HTTP 302 跨域名重定向丢失请求头**：
   - .NET `HttpClientHandler` 在 `AllowAutoRedirect = true` 时，出于安全策略**跨主机重定向会剥离部分敏感头或无法按新域名重新匹配 `CdnHeaderRules`**（例如从 `iqiyi.com` 跳到第三方边缘节点 `*.71.am` / `*.alicdn.com`）。
   - **解法**：将 `AllowAutoRedirect` 设为 `false`，由 `MediaProxyHandler` 手动循环处理 `301/302/303/307/308`（最多 10 跳），每一跳均按新 `Location` 重新调用 `CdnHeaderRules.GetHeadersForUrl(nextUri)` 注入头信息。
3. **XML 畸形与未转义 `&`**：
   - 部分手机 App 构造 `DIDL-Lite` 或 `CurrentURI` 时未将 URL 中的 `&` 转义为 `&amp;`，导致 `XDocument.Parse` 直接抛 `XmlException`。
   - **解法**：`SoapParser` 需要做“严格解析优先 + 未转义 `&` 预处理重试 + 正则提取兜底”的三级容错。
4. **HTTP 请求兼容性细节（`chunked` 与 `100-continue`）**：
   - 手写轻量 `TcpListener` 解析 HTTP 请求时，部分 Android/iOS UPnP SDK（如 Cling、CyberGarage、Platinum）发送较大 `DIDL-Lite` SOAP Body 时会使用 `Transfer-Encoding: chunked` 或携带 `Expect: 100-continue`。若服务器不支持解码 `chunked` 或未先回 `HTTP/1.1 100 Continue`，会导致客户端长时间卡顿超时。
5. **响应速度与 `ConnectionManager.GetProtocolInfo`**：
   - 少数 App 在 `SetAVTransportURI` 前会检查 `GetProtocolInfo` 返回的 `Sink` 能力列表，仅返回 `http-get:*:*:*` 有时不如显式附带 `video/mp4`、`application/vnd.apple.mpegurl`、`video/x-flv`、`video/x-matroska` 稳妥。
   - 手机端调用 `SetAVTransportURI` 的 SOAP 超时通常较短（3–5 秒），`LoadAsync` 若在同步请求链路上等待上游慢节点 `PrepareAsync()` 完成，可能造成手机端误判投屏超时。

---

## 5. 基于当前 Phase 1 代码的差距分析与开发优先级

对照当前仓库已有代码与上述调研结论，梳理出以下差距与改造优先级：

| 优先级 | 涉及文件 | 当前代码现状 | 调研暴露的问题 / 风险 | 建议改造方案 |
| :--- | :--- | :--- | :--- | :--- |
| **P0（已落地）** | [Zencast.TizenApp.csproj](file:///Users/greentrain/Github/zencast/src/Zencast.TizenApp/Zencast.TizenApp.csproj)<br>[tizen-manifest.xml](file:///Users/greentrain/Github/zencast/src/Zencast.TizenApp/tizen-manifest.xml)<br>[Zencast.Core.csproj](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Zencast.Core.csproj)<br>[build.yml](file:///Users/greentrain/Github/zencast/.github/workflows/build.yml) | 已改造支持 `netstandard2.0;net8.0` 与 `Tizen.NET.Sdk/1.2.1` + `tizen50`（`api-version="5.0"`） | 原高版本限制已解除，需完成真机 Tizen 5.0–9.0 侧载实测验证 | 保持 `tizen50` 通用兼容包为主线输出 |
| **P0（已落地）** | [Program.cs](file:///Users/greentrain/Github/zencast/src/Zencast.TizenApp/Program.cs)<br>[TizenPlayerBackend.cs](file:///Users/greentrain/Github/zencast/src/Zencast.TizenApp/TizenPlayerBackend.cs) | 已加入 `#if NET8_0_OR_GREATER` 窗口适配（`Window.Instance`/`Window.Default`）与 `SemaphoreSlim` 控制互斥锁 | 需确保 API 5 真机 `Tizen.Multimedia.Player` 绑定与状态机稳定 | 继续真机验证播放/Pause/Seek 行为 |
| **P1（部分落地）** | [MediaProxyHandler.cs](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Proxy/MediaProxyHandler.cs)<br>[M3u8Rewriter.cs](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Proxy/M3u8Rewriter.cs)<br>[CdnHeaderRules.cs](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Proxy/CdnHeaderRules.cs) | 已实现 `.m3u8` 实时重写并打通咪咕视频；仍依赖 `HttpClient` 自动跳转，尚未区分爱优腾移动 UA | 跨域名 302 可能丢 Header；爱优腾与 B 站尚未真机/真 App 抓包实测 | 下一步改为手动处理 302 重定向，并用 `DesktopHost` 实测 B 站/爱优腾补全移动 UA 与域名规则 |
| **P1** | [SoapParser.cs](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Dlna/SoapParser.cs) | 直接调用 `XDocument.Parse(xmlBody)` | 国内 App 下发含未转义 `&` 的 URL 时 XML 解析直接返回 `null` | 增加未转义 `&` 修复预处理与标签正则兜底提取，并补充对应单元测试 |
| **P1** | [DlnaHttpServer.cs](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Dlna/DlnaHttpServer.cs) | 仅支持 `Content-Length` 读取请求体；`Sink` 仅返回 `http-get:*:*:*`；未处理 `100-continue` | 部分手机 UPnP 库发 `chunked` 或 `Expect: 100-continue` 时会失败或超时 | 补全 `chunked` 解码与 `100 Continue` 响应；丰富 `Sink` 协议清单；评估 `SetAVTransportURI` 异步准备避免 SOAP 超时 |
| **P1** | [SsdpServer.cs](file:///Users/greentrain/Github/zencast/src/Zencast.Core/Dlna/SsdpServer.cs) | 仅设置 `ReuseAddress` 与 `ExclusiveAddressUse = false` | Linux/Tizen 上系统已占用 UDP 1900 时，缺少 `SO_REUSEPORT` 可能导致绑定失败 | 在非 Windows 平台容错补充 `SO_REUSEPORT`，并记录详细诊断日志 |
| **P2** | 本机开发环境 | 当前 Mac 未安装 `.NET 8 SDK` 与 `mpv` | 无法本地运行单测与 `DesktopHost` 实测手机投屏 | 本机安装 `.NET 8 SDK` + `mpv`，用四大 App 实测并沉淀真实抓包样本到测试用例 |

---

## 6. 修订后的推荐推进顺序

1. **Phase 1.5（兼容基线与协议加固，当前重点）**
   - Step 1：改造 `Zencast.Core` 兼容 `netstandard2.0`，打通 `tizen50`（API 5）`.tpk` 在 GitHub Actions 中的编译出包，确保 Tizen 5.0–9.0+ 全覆盖。
   - Step 2：补强 `MediaProxyHandler`（M3U8 实时重写 + 手动 302 跳转 + UA/域名规则完善）、`SoapParser`（未转义 `&` 容错）、`DlnaHttpServer`（`chunked` / `100-continue` / 状态串行化）与单元测试。
2. **Mac 本机联调实测**
   - 安装 `.NET 8 SDK` 与 `mpv`，运行 `DesktopHost` 逐一实测 B 站、爱奇艺、腾讯视频、优酷手机端投屏并修正真实抓包边界。
3. **三星真机 PoC 验收**
   - 使用 Apps2Samsung 安装通用兼容版 `.tpk`，依次完成 README 中 UDP 1900 发现、TCP 8088 `/logs` 可达性与原生硬解/Seek/中文标题验收。
4. **Phase 2（体验增强）**
   - 自绘外挂中文字幕（NUI `TextLabel`）、TV 端 OSD 进度与遥控器快进/选集交互、以及开源 **FCast** 协议支持。
