# Zencast 产品规划与功能待办

本文档记录 Zencast 面向普通客厅用户的体验打磨想法与后续版本规划。

---

## 待实现（v0.4.0 候选）

### 1. 标准 DLNA 外挂字幕渲染（SRT / WebVTT）
**背景与动机**：  
海外主流 DLNA 发送端（Web Video Caster、BubbleUPnP、Jellyfin、Kodi 等）普遍通过 `DIDL-Lite`（如 `<sec:CaptionInfoEx>`、`<res protocolInfo="...text/srt...">`、`<pv:subtitleFileUri>`）下发外挂字幕，而三星系统自带 DLNA 对外挂字幕支持残缺。

**设计思路**：
- 在 `SoapParser` 中解析外挂字幕 URI，通过本地 `/proxy` 拉取并解析 SRT / WebVTT 时间轴；
- 轮询播放器当前进度，在 NUI 视频透明打洞层上方用 `TextLabel` 自绘中英文字幕叠加层，规避跨代 Tizen 固件原生字幕渲染 Bug。

---

### 2. 提交 `Apps2Samsung/tizen-community-packages` 社区收录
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
  - 极简客厅待机页 + 二级「设置与调试」浮层（遥控器 `OK / ▲ / 菜单` 呼出，支持设备名称预设切换、原生软键盘自由改名、网速/幽默文案/语言直控，以及收纳 `/cast` 二维码与局域网诊断）；
  - 打通 `v*` tag 自动校验并发布 GitHub Release（挂载 `.tpk` + `SHA256SUMS.txt`）及英文主 `README.md` / 中文 `README.zh-CN.md`。
