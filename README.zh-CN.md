<div align="center">

<img src="docs/assets/zencast-icon.svg" alt="Zencast Logo" width="104" height="104" />

# Zencast

**专为三星智能电视打造的免费、无广告投屏接收端**

把手机里的视频和照片干净地投上三星电视 —— 没有开屏贴片广告、不收费、告别莫名其妙的黑屏报错。

<p>
  <a href="https://github.com/crazynomad/zencast/releases"><img src="https://img.shields.io/github/v/release/crazynomad/zencast?style=for-the-badge&include_prereleases&label=Latest%20Release&color=0ea5e9" alt="Latest Release" /></a>
  <img src="https://img.shields.io/badge/三星电视-2019款及以后%20(Tizen%205.0%2B)-1428a0?style=for-the-badge&logo=samsung&logoColor=white" alt="Samsung TV 2019+" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/开源免费-MIT-10b981?style=for-the-badge" alt="MIT License" /></a>
  <a href="https://github.com/crazynomad/zencast/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/crazynomad/zencast/build.yml?style=for-the-badge&label=Build" alt="Build" /></a>
</p>

[English](README.md) · **简体中文**

[界面预览](#界面预览) · [为什么需要它](#为什么需要-zencast) · [日常怎么用](#日常怎么用) · [三分钟安装](#三分钟安装) · [遥控器按键](#遥控器按键) · [隐私与权限](#隐私与权限) · [开发者专区](#开发者专区)

</div>

---

## 界面预览

| 极简客厅首页 | 设置与扫码控制台 |
| :---: | :---: |
| <img src="docs/assets/screenshots/standby-en.png" alt="极简客厅首页" width="420" /> | <img src="docs/assets/screenshots/settings-en.png" alt="设置与扫码控制台" width="420" /> |
| **播放进度条与实时网速** | **手机网页遥控器 (`/cast`)** |
| <img src="docs/assets/screenshots/playback-en.png" alt="播放进度条与实时网速" width="420" /> | <img src="docs/assets/screenshots/web-console-en.png" alt="手机网页遥控器" width="260" /> |

---

## 为什么需要 Zencast

三星电视画质很好还没有开机广告，但一到手机投屏就特别闹心：**系统自带投屏放国内视频 App 经常转圈黑屏**，而第三方商业投屏软件要么 **装不上**，要么 **每次投屏都要看 30 秒广告、开会员**。Zencast 就是为了彻底解决这个烦恼而做的：

| 日常投屏体验 | 三星自带投屏 | 商业投屏软件 | **Zencast** |
| :--- | :---: | :---: | :---: |
| **彻底免费、零开屏/贴片广告** | ✅ | ❌ | ✅ |
| **B 站 / 爱奇艺 / 腾讯 / 优酷 / 咪咕 / 网盘一投就播** | ❌ 经常失败 | ⚠️ 时好时坏 | ✅ |
| **拖拽快进顺畅 & 追剧自动连播下一集** | ❌ | ⚠️ 常需付费 | ✅ |
| **手机照片直接投屏 & 竖屏照片自动转正** | ⚠️ 经常歪掉 | ⚠️ 带广告/限免 | ✅ |
| **客厅极简大屏界面，老人小孩都能用** | ❌ | ❌ | ✅ |
| **2019 年至今三星电视通用，不用再买电视盒子** | 系统内置 | ❌ 商店下架/限制多 | ✅ |
| **无需登录账号，不上传任何隐私数据** | ✅ | ❌ | ✅ |

---

## 日常怎么用

### 🎬 追剧看视频，点一下就能播
打开手机上的 **B 站、爱奇艺、腾讯视频、优酷、咪咕视频、夸克网盘**（或 VLC / BubbleUPnP 等），点播放页右上角的 **「TV 投屏」**，选中你的三星电视名字就行。加载快、快进不卡顿，剧集播完还能自动接下一集，全程无广告。

### 🖼️ 家人聚会，大屏看手机照片
支持从安卓原生相册、网盘或常见投屏 App 直接把照片甩上电视。手机拍的竖屏照片会自动帮你转正、高清大图自动适配电视屏幕不闪退；想换个角度，拿电视遥控器按左/右键就能随时旋转 90°。

### 🛋️ 像电视自带功能一样干净顺手
- **极简客厅首页**：打开后屏幕中间只显示你的电视名字（比如 *客厅三星电视*）、在线状态和一句提示，没有任何复杂的网址或代码，客人来了看着也舒服。
- **坐沙发上就能改设置**：在首页按遥控器 `OK`、`▲` 或 `菜单` 键就能打开设置：
  - **改电视名字**：左右键一键切换 `客厅三星电视 / 卧室三星电视 / 书房三星电视`，也可以按 `OK` 弹出电视键盘自由取名；
  - **实用小开关**：随时开关右上角 **实时下载网速**、切换 **轻松幽默 / 极简** 的加载提示语，以及切换 **简体中文 / English / 自动**。
- **手机扫码当备用遥控器**：不想用遥控器打字时，用微信或浏览器扫一下设置里的二维码，就能直接用手机改名字、暂停快进，或者粘贴视频链接推送播放，不用装任何手机 App。

---

## 三分钟安装

> [!TIP]
> **不需要懂编程，也不用装复杂的官方开发软件。** 无论你是 Windows、Mac、安卓手机还是 iPhone，都可以用免费的 **Apps2Samsung** 工具一键装到三星电视上。

1. **下载安装包**：前往 [**GitHub Releases**](https://github.com/crazynomad/zencast/releases) 下载最新的 `.tpk` 文件。
2. **开启电视开发者模式**：
   - 在三星电视进入 **Apps（应用）** 界面。
   - 用遥控器连续按 **`1` `2` `3` `4` `5`**。
   - 把 **Developer Mode（开发者模式）** 设为 **开启**，输入你电脑或手机的局域网 IP 地址，然后 **重启电视**（长按电源键或拔插电源）。
3. **一键安装到电视**：
   - 打开 **Apps2Samsung**，连接电视并选择刚下载的 `.tpk` 文件点击安装（工具会自动帮你完成签名和推送）。
   - 在电视打开 **Zencast**，手机连上同一个 Wi-Fi 就能直接投屏了。

---

## 遥控器按键

| 当前画面 | 按键 | 作用 |
| :--- | :--- | :--- |
| **极简待机页** | `OK` / `▲` / `菜单` | 打开设置与扫码控制台 |
| | `返回` | 退出 Zencast |
| **设置与调试浮层** | `▲` / `▼` | 上下选择设置项 |
| | `◀` / `▶` | 切换房间名字预设、开关选项或中英文 |
| | `OK` | 在设备名称上弹出电视键盘打字改名；其余项直接切换 |
| | `返回` / `菜单` | 关闭设置面板（打字时按 `返回` 取消输入） |
| **看视频时** | `OK` / `播放-暂停` | 播放 / 暂停 |
| | `◀` / `▶` | 快退 / 快进 10 秒 |
| | `▲` / `▼` | 呼出底部进度条与剧集标题 |
| | `Info` / `0` | 显示 / 隐藏右上角实时网速 |
| | `返回` | 停止播放并回到待机页 |
| **看照片时** | `◀` / `▶` | 左转 / 右转 90° |
| | `OK` / `▲` / `▼` | 显示 / 隐藏底部照片信息条 |
| | `返回` | 退出看图回到待机页 |

---

## 隐私与权限

Zencast **完全在你的家庭局域网内本地运行**，没有任何广告、不要求注册账号，也不会向外界上传任何观看记录或设备信息。软件仅申请运行必需的 3 项最小系统权限：

| 权限名称 | 实际用途 |
| :--- | :--- |
| 网络访问 (`privilege/internet`) | 让同 Wi-Fi 的手机能搜到电视，并拉取你投屏的视频和照片内容。 |
| 读取网络信息 (`privilege/network.get`) | 获取电视当前的局域网 IP，用于手机发现与生成扫码控制地址。 |
| 保持屏幕常亮 (`privilege/display`) | 看视频或看照片时防止电视自动息屏进入屏保。 |

---

## 开发者专区

<details>
<summary><b>技术架构、<code>sdb</code> 命令行安装、本机无电视联调与工程文档</b></summary>

### 架构与数据流

```mermaid
flowchart LR
    Phone["手机 App / 相册 / 浏览器"] <-->|"SSDP UDP 1900"| SSDP["SsdpServer"]
    Phone -->|"UPnP XML & SOAP"| HTTP["DlnaHttpServer (:8088)"]
    Phone -.->|"扫码 / 网页直连"| WebUI["/cast 与 /logs"]
    HTTP -->|"视频 / 图片 URL"| Backend["TizenPlayerBackend"]
    Backend -->|"代理拉流 / 类型探测"| Proxy["MediaProxyHandler (/proxy)"]
    Proxy -->|"Referer/UA + 302 + M3U8/Gzip"| Upstream["上游视频 CDN / 媒体源"]
    Backend -->|"硬解播放"| Video["Tizen.Multimedia.Player"]
    Backend -->|"EXIF 转正 + 降采样"| Photo["PhotoOverlayView"]
```

- **`Zencast.Core`**：零第三方依赖纯 .NET 核心库（`netstandard2.0` + `net8.0`），实现 SSDP 组播（`SO_REUSEADDR` + `SO_REUSEPORT`）、畸形 XML / `chunked` 容错 SOAP 解析、`MediaProxyHandler`（分 CDN `Referer` / `UA` 注入、跨主机 `302` 重定向保头、`gzip`/`deflate` `.m3u8` 解压与分片重写、`Range` 透传）、图片尺寸及 JPEG EXIF Orientation 零依赖解析、以及中英双语文案。
- **`Zencast.TizenApp`**：基于 `Tizen.NET.Sdk/1.2.1` 编译为 `tizen50`（API 5）通用 `.tpk`，前向兼容 2019 年起的三星 Tizen 5.0–9.0+ 智能电视。

### `sdb` 命令行安装

1. 开启电视开发者模式并执行 `sdb connect <电视IP>`。
2. 使用绑定电视 DUID 的三星开发者证书重签 `org.zencast.tv-*.tpk`。
3. 执行 `sdb install org.zencast.tv-*.tpk`。

### 无电视本机联调（`DesktopHost`）

在 Mac / Windows / Linux 上直接联调协议与 `/cast`、`/logs` 网页（需安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)）：

```bash
dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv
dotnet test Zencast.sln -c Release
```

可选参数：`--name`、`--port`、`--ip`、`--lang <auto|zh-CN|en>`、`--player <none|mpv|vlc|iina>`。

### 延伸文档
- [架构设计与防盗链说明](docs/architecture.md)
- [Tizen 5.0–9.0 兼容矩阵与国内 App 调研](docs/research.md)
- [产品规划与路线图](docs/roadmap.md)

</details>

---

<div align="center">
为更干净的客厅体验而作 · 基于 <a href="LICENSE">MIT 协议</a> 开源。
</div>
