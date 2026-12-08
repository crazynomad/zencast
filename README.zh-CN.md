# Zencast

[English](README.md) | **简体中文**

面向 **三星 Tizen OS 智能电视**（兼容 2019 年起 Tizen 5.0–9.0+ 机型）的开源中文 DLNA 投屏增强接收端（电视版 Macast 思路）：无开屏/贴片广告、内置本地防盗链 HTTP 代理、中英双语自适应、支持通过 **Apps2Samsung** 一键签名侧载到三星真机。

---

## 核心特性（v0.3.0）

- **标准 UPnP / DLNA MediaRenderer (`AVTransport` + `RenderingControl` + `ConnectionManager`)**
  - UDP `239.255.255.250:1900` SSDP 组播发现（支持 `SO_REUSEADDR` 与 `SO_REUSEPORT` 端口复用，定时发送 `ssdp:alive` / `ssdp:byebye`）。
  - 兼容手机端 B 站、爱奇艺、腾讯视频、优酷、咪咕视频、夸克、网盘等中文 App 以及 BubbleUPnP / VLC / Web Video Caster 等通用 DLNA 发送端。
  - 支持 `SetNextAVTransportURI` 自动连播下一集。
- **标准 DLNA 照片投屏与客厅相框**
  - 在 `ConnectionManager` 声明 `image/jpeg` / `image/png` / `image/webp` / `image/gif` / `image/bmp`，支持安卓原生相册、网盘及 BubbleUPnP 等 App 直接推图。
  - 内置零依赖 JPEG EXIF 方向自动转正、按电视分辨率降采样防 OOM 保护（25 MB 上限）、连续划图防竞态取消，支持遥控器 `◀ / ▶` 90° 旋转与 `OK / ▲▼` 信息条开关。
- **内置本地 HTTP 防盗链反向代理 (`/proxy`)**
  - 针对国内视频 CDN（`bilivideo.com` / `iqiyi.com` / `youku.com` / `quark.cn` / `miguvideo.com` 等）自动补全 `Referer` / `User-Agent`，完整透传 `Range`（支持拖拽进度）与 `302` 跨域名重定向保头，自动解压 gzip/deflate `.m3u8` 并重写相对/绝对分片与密钥 URI，流式转发不占内存。
- **跨代三星电视通用兼容（Tizen 5.0+ / API 5+）**
  - `Zencast.Core` 支持 `netstandard2.0` + `net8.0` 双目标，`Zencast.TizenApp` 构建 Tizen 5.0+（API 5）通用 `.tpk`，前向兼容 2019 年起的三星 Tizen 5.0/5.5 至 9.0+ 智能电视。
- **中英双语自动适配 + 手动切换**
  - TV 端自动读取三星电视系统语言（`SystemSettings.LocaleLanguage`），Web 端自动识别浏览器 `Accept-Language`，同时可在 `/cast` 控制台手动锁定 `自动 / 简体中文 / English` 并实时热刷新。
- **客厅 10-foot 体验与遥控器播控**
  - **极简客厅待机页 + 二级「设置与调试」浮层**：待机首页仅聚焦展示电视名称、在线徽章与一句投屏引导；按遥控器 `OK / ▲ / 菜单` 呼出二级设置浮层，左侧支持遥控器直控电视改名（`◀ / ▶` 切换房间预设、`OK` 呼出原生软键盘自由输入）、网速浮窗、轻幽默文案与界面语言，右侧收纳 `/cast` 二维码与局域网诊断信息。
  - **悬浮播控 OSD 与防息屏**：起播自动透明打洞进入全屏硬解视频，支持遥控器 `OK`（播放/暂停）、`◀ / ▶`（快退/快进 10 秒防抖预览）、`▲ / ▼`（唤出进度栏与中文剧集标题）、`Info / 0`（开关右上角实时网速浮窗）、`返回`（先停止回待机页再退出），播放期间自动防息屏/屏保。
  - **客厅缓冲提示与实时网速徽章**：支持自动识别来源平台角标、轻幽默/极简两种缓冲文案切换与可开关的实时代理网速显示。
- **开箱即用的网页调试控制台**
  - `http://<电视IP>:8088/cast`：手机/电脑网页遥控器，集成远程播控、显示与语言设置、手动推链与电视改名。
  - `http://<电视IP>:8088/logs`：实时自动刷新的深色网页日志台（无需电视插线或折腾 `sdb dlog`）。

---

## 三星电视安装指南

### 方式一：Apps2Samsung 一键侧载（推荐，支持电脑与手机）

1. 前往 [**GitHub Releases**](https://github.com/crazynomad/zencast/releases) 下载最新的 `org.zencast.tv-*.tpk`（待社区目录同步后也可直接在 Apps2Samsung 商店中搜索安装）。
2. 在三星电视 **Apps** 界面用遥控器连续按 `1` `2` `3` `4` `5` 开启 **Developer Mode**，填入电脑或手机的局域网 IP 后**重启电视**。
3. 打开 **Apps2Samsung**（支持 Windows / macOS / Linux / Android / iOS），选择下载好的 `.tpk` 文件一键安装，工具会自动完成电视 DUID 证书签发与 `sdb` 部署。
4. 在电视打开 **Zencast** 待机页即可手机投屏或扫码控制。

### 方式二：Tizen Studio / `sdb` 命令行（开发者）

1. 按上述步骤开启电视开发者模式并用 `sdb connect <电视IP>` 连接电视。
2. 使用绑定了电视 DUID 的三星开发者证书对 `.tpk` 重新签名后，执行 `sdb install org.zencast.tv-*.tpk`。

---

## 权限说明与隐私承诺

Zencast 遵循 MIT 协议完全开源，无任何广告或数据上报，仅在 [`tizen-manifest.xml`](src/Zencast.TizenApp/tizen-manifest.xml) 中声明运行必需的 3 项最小权限：

| 权限 | 用途 |
| :--- | :--- |
| `http://tizen.org/privilege/internet` | 监听本地 DLNA HTTP/SOAP 服务、SSDP UDP 组播发现与本地流媒体防盗链代理 |
| `http://tizen.org/privilege/network.get` | 获取电视局域网 IPv4 地址用于 SSDP 广播与扫码控制台地址生成 |
| `http://tizen.org/privilege/display` | 视频播放期间保持屏幕常亮（`PowerLock.DisplayNormal`） |

---

## 项目结构

```text
zencast/
├── src/
│   ├── Zencast.Core/          # 零第三方依赖核心库（netstandard2.0 + net8.0：SSDP/UPnP/SOAP/M3U8代理/i18n/日志）
│   ├── Zencast.DesktopHost/   # Mac/Win/Linux 本机联调宿主（支持 none/mpv/vlc/iina）
│   └── Zencast.TizenApp/      # 三星 Tizen .NET NUI 界面（调用 Tizen.Multimedia.Player 硬解）
├── tests/
│   └── Zencast.Core.Tests/    # xUnit 单元测试与 HTTP/SOAP 集成测试
├── docs/
│   ├── architecture.md        # 架构设计与国内视频适配说明
│   └── research.md            # 竞品分析、Tizen 5.0–9.0 兼容矩阵与国内 App DLNA 调研
├── .github/workflows/
│   └── build.yml              # CI：编译测试 Core+Desktop，打 v* tag 时自动构建 .tpk 并发布 Release
├── Zencast.sln                # 通用开发与测试解决方案（无需 Tizen Workload）
└── Zencast.Tizen.sln          # Tizen 应用解决方案
```

---

## 开发者本机联调（无需三星电视和模拟器）

1. 安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（Apple Silicon Mac 请选择 `macOS Arm64`）。
2. 启动桌面宿主：

```bash
dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv
```

可选参数：
- `--name <名称>`：投屏列表显示名称（默认 `Zencast Mac`）
- `--port <端口>`：HTTP/SOAP/代理服务端口（默认 `8088`）
- `--ip <局域网IP>`：手动指定对外广播的局域网 IP（默认自动识别）
- `--lang <auto|zh-CN|en>`：指定宿主机日志/默认语言（默认 `auto`）
- `--player <none|mpv|vlc|iina>`：`none` 仅模拟播放状态并输出日志（默认），`mpv` / `vlc` / `iina` 会直接拉起本地播放器播放代理流

3. 运行测试：

```bash
dotnet test Zencast.sln -c Release
```

---

## 许可证

[MIT](LICENSE)
