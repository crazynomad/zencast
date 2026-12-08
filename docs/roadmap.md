# Zencast 产品规划与功能待办

本文档记录 Zencast 面向普通客厅用户的体验打磨想法与后续版本规划。

---

## 待实现（v0.3.x / v0.4.0 候选）

### 1. 极简客厅待机页 + 二级「设置与调试」浮层（高优）
**背景与动机**：  
当前待机页（[StandbyView.cs](../src/Zencast.TizenApp/Ui/StandbyView.cs)）直接在首页展示了手机控制台二维码、局域网 IP、UDP 1900 SSDP 状态与日志链接，对家庭客厅里的普通观众没有帮助，反而显得像工具/调试页面。

**设计方案**：
- **一级主待机页（面向家人与访客，极简聚焦）**
  - 居中突出展示 **电视设备名称**（如 `Zencast Samsung TV`）与绿色在线徽章（`● 已就绪` / `● DLNA Ready`）。
  - 仅保留一句清晰的操作引导：`打开手机视频 App，点击右上角「TV 投屏」选择此名称`（随系统语言自动切换中/英文）。
  - 底部角落放置一行克制提示：`按 [菜单 / ▲ / OK] 打开设置与调试`。
  - 首页不再直接露出 `/cast` 二维码、局域网 IP、UDP 1900、`/logs` URL 等极客信息。
- **二级「设置与调试」浮层（按遥控器 `菜单 / ▲ / OK` 呼出，`返回` 关闭）**
  - **左侧：遥控器直控设置项**（`▲ / ▼` 选择、`OK` / `◀ / ▶` 调节，无需掏手机）：
    1. **设备名称（三种改名方式并存）**：
       - **遥控器 `◀ / ▶` 一键切换预设**：在 `Zencast Samsung TV`、`客厅三星电视` / `Living Room TV`、`卧室三星电视` / `Bedroom TV`、`书房三星电视` / `Study TV` 等常用房间名间快速切换，立即持久化并刷新 SSDP 广播；
       - **遥控器按 `OK` 自由输入**：聚焦 NUI `TextField` 唤起三星电视原生系统软键盘自由输入（编辑态下按键优先让渡给输入法），确认后保存并刷新 SSDP；
       - **扫码改名**：仍可通过右侧 `/cast` 二维码在手机键盘输入保存。
    2. **实时网速浮窗**：播放与缓冲时显示实时下载速度（开启 / 关闭）。
    3. **客厅轻幽默文案**：缓冲时显示轻松幽默提示或极简提示（开启 / 关闭）。
    4. **界面语言（Language）**：`自动（跟随系统）` / `简体中文` / `English`，切换后实时热刷新。
  - **右侧：高级功能与调试区**：
    - 手机控制台 `/cast` 二维码（用于远程播控、手动推链测试、手机键盘改名）
    - 局域网 IP、SSDP 发现状态、`/logs` 实时日志地址

---

### 2. 标准 DLNA 外挂字幕渲染（SRT / WebVTT）
**背景与动机**：  
海外主流 DLNA 发送端（Web Video Caster、BubbleUPnP、Jellyfin、Kodi 等）普遍通过 `DIDL-Lite`（如 `<sec:CaptionInfoEx>`、`<res protocolInfo="...text/srt...">`、`<pv:subtitleFileUri>`）下发外挂字幕，而三星系统自带 DLNA 对外挂字幕支持残缺。

**设计思路**：
- 在 `SoapParser` 中解析外挂字幕 URI，通过本地 `/proxy` 拉取并解析 SRT / WebVTT 时间轴；
- 轮询播放器当前进度，在 NUI 视频透明打洞层上方用 `TextLabel` 自绘中英文字幕叠加层，规避跨代 Tizen 固件原生字幕渲染 Bug。

---

### 3. 提交 `Apps2Samsung/tizen-community-packages` 社区收录
- 完成 `v0.3.0` 真机验收并打 tag 发布首个 GitHub Release（挂载通用 `tizen50` `.tpk` 与 `SHA256SUMS.txt`）后，向 `Apps2Samsung/tizen-community-packages` 提交 `packages/crazynomad__zencast.json`（`category: "casting"`），让三星电视用户可在 Apps2Samsung 客户端中一键搜索安装。

---

## 已完成里程碑

- **v0.1.x**：标准 UPnP/DLNA `AVTransport` + `RenderingControl`、反防盗链代理与 `.m3u8` 代理重写、`tizen50`（API 5.0）跨代通用 `.tpk`、Tizen NUI 透明打洞全屏硬解。
- **v0.2.0**：10-foot 待机页、悬浮播控 OSD、遥控器快进快退 10 秒防抖、本地 `/qr.png` 与 `/cast` 手机控制台、512×512 高清图标。
- **v0.2.1**：跨主机 `302` 重定向保头、畸形 SOAP 与 `chunked` 容错、显式协议栈列表与 `SetNextAVTransportURI` 自动连播。
- **v0.2.2**：客厅级零黑话幽默缓冲卡片、播中 `BufferingProgressChanged` 进度胶囊、人话错误翻译，以及代理实测实时网速浮窗与 `/cast`、遥控器开关。
- **v0.3.0**：
  - 全链路中英双语国际化（Tizen `SystemSettings.LocaleLanguage` + Web `Accept-Language` 自动适配与手动切换）；
  - 标准 DLNA 照片投屏与全屏相框（`ConnectionManager` 图片协议声明、JPEG EXIF 自动转正、降采样防 OOM、25 MB 限制、快划防竞态、遥控器 90° 旋转）；
  - 修复海外 `akamaized.net` 误注 B 站 Referer 与 `.m3u8` Gzip/Deflate 解压兼容；
  - 打通 `v*` tag 自动校验并发布 GitHub Release（挂载 `.tpk` + `SHA256SUMS.txt`）及英文主 `README.md` / 中文 `README.zh-CN.md`。
