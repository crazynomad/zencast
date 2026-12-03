# Zencast

面向 **三星 Tizen OS 智能电视** 的开源中文 DLNA 投屏增强接收端（电视版 Macast 思路）：无广告、内置本地防盗链 HTTP 代理、中文 UTF-8 友好、可通过 **Apps2Samsung** 一键签名侧载到三星真机。

> 当前为 **Phase 1 PoC** 骨架，采用 `Zencast.Core`（纯 .NET 8）+ `DesktopHost` / `TizenApp` 解耦架构，可在没有本地 x86 Tizen TV 模拟器的情况下，直接在 Mac/PC 本机与手机联调协议和代理，并通过 GitHub Actions 自动产出 `.tpk` 安装包供回家真机验收。

---

## 核心特性（Phase 1）

- **标准 UPnP / DLNA MediaRenderer (`AVTransport` + `RenderingControl`)**
  - UDP `239.255.255.250:1900` SSDP 组播发现（支持 `SO_REUSEADDR` 端口复用，定时发送 `ssdp:alive` / `ssdp:byebye`）。
  - 兼容手机端 B 站、爱奇艺、腾讯视频、优酷、夸克、网盘等中文 App 的标准 DLNA 投屏。
- **内置本地 HTTP 防盗链反向代理 (`/proxy`)**
  - 针对国内视频 CDN（如 `bilivideo.com` / `bilivideo.cn` / `iqiyi.com` / `youku.com` / `quark.cn` / `miguvideo.com` 等）自动补全 `Referer` / `User-Agent`，完整透传 `Range`（支持拖拽进度）与 `302` 重定向，并自动重写 `.m3u8` 相对/绝对分片与密钥路径，流式转发不占内存。
- **跨代三星电视通用兼容（Tizen 5.0+ / API 5+）**
  - `Zencast.Core` 支持 `netstandard2.0` + `net8.0` 双目标，`Zencast.TizenApp` 默认构建 Tizen 5.0+（API 5）通用 `.tpk`，前向兼容 2019 年起的三星 Tizen 5.0/5.5 至 9.0+ 智能电视。
- **客厅 10-foot 体验与遥控器播控（v0.2.0）**
  - **大屏待机页 + 扫码控制台**：开机即展示设备名称、投屏三步引导与动态生成的 `/cast` 二维码，手机扫一扫即可远程播控、手动推链与修改电视名称（持久化保存并实时刷新 SSDP）。
  - **悬浮播控 OSD 与防息屏**：起播自动透明打洞进入全屏视频，支持遥控器 `OK`（播放/暂停）、`◀ / ▶`（快退/快进 10 秒防抖预览）、`▲ / ▼`（唤出进度栏与中文剧集标题）、`返回`（先停止回待机页再退出），播放期间自动防息屏/屏保。
- **开箱即用的网页调试控制台**
  - `http://<IP>:8088/logs`：实时自动刷新的深色网页日志台（无需电视插线或折腾 `sdb dlog`）。
  - `http://<IP>:8088/cast`：手机/电脑网页遥控器，集成了远程播控、手动推链测试与电视改名功能。

---

## 项目结构

```text
zencast/
├── src/
│   ├── Zencast.Core/          # 零第三方依赖核心库（netstandard2.0 + net8.0：SSDP/UPnP/SOAP/M3U8代理/日志）
│   ├── Zencast.DesktopHost/   # Mac/Win/Linux 本机联调宿主（支持 none/mpv/vlc/iina）
│   └── Zencast.TizenApp/      # 三星 Tizen .NET NUI 薄壳（调用 Tizen.Multimedia.Player 硬解）
├── tests/
│   └── Zencast.Core.Tests/    # xUnit 单元测试与 HTTP/SOAP 集成测试
├── docs/
│   ├── architecture.md        # 架构设计与国内视频适配说明
│   └── research.md            # 竞品分析、Tizen 5.0–9.0 兼容矩阵与国内 App DLNA 调研
├── .github/workflows/
│   └── build.yml              # CI：编译测试 Core+Desktop，并自动构建 .tpk Artifact
├── Zencast.sln                # 通用开发与测试解决方案（无需 Tizen Workload）
└── Zencast.Tizen.sln          # Tizen 应用解决方案
```

---

## 快速开始

### 1. Mac / PC 本机联调（无需三星电视和模拟器）

1. 安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（Apple Silicon Mac 请选择 `macOS Arm64`）。
2. 启动桌面宿主：

```bash
dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv
```

可选参数：
- `--name <名称>`：投屏列表显示名称（默认 `Zencast TV`）
- `--port <端口>`：HTTP/SOAP/代理服务端口（默认 `8088`）
- `--ip <局域网IP>`：手动指定对外广播的局域网 IP（默认自动识别）
- `--player <none|mpv|vlc|iina>`：`none` 仅模拟播放状态并输出日志（默认），`mpv` / `vlc` / `iina` 会直接拉起本地播放器硬解或软解播放代理流

3. 手机连接同一 Wi-Fi，打开 B 站 / 网盘等 App 点击投屏即可搜索到 `Zencast Mac`；也可在浏览器打开 `http://127.0.0.1:8088/logs` 查看实时日志，或打开 `/cast` 手动贴入视频 URL 测试。

### 2. 回家在三星电视真机验收（Apps2Samsung 一键侧载）

1. 每次推送到 `main` 后，GitHub Actions 的 `tizen-tpk` 任务会自动构建并上传 `zencast-tizen-tpk` 产物（`.tpk`）。
2. 在电视 **Apps** 界面用遥控器按 `12345` 开启 **Developer Mode**，填入电脑/手机 IP 并重启电视。
3. 使用 **Apps2Samsung** 选择下载好的 `.tpk` 一键签名并安装到三星电视。
4. 在电视打开 **Zencast** 待机页，用手机或电脑浏览器访问屏幕显示的 `http://<电视IP>:8088/logs` 进行实时排障。

---

## Phase 1 真机 PoC 验收清单

> 兼容性说明：关于覆盖 **Tizen 5.0/5.5–9.0+** 老款与新款三星电视的 API/TFM 兼容方案，以及 B 站/爱奇艺/腾讯/优酷 DLNA 怪癖与差距分析，详见 [技术与生态调研报告](docs/research.md)。

- [ ] **UDP 1900 端口复用**：确认 `.tpk` 在三星真机上使用 `SO_REUSEADDR` 能稳定收到同网段手机发出的 SSDP `M-SEARCH` 组播包（`/logs` 中可见发现日志）。
- [ ] **入站 TCP 8088 可达性**：确认手机/电脑浏览器可以直接打开 `http://<电视IP>:8088/logs` 和 `/description.xml`，未被电视系统防火墙拦截。
- [ ] **本地代理 + 原生硬解**：通过 `/cast` 或手机投屏触发 `http://127.0.0.1:8088/proxy?url=...`，验证 `Tizen.Multimedia.Player` 正常起播、Pause/Resume、Seek 拖拽进度与中文剧集标题解析。

---

## 许可证

[MIT](LICENSE)
