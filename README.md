<div align="center">

<img src="docs/assets/zencast-icon.svg" alt="Zencast Logo" width="104" height="104" />

# Zencast

**An open-source, ad-free DLNA MediaRenderer & Photo Frame for Samsung Tizen Smart TVs**

Built with a zero-dependency .NET core and an in-app anti-hotlink proxy — cast videos and photos smoothly without pre-roll ads, 403 hotlink errors, or broken HLS streams.

<p>
  <a href="https://github.com/crazynomad/zencast/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/crazynomad/zencast/build.yml?style=for-the-badge&label=CI%20Build" alt="CI Build" /></a>
  <a href="https://github.com/crazynomad/zencast/releases"><img src="https://img.shields.io/github/v/release/crazynomad/zencast?style=for-the-badge&include_prereleases&label=Release&color=0ea5e9" alt="Release" /></a>
  <img src="https://img.shields.io/badge/Tizen-5.0%20--%209.0%2B-1428a0?style=for-the-badge&logo=samsung&logoColor=white" alt="Tizen 5.0 - 9.0+" />
  <img src="https://img.shields.io/badge/.NET-Zero%20Deps-512bd4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET Zero Dependencies" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-10b981?style=for-the-badge" alt="MIT License" /></a>
</p>

**English** · [简体中文](README.zh-CN.md)

[Why Zencast](#why-zencast) · [Features](#features) · [Installation](#installation) · [Remote Control](#remote-control) · [Architecture](#architecture) · [Permissions & Privacy](#permissions--privacy) · [Developer Guide](#developer-quick-start)

</div>

---

## Why Zencast

Samsung Tizen TVs deliver great picture quality, yet built-in DLNA struggles with modern streaming CDNs and commercial casting apps clutter the living room with ads and subscriptions.

| Capability | Built-in Samsung DLNA | Commercial Cast Apps | **Zencast** |
| :--- | :---: | :---: | :---: |
| **Ad-free & 100% Open Source (MIT)** | ✅ | ❌ | ✅ |
| **Anti-hotlink `Referer` / `UA` Proxy & Redirects** | ❌ | ⚠️ Partial | ✅ |
| **On-the-fly `.m3u8` Rewrite + Gzip Decompression** | ❌ | ⚠️ Partial | ✅ |
| **Standard DLNA Photo Casting + EXIF Auto-Rotate** | ⚠️ Basic | ⚠️ Ads / Paywall | ✅ |
| **Minimalist Living-Room UI & Live Speed Badge** | ❌ | ❌ | ✅ |
| **Zero-install QR Web Remote & Live Logs (`/cast`, `/logs`)** | ❌ | ❌ | ✅ |
| **Universal `.tpk` Across Tizen 5.0–9.0+ (2019–2026+)** | Native | ❌ Often Blocked | ✅ |

---

## Features

### 1. Standard UPnP / DLNA MediaRenderer (Video, Audio & Photos)
- **Universal Discovery**: SSDP multicast on UDP `239.255.255.250:1900` (`SO_REUSEADDR` + `SO_REUSEPORT` fallback to coexist cleanly with Samsung SmartThings services).
- **Broad Sender Compatibility**: Works with BubbleUPnP, VLC, Web Video Caster, Bilibili, iQIYI, Tencent Video, Youku, Migu Video, Quark, and Android gallery DLNA apps.
- **Seamless Auto-Advance**: Supports `SetNextAVTransportURI` for continuous multi-episode playback.
- **Living-Room Photo Frame**: Advertises `image/jpeg`, `image/png`, `image/webp`, `image/gif`, and `image/bmp` in `ConnectionManager`; features zero-dependency JPEG EXIF orientation correction, TV-resolution downsampled decoding (OOM protection up to 25 MB), and rapid-swipe cancellation.

### 2. Built-in Local Anti-Hotlink & HLS Proxy (`/proxy`)
- **Per-CDN Header Injection**: Automatically supplies required `Referer` and `User-Agent` headers while keeping unrelated international streams (e.g. generic `akamaized.net` CDNs) untouched.
- **Redirect & Range Integrity**: Preserves headers across `301/302/307/308` cross-host redirects and forwards byte `Range` requests for instant seeking.
- **Smart HLS Handling**: Decompresses `gzip` / `deflate` `.m3u8` playlists and rewrites relative segment, init map, and key URIs on the fly with streaming zero-buffer forwarding.

### 3. Designed for the Living Room (10-Foot UI & Bilingual)
- **Minimalist Standby Screen**: Shows only your TV device name, ready status pill, and a single clear cast prompt — keeping technical clutter out of sight for family and guests.
- **Secondary Settings & Debug Overlay**: Press `OK / ▲ / Menu` on your TV remote to adjust **Device Name** (quick room presets via `◀ / ▶` or native TV keyboard via `OK`), **Real-Time Speed Badge**, **Playful / Minimal Buffering Prompts**, and **Interface Language**, alongside the `/cast` QR code and LAN/SSDP diagnostics.
- **Bilingual Auto-Adaptation**: Automatically follows `SystemSettings.LocaleLanguage` on TV and `Accept-Language` in the browser (`Auto / English / 简体中文`).
- **Built-in Web Console & Diagnostics**: Visit `http://<TV_IP>:8088/cast` to control playback, push stream URLs, or rename your TV from any phone; visit `/logs` for live dark-themed diagnostics without `sdb dlog`.

---

## Installation

> [!TIP]
> **No Tizen Studio required.** Use **Apps2Samsung** on Windows, macOS, Linux, Android, or iOS — it automatically handles Samsung DUID developer certificates and `sdb` deployment.

### Option 1: Apps2Samsung (Recommended)

1. Download the latest `org.zencast.tv-*.tpk` from [**GitHub Releases**](https://github.com/crazynomad/zencast/releases).
2. On your Samsung TV, open **Apps**, press **`1` `2` `3` `4` `5`** on the remote, turn **Developer Mode** **On**, enter your computer or phone's local IP address, and **reboot the TV**.
3. Open **Apps2Samsung**, select your TV and the downloaded `.tpk` file, and click **Install**.
4. Launch **Zencast** from your TV's Apps row and cast from any DLNA app on the same Wi-Fi.

<details>
<summary><b>Option 2: Tizen Studio / <code>sdb</code> CLI (Advanced)</b></summary>

1. Enable **Developer Mode** on your Samsung TV as shown above and connect via:
   ```bash
   sdb connect <TV_IP>
   ```
2. Re-sign `org.zencast.tv-*.tpk` with your Samsung distributor certificate (bound to your TV's DUID) using Tizen Studio Certificate Manager or `tizen package`.
3. Install onto the TV:
   ```bash
   sdb install org.zencast.tv-*.tpk
   ```

</details>

---

## Remote Control

| Screen / Mode | Keys | Action |
| :--- | :--- | :--- |
| **Standby** | `OK` / `▲` / `Menu` | Open Settings & Debug Overlay |
| | `Back` | Exit Zencast |
| **Settings & Debug** | `▲` / `▼` | Navigate setting rows |
| | `◀` / `▶` | Cycle room presets, toggle switches, or switch language |
| | `OK` | Open native TV keyboard (on Device Name) or toggle item |
| | `Back` / `Menu` | Close overlay (or cancel text editing) |
| **Video Playback** | `OK` / `Play-Pause` | Play / Pause |
| | `◀` / `▶` | Seek ±10 seconds with debounced preview |
| | `▲` / `▼` | Show OSD progress bar |
| | `Info` / `0` | Toggle top-right live download speed badge |
| | `Back` | Stop playback and return to standby |
| **Photo Frame** | `◀` / `▶` | Rotate photo ±90° |
| | `OK` / `▲` / `▼` | Toggle bottom photo info bar |
| | `Back` | Exit photo frame and return to standby |

---

## Architecture

```mermaid
flowchart LR
    Phone["Phone / DLNA App"] <-->|"SSDP UDP 1900"| SSDP["SsdpServer"]
    Phone -->|"UPnP XML & SOAP"| HTTP["DlnaHttpServer (:8088)"]
    Phone -.->|"Scan QR / Browser"| WebUI["/cast & /logs"]
    HTTP -->|"Video / Image URL"| Backend["TizenPlayerBackend"]
    Backend -->|"Stream / Probe"| Proxy["MediaProxyHandler (/proxy)"]
    Proxy -->|"Headers + 302 + M3U8"| Upstream["Upstream CDN / Media"]
    Backend -->|"Video"| Video["Tizen.Multimedia.Player"]
    Backend -->|"EXIF + Downsample"| Photo["PhotoOverlayView"]
```

<details>
<summary><b>Project Structure</b></summary>

```text
zencast/
├── src/
│   ├── Zencast.Core/          # Zero-dependency core (netstandard2.0 + net8.0)
│   ├── Zencast.DesktopHost/   # Cross-platform host for local testing (none/mpv/vlc/iina)
│   └── Zencast.TizenApp/      # Samsung Tizen .NET NUI frontend + hardware player
├── tests/
│   └── Zencast.Core.Tests/    # xUnit unit & HTTP/SOAP integration tests
├── docs/
│   ├── architecture.md        # Architecture & anti-hotlink proxy notes
│   ├── research.md            # Ecosystem research & Tizen 5.0–9.0 compatibility matrix
│   └── roadmap.md             # Product roadmap & upcoming milestones
└── .github/workflows/build.yml
```

</details>

---

## Permissions & Privacy

Zencast makes **zero analytics or external telemetry connections** and declares only the three minimum privileges required in [`tizen-manifest.xml`](src/Zencast.TizenApp/tizen-manifest.xml):

| Privilege | Purpose |
| :--- | :--- |
| `http://tizen.org/privilege/internet` | Run the local DLNA HTTP/SOAP server, SSDP UDP discovery, and local stream proxy. |
| `http://tizen.org/privilege/network.get` | Resolve the TV's LAN IPv4 address for SSDP announcements and QR console URLs. |
| `http://tizen.org/privilege/display` | Keep the TV screen awake (`PowerLock.DisplayNormal`) during active video or photo casting. |

---

## Developer Quick Start

Debug DLNA protocols, proxy rules, and the `/cast` & `/logs` web pages directly on macOS, Windows, or Linux without needing a Samsung TV or emulator:

1. Install [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Start `DesktopHost`:
   ```bash
   dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv --lang en
   ```
   - `--name <name>`: Advertised DLNA device name (default `Zencast Mac`)
   - `--port <port>`: HTTP/SOAP/proxy port (default `8088`)
   - `--ip <ipv4>`: Override advertised LAN IPv4 address
   - `--lang <auto|en|zh-CN>`: Override host console/default language (default `auto`)
   - `--player <none|mpv|vlc|iina>`: Local media player backend (`none` logs playback only)
3. Run the test suite:
   ```bash
   dotnet test Zencast.sln -c Release
   ```

**Further Reading**: [Architecture Design](docs/architecture.md) · [Tizen & Ecosystem Research](docs/research.md) · [Roadmap](docs/roadmap.md)

---

<div align="center">
Released under the <a href="LICENSE">MIT License</a>.
</div>
