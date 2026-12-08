<div align="center">

<img src="docs/assets/zencast-icon.svg" alt="Zencast Logo" width="104" height="104" />

# Zencast

**Ad-free video & photo casting for Samsung Smart TVs**

Cast videos and photos from your phone to your Samsung TV cleanly — no pre-roll ads, no paywalls, no mysterious playback errors.

<p>
  <a href="https://github.com/crazynomad/zencast/releases"><img src="https://img.shields.io/github/v/release/crazynomad/zencast?style=for-the-badge&include_prereleases&label=Latest%20Release&color=0ea5e9" alt="Latest Release" /></a>
  <img src="https://img.shields.io/badge/Samsung%20TV-2019%2B%20(Tizen%205.0%2B)-1428a0?style=for-the-badge&logo=samsung&logoColor=white" alt="Samsung TV 2019+" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/Free%20%26%20Open%20Source-MIT-10b981?style=for-the-badge" alt="Free & Open Source" /></a>
  <a href="https://github.com/crazynomad/zencast/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/crazynomad/zencast/build.yml?style=for-the-badge&label=Build" alt="Build" /></a>
</p>

**English** · [简体中文](README.zh-CN.md)

[Screenshots](#screenshots) · [Why Zencast](#why-zencast) · [What You Can Do](#what-you-can-do) · [3-Minute Setup](#3-minute-setup) · [Remote Controls](#remote-controls) · [Privacy](#privacy--permissions) · [For Developers](#for-developers)

</div>

---

## Screenshots

| Minimalist Home Screen | Settings & QR Overlay |
| :---: | :---: |
| <img src="docs/assets/screenshots/standby-en.png" alt="Minimalist Home Screen" width="420" /> | <img src="docs/assets/screenshots/settings-en.png" alt="Settings & QR Overlay" width="420" /> |
| **Playback Controls & Live Speed** | **Phone Web Remote (`/cast`)** |
| <img src="docs/assets/screenshots/playback-en.png" alt="Playback Controls & Live Speed" width="420" /> | <img src="docs/assets/screenshots/web-console-en.png" alt="Phone Web Remote" width="260" /> |

---

## Why Zencast

Samsung TVs have stunning screens, but casting from your phone often leaves you stuck between two bad choices: the TV's built-in receiver fails to load many streaming apps, while third-party casting apps fill your living room with pop-up ads and subscriptions.

| Everyday Experience | Built-in TV Casting | Commercial Cast Apps | **Zencast** |
| :--- | :---: | :---: | :---: |
| **100% Free & Zero Ads** | ✅ | ❌ | ✅ |
| **Works reliably with Bilibili, iQIYI, VLC, BubbleUPnP & more** | ❌ Often fails | ⚠️ Hit or miss | ✅ |
| **Smooth seeking & automatic next-episode playback** | ❌ | ⚠️ Paid tier | ✅ |
| **Photo casting with portrait auto-rotation** | ⚠️ Upside-down / cramped | ⚠️ Ads / Paywall | ✅ |
| **Clean living-room screen anyone in the family can use** | ❌ | ❌ | ✅ |
| **Works on 2019–2026+ Samsung TVs (no extra TV box needed)** | Built-in | ❌ Often removed | ✅ |
| **No account login, no tracking** | ✅ | ❌ | ✅ |

---

## What You Can Do

### 🎬 Watch Videos on the Big Screen Without Ads
Open your favorite video app (Bilibili, iQIYI, Tencent Video, Youku, Migu, Quark, BubbleUPnP, VLC, Web Video Caster, etc.), tap the **TV / Cast** button, and choose your Samsung TV. Zencast handles tricky video links behind the scenes so playback starts fast, scrubbing feels responsive, and multi-episode shows roll right into the next episode.

### 🖼️ Share Photos from Your Phone
Cast photos directly from supported Android galleries, cloud drives, or DLNA apps. Portrait photos taken on your phone rotate upright automatically, large high-megapixel shots load safely without crashing your TV, and you can still rotate any photo 90° anytime with the TV remote.

### 🛋️ Designed for Family Living Rooms
- **Calm, Minimalist Home Screen**: When idle, your TV shows only its friendly name (e.g., *Living Room TV*), a green ready badge, and one simple line of instructions — no technical clutter.
- **Customize Right from Your Couch**: Press `OK`, `▲`, or `Menu` on your TV remote to switch room names (`Living Room TV`, `Bedroom TV`, etc.) or type any custom name with the TV keyboard, toggle the subtle top-right live download speed badge, switch between playful or minimal loading messages, and pick **English / 简体中文 / Auto**.
- **Handy Phone Backup Remote**: Prefer typing on your phone? Scan the QR code inside Settings & Debug to rename your TV, pause/seek playback, or paste a video link directly from your phone browser — no extra app needed.

---

## 3-Minute Setup

> [!TIP]
> **No computer skills or heavy developer tools required.** You can install Zencast onto your Samsung TV from a Windows PC, Mac, Linux, Android phone, or iPhone using the free **Apps2Samsung** tool.

1. **Download Zencast**: Grab the latest `.tpk` file from [**GitHub Releases**](https://github.com/crazynomad/zencast/releases).
2. **Turn on Developer Mode on your TV**:
   - Open **Apps** on your Samsung TV.
   - Using your remote, press **`1` `2` `3` `4` `5`**.
   - Switch **Developer Mode** to **On**, type in your computer or phone's local Wi-Fi IP address, and **restart the TV**.
3. **Install with Apps2Samsung**:
   - Open **Apps2Samsung**, select your TV, pick the downloaded `.tpk` file, and click **Install**.
   - Launch **Zencast** on your TV, make sure your phone is on the same Wi-Fi, and start casting!

---

## Remote Controls

| When You Are On… | Press | What Happens |
| :--- | :--- | :--- |
| **Home Screen** | `OK` / `▲` / `Menu` | Open Settings & QR Console |
| | `Back` | Close Zencast |
| **Settings Overlay** | `▲` / `▼` | Move between options |
| | `◀` / `▶` | Switch room name presets, toggles, or language |
| | `OK` | Open TV keyboard to type a custom name (or toggle option) |
| | `Back` / `Menu` | Close Settings |
| **Watching a Video** | `OK` / `Play-Pause` | Play / Pause |
| | `◀` / `▶` | Jump backward / forward 10 seconds |
| | `▲` / `▼` | Show progress bar & episode title |
| | `Info` / `0` | Show / hide live download speed badge |
| | `Back` | Stop video and return to home screen |
| **Viewing a Photo** | `◀` / `▶` | Rotate photo 90° left / right |
| | `OK` / `▲` / `▼` | Show / hide photo details bar |
| | `Back` | Exit photo viewer |

---

## Privacy & Permissions

Zencast runs **100% locally on your home Wi-Fi**. It never shows ads, never asks for an account, and never sends usage data anywhere. It requests only three permissions required by Samsung TV to work:

| Permission | Why It Is Needed |
| :--- | :--- |
| Local & Internet Network (`privilege/internet`) | Let your phone discover the TV and fetch the videos/photos you cast. |
| Network Info (`privilege/network.get`) | Read your TV's Wi-Fi IP address so your phone can connect to it. |
| Keep Screen Awake (`privilege/display`) | Prevent the TV screen saver from interrupting a movie or photo. |

---

## For Developers

<details>
<summary><b>Architecture, Manual <code>sdb</code> Install, Local Host Testing & Project Docs</b></summary>

### Architecture

```mermaid
flowchart LR
    Phone["Phone / DLNA App"] <-->|"SSDP UDP 1900"| SSDP["SsdpServer"]
    Phone -->|"UPnP XML & SOAP"| HTTP["DlnaHttpServer (:8088)"]
    Phone -.->|"QR / Browser"| WebUI["/cast & /logs"]
    HTTP -->|"Video / Image URI"| Backend["TizenPlayerBackend"]
    Backend -->|"Stream / Probe"| Proxy["MediaProxyHandler (/proxy)"]
    Proxy -->|"Headers + 302 + M3U8/Gzip"| Upstream["Upstream CDN"]
    Backend -->|"Hardware Decode"| Video["Tizen.Multimedia.Player"]
    Backend -->|"EXIF + Downsample"| Photo["PhotoOverlayView"]
```

- **Zero-dependency core (`Zencast.Core`)**: Targets `netstandard2.0` + `net8.0`, implementing SSDP (`SO_REUSEADDR` + `SO_REUSEPORT`), lenient SOAP/DIDL-Lite parsing, `MediaProxyHandler` (per-CDN `Referer`/`UA` injection, cross-host `302` header preservation, `gzip`/`deflate` `.m3u8` decompression & rewriting, byte `Range` forwarding), JPEG/PNG/GIF/BMP/WebP inspection with EXIF orientation parsing, and bilingual UI strings.
- **Universal Tizen Package (`Zencast.TizenApp`)**: Built with `Tizen.NET.Sdk/1.2.1` targeting `tizen50` (API 5), forward-compatible across Samsung Tizen 5.0–9.0+ TVs.

### Manual `sdb` CLI Installation

1. Enable **Developer Mode** on your TV and connect via `sdb connect <TV_IP>`.
2. Re-sign `org.zencast.tv-*.tpk` with your Samsung distributor certificate (bound to the TV's DUID).
3. Run `sdb install org.zencast.tv-*.tpk`.

### Run Locally on Mac / Windows / Linux (`DesktopHost`)

Test DLNA discovery, proxy rules, and `/cast` & `/logs` without a TV or Tizen emulator (requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)):

```bash
dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv --lang en
dotnet test Zencast.sln -c Release
```

Flags: `--name`, `--port`, `--ip`, `--lang <auto|en|zh-CN>`, `--player <none|mpv|vlc|iina>`.

### Further Reading
- [Architecture Design](docs/architecture.md)
- [Tizen 5.0–9.0 & Ecosystem Research](docs/research.md)
- [Product Roadmap](docs/roadmap.md)

</details>

---

<div align="center">
Made for a cleaner living room · Released under the <a href="LICENSE">MIT License</a>.
</div>
