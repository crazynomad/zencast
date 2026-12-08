<div align="center">

<img src="docs/assets/zencast-icon.svg" alt="Zencast Logo" width="104" height="104" />

# Zencast

**面向三星 Tizen OS 智能电视的开源无广告 DLNA 投屏与客厅相框接收端**

纯 .NET 零第三方依赖内核 + 内置本地防盗链 HTTP 代理 —— 告别开屏贴片广告、403 防盗链黑屏与 `.m3u8` 分片失败。

<p>
  <a href="https://github.com/crazynomad/zencast/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/crazynomad/zencast/build.yml?style=for-the-badge&label=CI%20Build" alt="CI Build" /></a>
  <a href="https://github.com/crazynomad/zencast/releases"><img src="https://img.shields.io/github/v/release/crazynomad/zencast?style=for-the-badge&include_prereleases&label=Release&color=0ea5e9" alt="Release" /></a>
  <img src="https://img.shields.io/badge/Tizen-5.0%20--%209.0%2B-1428a0?style=for-the-badge&logo=samsung&logoColor=white" alt="Tizen 5.0 - 9.0+" />
  <img src="https://img.shields.io/badge/.NET-Zero%20Deps-512bd4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET Zero Dependencies" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-10b981?style=for-the-badge" alt="MIT License" /></a>
</p>

[English](README.md) · **简体中文**

[为什么选择 Zencast](#为什么选择-zencast) · [核心特性](#核心特性) · [安装指南](#安装指南) · [遥控器快捷键](#遥控器快捷键) · [架构与数据流](#架构与数据流) · [权限与隐私说明](#权限与隐私说明) · [开发者联调](#开发者联调)

</div>

---

## 为什么选择 Zencast

三星 Tizen 电视画质出色且无开机广告，但系统自带 DLNA 面对国内视频防盗链和 HLS 鉴权经常直接报错，而第三方商业投屏软件又充斥着开屏广告和会员付费墙。

| 核心能力 | 三星原生 DLNA | 商业投屏软件 | **Zencast** |
| :--- | :---: | :---: | :---: |
| **无广告 & 完全开源（MIT）** | ✅ | ❌ | ✅ |
| **国内 CDN 防盗链 `Referer` / `UA` 代理** | ❌ | ⚠️ 闭源黑盒 | ✅ |
| **`.m3u8` 实时重写 + Gzip 解压 + 302 保头** | ❌ | ⚠️ 部分支持 | ✅ |
| **标准 DLNA 照片投屏 + EXIF 自动转正** | ⚠️ 简陋 | ⚠️ 常带广告/限免 | ✅ |
| **极简客厅待机页 + 实时网速浮窗** | ❌ | ❌ | ✅ |
| **扫码网页遥控 & 免插线实时日志 (`/cast`, `/logs`)** | ❌ | ❌ | ✅ |
| **跨代通用 `.tpk`（Tizen 5.0–9.0+ / 2019–2026+）** | 系统内置 | ❌ 商店下架/限制多 | ✅ |

---

## 核心特性

### 1. 标准 UPnP / DLNA 音视频与相框接收
- **稳定组播发现**：基于 UDP `239.255.255.250:1900` 实现 SSDP 发现，支持 `SO_REUSEADDR` 与 `SO_REUSEPORT` 端口复用，可与三星系统服务和平共处。
- **全平台 App 兼容**：支持 B 站、爱奇艺、腾讯视频、优酷、咪咕视频、夸克、网盘等中文 App，以及 BubbleUPnP / VLC / Web Video Caster 等通用 DLNA 发送端。
- **自动连播**：支持 `SetNextAVTransportURI`，剧集播完自动衔接下一集。
- **标准 DLNA 客厅相框**：在 `ConnectionManager` 声明 `image/jpeg`、`image/png`、`image/webp`、`image/gif`、`image/bmp`；内置零依赖 JPEG EXIF 方向自动转正、按电视分辨率降采样防 OOM（上限 `25 MB`）与快速划图防竞态取消。

### 2. 本地 HTTP 防盗链反向代理 (`/proxy`)
- **分域名精准注入 Header**：为国内主流视频 CDN 自动补全 `Referer` 与 `User-Agent`，同时避免误伤海外通用 CDN（如普通 `akamaized.net` 节点）。
- **重定向与拖拽保活**：手动处理 `301/302/307/308` 跨主机重定向并继承规则头，完整透传 `Range` 实现流畅拖拽进度。
- **HLS 全链路重写**：支持解压 `gzip` / `deflate` 编码的 `.m3u8` 清单，并实时重写分片、初始化段与密钥 URI，流式转发不占内存。

### 3. 客厅 10-foot 体验与双语自适应
- **极简客厅待机页**：首页仅聚焦展示大号 **电视设备名称**、在线徽章与一句清晰引导，把极客信息彻底收进二级面板，适合全家老少和访客使用。
- **二级「设置与调试」浮层**：在待机页按遥控器 `OK / ▲ / 菜单` 呼出。左侧可遥控直控 **设备名称**（`◀ / ▶` 切换常用房间预设、`OK` 呼出三星原生软键盘自由输入）、**实时网速浮窗**、**客厅轻幽默文案**、**界面语言**；右侧收纳 `/cast` 二维码、局域网 IP、SSDP 状态与 `/logs` 地址。
- **中英双语自适应**：TV 端自动读取三星系统语言（`SystemSettings.LocaleLanguage`），Web 端自动适配浏览器 `Accept-Language`，支持手动锁定并即时热刷新。
- **开箱即用网页调试台**：手机/电脑访问 `http://<电视IP>:8088/cast` 即可远程播控、手动推链与改名；访问 `/logs` 查看深色实时日志，无需折腾 `sdb dlog`。

---

## 安装指南

> [!TIP]
> **普通用户无需安装 Tizen Studio。** 直接使用开源工具 **Apps2Samsung**（支持 Windows / macOS / Linux / Android / iOS），即可自动完成三星电视 DUID 签名与 `sdb` 安装。

### 方式一：Apps2Samsung 一键侧载（推荐）

1. 前往 [**GitHub Releases**](https://github.com/crazynomad/zencast/releases) 下载最新的 `org.zencast.tv-*.tpk`。
2. 在三星电视 **Apps** 界面用遥控器连续按 `1` `2` `3` `4` `5` 开启 **Developer Mode**，填入电脑或手机的局域网 IP 后**重启电视**。
3. 打开 **Apps2Samsung**，连接电视并选择下载好的 `.tpk` 一键签名安装。
4. 在电视打开 **Zencast** 待机页，手机连接同一 Wi-Fi 即可直接投屏。

<details>
<summary><b>方式二：Tizen Studio / <code>sdb</code> 命令行（开发者）</b></summary>

1. 按上述步骤开启电视开发者模式并用 `sdb` 连接：
   ```bash
   sdb connect <电视IP>
   ```
2. 使用绑定了电视 DUID 的三星开发者证书对 `.tpk` 重新签名。
3. 执行命令行安装：
   ```bash
   sdb install org.zencast.tv-*.tpk
   ```

</details>

---

## 遥控器快捷键

| 界面 / 状态 | 按键 | 功能说明 |
| :--- | :--- | :--- |
| **极简待机页** | `OK` / `▲` / `菜单` | 打开「设置与调试」二级浮层 |
| | `返回` | 退出 Zencast |
| **设置与调试浮层** | `▲` / `▼` | 上下选择设置项 |
| | `◀` / `▶` | 切换房间预设名称、开关或界面语言 |
| | `OK` | 选中设备名称时呼出系统软键盘自由输入；其余项直接切换 |
| | `返回` / `菜单` | 关闭设置浮层（输入态下按 `返回` 取消输入） |
| **视频播放中** | `OK` / `播放-暂停` | 播放 / 暂停 |
| | `◀` / `▶` | 快退 / 快进 10 秒（带防抖预览） |
| | `▲` / `▼` | 唤出底部播控进度条 |
| | `Info` / `0` | 开关右上角实时网速浮窗 |
| | `返回` | 停止播放并回到待机页 |
| **照片相框中** | `◀` / `▶` | 逆时针 / 顺时针旋转 90° |
| | `OK` / `▲` / `▼` | 显示 / 隐藏底部照片信息条 |
| | `返回` | 退出相框并回到待机页 |

---

## 架构与数据流

```mermaid
flowchart LR
    Phone["手机 App / 相册 / 浏览器"] <-->|"SSDP UDP 1900"| SSDP["SsdpServer"]
    Phone -->|"UPnP XML & SOAP"| HTTP["DlnaHttpServer (:8088)"]
    Phone -.->|"扫码 / 网页直连"| WebUI["/cast 与 /logs"]
    HTTP -->|"视频 / 图片 URL"| Backend["TizenPlayerBackend"]
    Backend -->|"代理拉流 / 类型探测"| Proxy["MediaProxyHandler (/proxy)"]
    Proxy -->|"Referer/UA + 302 + M3U8"| Upstream["上游视频 CDN / 媒体源"]
    Backend -->|"视频硬解"| Video["Tizen.Multimedia.Player"]
    Backend -->|"EXIF 转正 + 降采样"| Photo["PhotoOverlayView"]
```

<details>
<summary><b>项目目录结构</b></summary>

```text
zencast/
├── src/
│   ├── Zencast.Core/          # 零第三方依赖核心库（netstandard2.0 + net8.0）
│   ├── Zencast.DesktopHost/   # Mac/Win/Linux 本机联调宿主（none/mpv/vlc/iina）
│   └── Zencast.TizenApp/      # 三星 Tizen .NET NUI 界面 + 硬解与相框渲染
├── tests/
│   └── Zencast.Core.Tests/    # xUnit 单元测试与 HTTP/SOAP 集成测试
├── docs/
│   ├── architecture.md        # 架构设计与防盗链代理说明
│   ├── research.md            # 竞品调研与 Tizen 5.0–9.0 兼容矩阵
│   └── roadmap.md             # 产品规划与里程碑记录
└── .github/workflows/build.yml
```

</details>

---

## 权限与隐私说明

Zencast 遵循 MIT 协议完全开源，**无任何广告、无统计上报、无后台外连**，仅在 [`tizen-manifest.xml`](src/Zencast.TizenApp/tizen-manifest.xml) 中申请运行必需的 3 项最小权限：

| 权限 | 用途 |
| :--- | :--- |
| `http://tizen.org/privilege/internet` | 运行本地 DLNA HTTP/SOAP 服务、SSDP UDP 组播发现与本地流媒体代理 |
| `http://tizen.org/privilege/network.get` | 获取电视局域网 IPv4 地址用于 SSDP 广播与控制台二维码生成 |
| `http://tizen.org/privilege/display` | 视频或照片投屏展示期间保持屏幕常亮（`PowerLock.DisplayNormal`） |

---

## 开发者联调

无需三星电视或 Tizen 模拟器，可在 macOS / Windows / Linux 本机直接联调协议、代理与网页控制台：

1. 安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（Apple Silicon Mac 请选择 `macOS Arm64`）。
2. 启动桌面宿主：
   ```bash
   dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv
   ```
   - `--name <名称>`：投屏列表显示名称（默认 `Zencast Mac`）
   - `--port <端口>`：HTTP/SOAP/代理端口（默认 `8088`）
   - `--ip <局域网IP>`：手动指定对外广播的局域网 IP
   - `--lang <auto|zh-CN|en>`：指定宿主机日志/默认语言（默认 `auto`）
   - `--player <none|mpv|vlc|iina>`：`none` 仅模拟播放与输出日志，`mpv` / `vlc` / `iina` 拉起本地播放器播放代理流
3. 运行全量单元测试与集成测试：
   ```bash
   dotnet test Zencast.sln -c Release
   ```

**延伸阅读**：[架构设计](docs/architecture.md) · [技术与生态调研](docs/research.md) · [产品规划 Roadmap](docs/roadmap.md)

---

<div align="center">
本项目基于 <a href="LICENSE">MIT 协议</a> 开源。
</div>
