# Zencast 架构设计

> 延伸阅读：竞品对比、Tizen 5.0–9.0+ 版本兼容矩阵、国内四大视频 App DLNA 协议怪癖及 Phase 1 骨架差距分析，请参阅 [技术与生态调研报告](research.md)。

## 1. 总体架构

Zencast 采用 **协议核心与平台壳完全解耦** 的分层架构，核心业务逻辑（约 80%）沉淀在纯 .NET 8、零外部依赖的 `Zencast.Core` 中，平台层仅负责 UI 呈现与播放器引擎桥接。

```mermaid
flowchart LR
    Phone["手机 App (B站 / 爱优腾 / 夸克 / 浏览器)"]
    SSDP["SsdpServer (UDP 239.255.255.250:1900)"]
    HTTP["DlnaHttpServer (TCP :8088)"]
    SOAP["SoapParser + UPnP AVTransport / RenderingControl"]
    Proxy["MediaProxyHandler (/proxy) + CdnHeaderRules"]
    WebUI["Web 调试台 (/logs, /cast)"]
    Backend["IMediaPlayerBackend"]
    Desktop["DesktopPlayerBackend (none / mpv / vlc)"]
    Tizen["TizenPlayerBackend (Tizen.Multimedia.Player)"]

    Phone <-->|"M-SEARCH / NOTIFY"| SSDP
    Phone -->|"GET /description.xml & POST SOAP"| HTTP
    HTTP --> SOAP
    HTTP --> WebUI
    SOAP -->|"重写为 127.0.0.1:8088/proxy?url=..."| Backend
    WebUI -->|"手动推链测试"| Backend
    Backend -->|"请求本地代理流 + Range"| Proxy
    Proxy -->|"注入 Referer / UA + 跟随 302"| Phone
    Backend --> Desktop
    Backend --> Tizen
```

---

## 2. 为什么需要本地 HTTP 反向代理（`/proxy`）

国内视频 App 通过标准 DLNA 推送给电视的视频 URL，经常出现“电脑浏览器能放、电视原生播放器报错或 403”的问题，常见原因包括：

1. **防盗链 Header 校验**：例如 B 站 CDN（`*.bilivideo.com` / `*.bilivideo.cn`）会校验 `Referer: https://www.bilibili.com/` 与桌面端 `User-Agent`，而原生电视播放器默认请求头不带这些字段。
2. **重定向与分片兼容性**：部分 CDN 会返回多次 `302` 跳转到临时签名节点，或对客户端 `User-Agent` 有特定白名单限制。
3. **拖拽进度（Range 请求）**：电视播放器依赖 HTTP `206 Partial Content` 和 `Content-Range` 进行快进/Seek。

`MediaProxyHandler` 的处理策略：
- **不落盘、不整包缓存**：使用 `HttpCompletionOption.ResponseHeadersRead` 直接将上游流与 `Content-Type` / `Content-Length` / `Content-Range` / `Accept-Ranges` 透传给播放器。
- **透传 `Range` 请求头**：保证大文件 MP4 / MKV 拖动进度条时能精确请求对应字节区间。
- **规则表驱动（`CdnHeaderRules`）**：按域名后缀自动注入对应中文平台所需的 `Referer` 和 `User-Agent`（使用 `TryAddWithoutValidation` 避免非标准值触发校验异常）。

---

## 3. Tizen TV 平台关键约束与应对

| 约束点 | 平台现状 | Zencast 应对方案 |
| :--- | :--- | :--- |
| **无后台常驻 Service** | 三星 Tizen 对 UI 应用切后台后会挂起（Suspend）网络线程 | 定位为“打开 App 处于待机页即可投屏”的前台接收端，保持待机页极简低功耗 |
| **真机调试成本高** | Apple Silicon Mac 无法跑官方 x86 模拟器，且 `sdb dlog` 繁琐 | 内置 `http://<TV-IP>:8088/logs` 网页实时日志台与 `/cast` 手动推链页 |
| **SSDP 端口冲突风险** | 电视系统自身已占用 UDP `1900` | 使用 `SocketOptionName.ReuseAddress = true` 复用绑定，若被系统拦截则降级记录告警不崩溃 |
| **私有协议限制** | 乐播 Lelink 为闭源协议、Miracast 需系统级 Wi-Fi Direct 权限 | 聚焦标准 DLNA + 本地代理，后续阶段可扩展开源 FCast 协议 |

---

## 4. 演进路线图

- **Phase 1（当前）：PoC 与骨架落地**
  - 完成 `Zencast.Core`（SSDP + UPnP AVTransport/RenderingControl + 本地防盗链代理 + 网页日志/推链测试页）。
  - 完成 `DesktopHost` 本机联调与 `TizenApp` 最小 NUI 播放壳。
  - 通过 GitHub Actions 自动化构建与测试，产出 `.tpk` 供真机验收。
- **Phase 1.5（基于调研的加固阶段）：Tizen 5.0+ 兼容与四大国内 App 协议适配**
  - 将 `Zencast.Core` 扩展至 `netstandard2.0`，补充 `tizen50`（API 5）通用兼容包，覆盖 2019 年起的三星 Tizen 5.0/5.5–9.0+ 机型。
  - 强化 `/proxy`（M3U8 清单实时重写、手动 302 重定向保留头、分平台 UA/域名规则）与 SOAP/HTTP 容错（未转义 `&`、`chunked`、`100-continue`、播放器状态互斥锁）。
- **Phase 2：中文生态深度增强**
  - 支持 M3U8 清单实时重写（将分片路径也经由 `/proxy` 转发，并注入 Header）。
  - 支持外挂中文字幕（SRT/ASS/WebVTT）加载与电视端 OSD 进度条/选集提示。
  - 兼容开源 **FCast** 协议及自建轻量桌面/移动端伴侣推流。
- **Phase 3：TV 端体验打磨与社区分发**
  - 完善遥控器按键交互、播放历史记录、多分辨率切换。
  - 提供多代 Tizen API 兼容包并向 `Apps2Samsung/tizen-community-packages` 提交收录。
