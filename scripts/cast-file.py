#!/usr/bin/env python3
"""Serve a local video file with HTTP Range + bitrate-aware read-ahead cache and cast to Zencast TV."""

from __future__ import annotations

import argparse
from collections import OrderedDict
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import math
import mimetypes
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import threading
import time
from typing import Optional, Tuple
from urllib.error import HTTPError, URLError
from urllib.parse import quote, unquote, urlparse
from urllib.request import ProxyHandler, Request, build_opener

CHUNK_SIZE = 256 * 1024
BLOCK_SIZE = 512 * 1024
DEFAULT_BUFFER_SECONDS = 30.0
MIN_AUTO_BUFFER_BYTES = 8 * 1024 * 1024
MAX_AUTO_BUFFER_BYTES = 256 * 1024 * 1024
VBR_HEADROOM = 1.25

SSDP_ADDR = "239.255.255.250"
SSDP_PORT = 1900

CONTENT_TYPE_MAP = {
    ".mp4": "video/mp4",
    ".m4v": "video/mp4",
    ".mkv": "video/x-matroska",
    ".mov": "video/quicktime",
    ".webm": "video/webm",
    ".ts": "video/mp2t",
    ".flv": "video/x-flv",
    ".avi": "video/x-msvideo",
}

RANGE_PATTERN = re.compile(r"^bytes=(\d*)-(\d*)$")

# Bypass http_proxy/https_proxy/all_proxy environment variables for LAN TV calls.
_NO_PROXY_OPENER = build_opener(ProxyHandler({}))


def guess_content_type(file_path: str) -> str:
    """Resolve the MIME type for common video files."""
    ext = os.path.splitext(file_path)[1].lower()
    if ext in CONTENT_TYPE_MAP:
        return CONTENT_TYPE_MAP[ext]
    guessed, _ = mimetypes.guess_type(file_path)
    return guessed or "application/octet-stream"


def probe_media_bitrate(
    file_path: str, file_size: int
) -> Tuple[int, Optional[float], str]:
    """
    Detect total bitrate (bps) and duration (seconds) via ffprobe,
    falling back to a conservative file-size heuristic if unavailable.
    """
    ffprobe_bin = shutil.which("ffprobe")
    if ffprobe_bin:
        try:
            proc = subprocess.run(
                [
                    ffprobe_bin,
                    "-v",
                    "error",
                    "-show_entries",
                    "format=bit_rate,duration",
                    "-of",
                    "json",
                    file_path,
                ],
                capture_output=True,
                text=True,
                timeout=5.0,
                check=False,
            )
            if proc.returncode == 0 and proc.stdout.strip():
                fmt = json.loads(proc.stdout).get("format") or {}
                duration: Optional[float] = None
                raw_dur = fmt.get("duration")
                if raw_dur is not None:
                    try:
                        parsed_dur = float(raw_dur)
                        if math.isfinite(parsed_dur) and parsed_dur > 0:
                            duration = parsed_dur
                    except (TypeError, ValueError):
                        pass

                raw_br = fmt.get("bit_rate")
                if raw_br is not None:
                    try:
                        parsed_br = int(float(raw_br))
                        if parsed_br > 0:
                            return (parsed_br, duration, "ffprobe 实测")
                    except (TypeError, ValueError):
                        pass

                if duration is not None and file_size > 0:
                    derived_br = max(1, int((file_size * 8.0) / duration))
                    return (derived_br, duration, "ffprobe 实测")
        except (OSError, subprocess.SubprocessError, json.JSONDecodeError):
            pass

    mb = file_size / (1024 * 1024)
    if mb < 500:
        estimated = 8_000_000
    elif mb < 4096:
        estimated = 16_000_000
    elif mb < 15360:
        estimated = 32_000_000
    else:
        estimated = 60_000_000
    return (estimated, None, "按体积估算")


def compute_buffer_bytes(
    bitrate_bps: int,
    file_size: int,
    buffer_seconds: float,
    buffer_mb_override: Optional[float],
) -> int:
    """Compute bounded read-ahead cache size in bytes based on bitrate or explicit override."""
    if file_size <= 0:
        return 0

    if buffer_mb_override is not None:
        if buffer_mb_override <= 0:
            return 0
        manual_bytes = max(1, int(buffer_mb_override * 1024 * 1024))
        return min(file_size, manual_bytes)

    secs = max(1.0, buffer_seconds)
    desired = int((max(1, bitrate_bps) / 8.0) * secs * VBR_HEADROOM)
    clamped = max(MIN_AUTO_BUFFER_BYTES, min(MAX_AUTO_BUFFER_BYTES, desired))
    target = min(file_size, clamped)
    if target < file_size:
        aligned = ((target + BLOCK_SIZE - 1) // BLOCK_SIZE) * BLOCK_SIZE
        return min(file_size, aligned)
    return target


class ReadAheadFileCache:
    """Thread-safe bounded LRU memory cache with a background sequential prefetcher."""

    def __init__(
        self,
        file_path: str,
        file_size: int,
        buffer_bytes: int,
        block_size: int = BLOCK_SIZE,
    ) -> None:
        if file_size <= 0 or buffer_bytes <= 0 or block_size <= 0:
            raise ValueError("file_size, buffer_bytes, and block_size must be positive")

        self._file_path = file_path
        self._file_size = file_size
        self._block_size = block_size
        self._total_blocks = max(1, math.ceil(file_size / block_size))
        self._max_blocks = max(2, math.ceil(buffer_bytes / block_size))
        self._ahead_blocks = max(1, self._max_blocks - 2)

        self._fd = os.open(file_path, os.O_RDONLY)
        self._io_lock = threading.Lock()
        self._cond = threading.Condition()
        self._cache: OrderedDict[int, bytes] = OrderedDict()
        self._in_flight: set[int] = set()
        self._cursor_block = -1
        self._closed = False

        self._thread = threading.Thread(
            target=self._prefetch_loop, name="zencast-readahead", daemon=True
        )
        self._thread.start()

    @property
    def max_blocks(self) -> int:
        return self._max_blocks

    @property
    def cached_blocks(self) -> int:
        with self._cond:
            return len(self._cache)

    def has_block_cached(self, block_idx: int) -> bool:
        with self._cond:
            return block_idx in self._cache

    def _read_block_from_disk(self, block_idx: int) -> bytes:
        offset = block_idx * self._block_size
        expected = min(self._block_size, self._file_size - offset)
        if expected <= 0:
            return b""

        if hasattr(os, "pread"):
            chunks = []
            remaining = expected
            pos = offset
            while remaining > 0:
                part = os.pread(self._fd, remaining, pos)
                if not part:
                    break
                chunks.append(part)
                read_len = len(part)
                pos += read_len
                remaining -= read_len
            return b"".join(chunks)

        with self._io_lock:
            os.lseek(self._fd, offset, os.SEEK_SET)
            chunks = []
            remaining = expected
            while remaining > 0:
                part = os.read(self._fd, remaining)
                if not part:
                    break
                chunks.append(part)
                remaining -= len(part)
            return b"".join(chunks)

    def _evict_if_needed_locked(self) -> None:
        if len(self._cache) <= self._max_blocks:
            return

        prot_start = max(0, self._cursor_block)
        prot_end = min(self._total_blocks, prot_start + self._ahead_blocks + 1)

        while len(self._cache) > self._max_blocks:
            victim: Optional[int] = None
            for key in self._cache:
                if not (prot_start <= key < prot_end):
                    victim = key
                    break
            if victim is not None:
                self._cache.pop(victim)
            else:
                self._cache.popitem(last=False)

    def read_chunk(self, offset: int, max_len: int) -> bytes:
        """Read up to max_len bytes starting at offset, updating prefetch cursor."""
        if offset < 0 or offset >= self._file_size or max_len <= 0:
            return b""

        block_idx = offset // self._block_size
        inner = offset % self._block_size

        with self._cond:
            if self._closed:
                return b""

            if self._cursor_block != block_idx:
                self._cursor_block = block_idx
                self._cond.notify_all()

            while True:
                if self._closed:
                    return b""

                cached = self._cache.get(block_idx)
                if cached is not None:
                    self._cache.move_to_end(block_idx)
                    return cached[inner : inner + max_len]

                if block_idx in self._in_flight:
                    self._cond.wait(timeout=0.5)
                    continue

                self._in_flight.add(block_idx)
                break

        data: Optional[bytes] = None
        try:
            data = self._read_block_from_disk(block_idx)
        finally:
            with self._cond:
                self._in_flight.discard(block_idx)
                if data is not None and not self._closed:
                    self._cache[block_idx] = data
                    self._cache.move_to_end(block_idx)
                    self._evict_if_needed_locked()
                self._cond.notify_all()

        return data[inner : inner + max_len]

    def _prefetch_loop(self) -> None:
        while True:
            target_block: Optional[int] = None
            with self._cond:
                if self._closed:
                    return

                start_b = max(0, self._cursor_block + 1)
                end_b = min(self._total_blocks, start_b + self._ahead_blocks)
                for b in range(start_b, end_b):
                    if b not in self._cache and b not in self._in_flight:
                        target_block = b
                        self._in_flight.add(b)
                        break

                if target_block is None:
                    self._cond.wait(timeout=0.5)
                    continue

            data: Optional[bytes] = None
            failed = False
            try:
                data = self._read_block_from_disk(target_block)
            except OSError:
                failed = True
            finally:
                with self._cond:
                    self._in_flight.discard(target_block)
                    if data is not None and not self._closed:
                        self._cache[target_block] = data
                        self._evict_if_needed_locked()
                    self._cond.notify_all()

            if failed:
                time.sleep(0.5)

    def close(self) -> None:
        """Stop the background prefetcher and release cached memory and file descriptor."""
        with self._cond:
            if self._closed:
                return
            self._closed = True
            self._cond.notify_all()

        self._thread.join(timeout=2.0)

        with self._cond:
            self._cache.clear()
            if self._fd >= 0:
                try:
                    os.close(self._fd)
                except OSError:
                    pass
                self._fd = -1


def parse_byte_range(
    range_header: str, file_size: int
) -> Tuple[str, Optional[Tuple[int, int]]]:
    """
    Parse an HTTP Range header against file_size.

    Returns ("none", None) when unsupported/multi-range (caller serves 200),
    ("ok", (start, end)) when valid, or ("invalid", None) for 416.
    """
    value = range_header.strip()
    if "," in value:
        return ("none", None)

    match = RANGE_PATTERN.match(value)
    if not match:
        return ("invalid", None)

    raw_start, raw_end = match.groups()
    if not raw_start and not raw_end:
        return ("invalid", None)

    if file_size <= 0:
        return ("invalid", None)

    if not raw_start:
        suffix_len = int(raw_end)
        if suffix_len <= 0:
            return ("invalid", None)
        start = max(0, file_size - suffix_len)
        end = file_size - 1
        return ("ok", (start, end))

    start = int(raw_start)
    if start >= file_size:
        return ("invalid", None)

    if not raw_end:
        return ("ok", (start, file_size - 1))

    end = int(raw_end)
    if end < start:
        return ("invalid", None)

    return ("ok", (start, min(end, file_size - 1)))


def make_file_handler(
    file_path: str,
    expected_url_path: str,
    content_type: str,
    file_size: int,
    cache: Optional[ReadAheadFileCache] = None,
) -> type[BaseHTTPRequestHandler]:
    """Create a thread-safe single-file HTTP handler supporting HTTP Range."""

    class SingleFileRangeHandler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def setup(self) -> None:
            super().setup()
            try:
                self.connection.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                self.connection.setsockopt(
                    socket.SOL_SOCKET, socket.SO_SNDBUF, 1024 * 1024
                )
            except OSError:
                pass

        def do_HEAD(self) -> None:
            self._serve(send_body=False)

        def do_GET(self) -> None:
            self._serve(send_body=True)

        def log_message(self, format: str, *args: object) -> None:  # noqa: A002
            # Keep terminal output clean during playback/seeking.
            return

        def _serve(self, send_body: bool) -> None:
            req_path = unquote(urlparse(self.path).path)
            if req_path != expected_url_path:
                body = b"Not Found"
                self.send_response(404)
                self.send_header("Content-Type", "text/plain; charset=utf-8")
                self.send_header("Content-Length", str(len(body)))
                self.send_header("Connection", "close")
                self.end_headers()
                if send_body:
                    self._safe_write(body)
                return

            range_header = self.headers.get("Range")
            status = 200
            start = 0
            end = max(0, file_size - 1)

            if range_header:
                kind, bounds = parse_byte_range(range_header, file_size)
                if kind == "invalid":
                    self.send_response(416)
                    self.send_header("Content-Range", f"bytes */{file_size}")
                    self.send_header("Accept-Ranges", "bytes")
                    self.send_header("Content-Length", "0")
                    self.send_header("Connection", "close")
                    self.end_headers()
                    return
                if kind == "ok" and bounds is not None:
                    status = 206
                    start, end = bounds

            length = (end - start + 1) if file_size > 0 else 0

            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Accept-Ranges", "bytes")
            self.send_header("Content-Length", str(length))
            self.send_header("Cache-Control", "no-store")
            self.send_header("Connection", "close")
            if status == 206:
                self.send_header("Content-Range", f"bytes {start}-{end}/{file_size}")
            self.end_headers()

            if not send_body or length == 0:
                return

            try:
                if cache is not None:
                    pos = start
                    remaining = length
                    while remaining > 0:
                        chunk = cache.read_chunk(pos, min(CHUNK_SIZE, remaining))
                        if not chunk:
                            break
                        self.wfile.write(chunk)
                        read_len = len(chunk)
                        pos += read_len
                        remaining -= read_len
                    self.wfile.flush()
                else:
                    with open(file_path, "rb") as fp:
                        fp.seek(start)
                        remaining = length
                        while remaining > 0:
                            chunk = fp.read(min(CHUNK_SIZE, remaining))
                            if not chunk:
                                break
                            self.wfile.write(chunk)
                            remaining -= len(chunk)
                        self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                # Normal when player closes connection on seek or stop.
                return

        def _safe_write(self, data: bytes) -> None:
            try:
                self.wfile.write(data)
                self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                return

    return SingleFileRangeHandler


def discover_zencast_tv(timeout_sec: float = 2.0) -> Optional[Tuple[str, int]]:
    """Discover a Zencast MediaRenderer on the LAN via SSDP M-SEARCH."""
    query = (
        "M-SEARCH * HTTP/1.1\r\n"
        f"HOST: {SSDP_ADDR}:{SSDP_PORT}\r\n"
        'MAN: "ssdp:discover"\r\n'
        "MX: 1\r\n"
        "ST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n"
        "\r\n"
    ).encode("ascii")

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM, socket.IPPROTO_UDP)
    sock.settimeout(0.4)
    try:
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 2)
        sock.sendto(query, (SSDP_ADDR, SSDP_PORT))
        deadline = time.monotonic() + timeout_sec
        while time.monotonic() < deadline:
            try:
                data, _ = sock.recvfrom(4096)
            except socket.timeout:
                continue
            text = data.decode("utf-8", errors="ignore")
            if "zencast" not in text.lower():
                continue
            for line in text.splitlines():
                if line.lower().startswith("location:"):
                    loc = line.split(":", 1)[1].strip()
                    parsed = urlparse(loc)
                    if parsed.hostname:
                        return (parsed.hostname, parsed.port or 8088)
    except OSError:
        return None
    finally:
        sock.close()
    return None


def detect_outbound_ip(target_ip: str, target_port: int) -> str:
    """Detect the local LAN IP routed toward the TV without sending packets."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        sock.connect((target_ip, target_port))
        return sock.getsockname()[0]
    finally:
        sock.close()


def http_json(
    url: str,
    method: str = "GET",
    payload: Optional[dict] = None,
    timeout: float = 3.0,
) -> dict:
    """Send an HTTP JSON request directly (bypassing proxy env vars)."""
    headers = {"Accept": "application/json"}
    data = None
    if payload is not None:
        data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        headers["Content-Type"] = "application/json; charset=utf-8"

    req = Request(url, data=data, headers=headers, method=method)
    with _NO_PROXY_OPENER.open(req, timeout=timeout) as resp:
        raw = resp.read().decode("utf-8", errors="replace")
        return json.loads(raw) if raw.strip() else {}


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="将本机视频文件通过 HTTP Range 服务直接投放到电视 Zencast。"
    )
    parser.add_argument("file", help="要投放的本地视频文件路径（如 ~/Movies/demo.mp4）")
    parser.add_argument(
        "--tv",
        default=os.environ.get("ZENCAST_TV", "").strip(),
        help="电视 IP（也可设置环境变量 ZENCAST_TV；省略时尝试局域网 SSDP 自动发现）",
    )
    parser.add_argument(
        "--tv-port",
        type=int,
        default=int(os.environ.get("ZENCAST_TV_PORT", "8088")),
        help="电视端 Zencast HTTP 端口（默认 8088）",
    )
    parser.add_argument(
        "--port",
        type=int,
        default=0,
        help="本机临时文件服务监听端口（默认 0 自动分配空闲端口）",
    )
    parser.add_argument(
        "--host",
        default="",
        help="本机对外广播局域网 IP（默认自动识别与电视同网段的出口 IP）",
    )
    parser.add_argument(
        "--buffer-seconds",
        type=float,
        default=DEFAULT_BUFFER_SECONDS,
        help=f"按码率自动预读的目标缓冲秒数（默认 {DEFAULT_BUFFER_SECONDS:.0f} 秒）",
    )
    parser.add_argument(
        "--buffer-mb",
        type=float,
        default=None,
        help="手动指定内存预读缓冲上限（MB）；设为 0 可关闭预读缓冲",
    )
    parser.add_argument(
        "--no-stop",
        action="store_true",
        help="按 Ctrl+C 退出脚本时不通知电视停止播放",
    )
    return parser


def resolve_tv_target(tv_arg: str, tv_port: int) -> Tuple[str, int]:
    """Resolve TV host/port from CLI/env or SSDP auto-discovery."""
    if tv_arg:
        if ":" in tv_arg and not tv_arg.startswith("["):
            host, raw_port = tv_arg.rsplit(":", 1)
            if raw_port.isdigit():
                return (host, int(raw_port))
        return (tv_arg, tv_port)

    print("未指定 --tv，正在尝试局域网自动发现 Zencast 电视...", flush=True)
    discovered = discover_zencast_tv()
    if discovered:
        return discovered

    print(
        "未发现 Zencast 设备，请使用 --tv 指定电视 IP，例如：\n"
        "  python3 scripts/cast-file.py --tv 192.168.50.238 /path/to/video.mp4\n"
        "或设置环境变量：export ZENCAST_TV=192.168.50.238",
        file=sys.stderr,
    )
    raise SystemExit(2)


def main() -> int:
    args = build_arg_parser().parse_args()
    file_path = os.path.abspath(os.path.expanduser(args.file))
    if not os.path.isfile(file_path):
        print(f"错误：找不到文件：{file_path}", file=sys.stderr)
        return 1

    tv_ip, tv_port = resolve_tv_target(args.tv, args.tv_port)
    tv_base = f"http://{tv_ip}:{tv_port}"

    try:
        health = http_json(f"{tv_base}/health", method="GET", timeout=3.0)
    except (URLError, HTTPError, OSError, json.JSONDecodeError) as exc:
        print(
            f"无法连接电视 Zencast ({tv_base}/health)：{exc}\n"
            "请确认：\n"
            "  1. 电视已打开 Zencast 应用且屏幕显示已就绪\n"
            "  2. Mac 与电视连接在同一个局域网 / Wi-Fi\n"
            "  3. 电视 IP 与端口（默认 8088）填写正确",
            file=sys.stderr,
        )
        return 1

    device_name = health.get("device") or "Zencast TV"

    local_ip = args.host.strip() or detect_outbound_ip(tv_ip, tv_port)
    filename = os.path.basename(file_path)
    url_path = "/" + quote(filename)
    file_size = os.path.getsize(file_path)
    content_type = guess_content_type(file_path)

    bitrate_bps, _duration_sec, bitrate_source = probe_media_bitrate(file_path, file_size)
    buffer_bytes = compute_buffer_bytes(
        bitrate_bps, file_size, args.buffer_seconds, args.buffer_mb
    )
    cache: Optional[ReadAheadFileCache] = (
        ReadAheadFileCache(file_path, file_size, buffer_bytes)
        if buffer_bytes > 0
        else None
    )

    handler_cls = make_file_handler(
        file_path, "/" + filename, content_type, file_size, cache=cache
    )
    server = ThreadingHTTPServer(("0.0.0.0", args.port), handler_cls)
    server.daemon_threads = True
    bound_port = server.server_address[1]
    media_url = f"http://{local_ip}:{bound_port}{url_path}"

    server_thread = threading.Thread(target=server.serve_forever, daemon=True)
    server_thread.start()

    stop_event = threading.Event()

    def _on_signal(signum: int, _frame: object) -> None:
        stop_event.set()

    signal.signal(signal.SIGINT, _on_signal)
    signal.signal(signal.SIGTERM, _on_signal)

    try:
        print(f"目标电视：{device_name} ({tv_base})")
        print(f"媒体文件：{filename} ({file_size / (1024 * 1024):.1f} MB, {content_type})")
        print(f"视频码率：{bitrate_bps / 1_000_000:.1f} Mbps（{bitrate_source}）")
        if cache is not None:
            buf_mb = buffer_bytes / (1024 * 1024)
            if args.buffer_mb is not None:
                print(
                    f"内存预读：{buf_mb:.1f} MB（手动指定，{BLOCK_SIZE // 1024} KB/块）"
                )
            else:
                print(
                    f"内存预读：{buf_mb:.1f} MB（自动按 {max(1.0, args.buffer_seconds):.0f}s × {VBR_HEADROOM:g}x 峰值余量计算，{BLOCK_SIZE // 1024} KB/块）"
                )
        else:
            print("内存预读：已关闭")
        print(f"本机推流：{media_url}")
        print("正在推送播放...", flush=True)

        http_json(f"{tv_base}/cast", method="POST", payload={"url": media_url}, timeout=8.0)

        print("已开始投放！播放期间请保持本终端开启，按 Ctrl+C 停止并退出。")
        print(f"手机/浏览器遥控：{tv_base}/cast")
        while not stop_event.is_set():
            stop_event.wait(0.5)
    except (URLError, HTTPError, OSError, json.JSONDecodeError) as exc:
        print(f"推送失败：{exc}", file=sys.stderr)
        return 1
    finally:
        print("\n正在关闭本地推流服务...", flush=True)
        server.shutdown()
        server.server_close()
        if cache is not None:
            cache.close()
        if not args.no_stop:
            try:
                http_json(
                    f"{tv_base}/api/control",
                    method="POST",
                    payload={"action": "stop"},
                    timeout=1.5,
                )
            except Exception:
                pass

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
