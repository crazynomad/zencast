# Zencast

**English** | [简体中文](README.zh-CN.md)

An open-source, ad-free **DLNA / UPnP MediaRenderer** for **Samsung Tizen OS Smart TVs** (Tizen 5.0+ / 2019–2026+ models), built with a zero-dependency .NET core and a built-in local HTTP proxy so mobile casting apps work smoothly on Samsung TVs without pre-roll ads or hotlink 403 errors.

---

## Key Features (v0.3.0)

- **Standard UPnP / DLNA MediaRenderer (`AVTransport` + `RenderingControl` + `ConnectionManager`)**
  - SSDP multicast discovery on UDP `239.255.255.250:1900` (`SO_REUSEADDR` + `SO_REUSEPORT` fallback for coexistence with Samsung system services).
  - Works with BubbleUPnP, VLC, Web Video Caster, Bilibili, iQIYI, Tencent Video, Youku, Migu Video, Quark, and other standard DLNA senders.
  - Supports `SetNextAVTransportURI` for seamless multi-episode auto-advance.
- **Standard DLNA Photo Casting & Living-Room Photo Frame**
  - Advertises `image/jpeg`, `image/png`, `image/webp`, `image/gif`, and `image/bmp` in `ConnectionManager` for direct photo casting from mobile gallery/DLNA apps.
  - Automatic JPEG EXIF orientation correction, downsampled decoding (OOM protection up to 25 MB), rapid-swipe cancellation, and TV remote `◀ / ▶` 90° rotation + `OK / ▲▼` info bar toggle.
- **Built-in Local Anti-Hotlink & HLS Proxy (`/proxy`)**
  - Automatically injects per-CDN `Referer` and `User-Agent` headers, preserves headers across `301/302/307/308` cross-host redirects, forwards `Range` requests for seeking, decompresses gzip/deflate `.m3u8` responses, and rewrites `.m3u8` segment/key URIs on the fly with streaming zero-buffer forwarding.
- **Universal Compatibility Across Samsung TVs (Tizen 5.0 / API 5+)**
  - `Zencast.Core` targets `netstandard2.0` + `net8.0`; `Zencast.TizenApp` compiles to a universal `tizen50` (API 5) `.tpk` compatible with 2019+ Samsung Tizen 5.0–9.0+ TVs.
- **Bilingual UI (English & Simplified Chinese)**
  - Automatically detects the TV's system language (`SystemSettings.LocaleLanguage`) on Tizen and `Accept-Language` in the web console, with manual override (`Auto / English / 简体中文`) persisted across restarts.
- **10-Foot Living-Room UI & Remote Control**
  - **Minimalist Standby Screen + Secondary Settings & Debug Overlay**: Clean hero screen displaying only the TV device name, ready badge, and cast prompt; press `OK / ▲ / Menu` on the remote to open the overlay with remote-controllable device name (room presets via `◀ / ▶` or native TV keyboard via `OK`), real-time speed badge, buffering copy style, UI language, plus the `/cast` QR code and LAN/SSDP diagnostics.
  - **Playback OSD & Screen Wake Lock**: Auto-switches to hardware-accelerated full-screen video (`Tizen.Multimedia.Player`) and supports TV remote `OK` (Play/Pause), `◀ / ▶` (Seek ±10s with debounce preview), `▲ / ▼` (OSD bar), `Info / 0` (toggle real-time speed badge), and `Back` (stop to standby, press again to exit).
  - **Living-Room Buffering Prompts & Speed Badge**: Shows source platform badges, playful or minimal loading prompts, mid-playback rebuffering progress, and an optional top-right live download speed badge.
- **Zero-Setup Web Console & Live Diagnostics**
  - `http://<TV_IP>:8088/cast`: Phone/browser remote control, display & language settings, device renaming, and manual URL casting.
  - `http://<TV_IP>:8088/logs`: Dark-themed auto-refreshing live diagnostic logs without needing `sdb dlog`.

---

## Installation on Samsung TV

### Option 1: Apps2Samsung (Recommended, Desktop or Mobile)

1. Download the latest `org.zencast.tv-*.tpk` from [**GitHub Releases**](https://github.com/crazynomad/zencast/releases) (or install directly once listed in the Apps2Samsung community catalog).
2. On your Samsung TV, open **Apps**, press **`1` `2` `3` `4` `5`** on the remote, turn **Developer Mode** **On**, enter your computer/phone's local IP, and reboot the TV.
3. Open **Apps2Samsung** (Windows / macOS / Linux / Android / iOS), select the `.tpk` file, and install — Apps2Samsung automatically handles DUID certificate signing and `sdb` deployment.
4. Launch **Zencast** on your TV and scan the QR code or cast directly from your phone.

### Option 2: Tizen Studio / `sdb` CLI (Advanced)

1. Enable **Developer Mode** on your TV as above and connect via `sdb connect <TV_IP>`.
2. Re-sign the `.tpk` with your Samsung distributor certificate (bound to your TV's DUID) using Tizen Studio Certificate Manager or `tizen package`.
3. Install with `sdb install org.zencast.tv-*.tpk`.

---

## Tizen Privileges & Privacy

Zencast is 100% open source (MIT), ad-free, and makes no telemetry or analytics connections. It requests only the minimum privileges required in [`tizen-manifest.xml`](src/Zencast.TizenApp/tizen-manifest.xml):

| Privilege | Purpose |
| :--- | :--- |
| `http://tizen.org/privilege/internet` | Run the local DLNA HTTP/SOAP server, SSDP UDP discovery, and local stream proxy. |
| `http://tizen.org/privilege/network.get` | Resolve the TV's LAN IPv4 address for SSDP announcements and QR console URLs. |
| `http://tizen.org/privilege/display` | Keep the TV screen awake (`PowerLock.DisplayNormal`) during active video playback. |

---

## Project Structure

```text
zencast/
├── src/
│   ├── Zencast.Core/          # Zero-dependency core library (netstandard2.0 + net8.0)
│   ├── Zencast.DesktopHost/   # Mac/Win/Linux local testing host (none/mpv/vlc/iina)
│   └── Zencast.TizenApp/      # Samsung Tizen .NET NUI frontend + hardware player
├── tests/
│   └── Zencast.Core.Tests/    # xUnit unit & HTTP/SOAP integration tests
├── docs/
│   ├── architecture.md        # Architecture & anti-hotlink proxy notes
│   └── research.md            # Ecosystem research & Tizen 5.0–9.0 compatibility matrix
└── .github/workflows/build.yml
```

---

## Developer Quick Start (Mac / PC Host)

Test protocol handling, proxy rules, and the `/cast` & `/logs` web pages locally without a Tizen TV or emulator:

1. Install [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Run `DesktopHost`:

```bash
dotnet run --project src/Zencast.DesktopHost -- --name "Zencast Mac" --port 8088 --player mpv --lang en
```

Options:
- `--name <name>`: Device name advertised via SSDP (default: `Zencast Mac`)
- `--port <port>`: HTTP/SOAP/proxy port (default: `8088`)
- `--ip <ipv4>`: Override advertised LAN IPv4 address
- `--lang <auto|en|zh-CN>`: Override host console/default language (default: `auto`)
- `--player <none|mpv|vlc|iina>`: Local player backend (`none` logs playback only)

3. Run unit & integration tests:

```bash
dotnet test Zencast.sln -c Release
```

---

## License

[MIT](LICENSE)
