using System.Net;
using System.Text.Json;
using Zencast.Core.Player;

namespace Zencast.Core.Logging;

public sealed record CastLogEntry(
    DateTimeOffset Timestamp,
    string Level,
    string Category,
    string Message);

/// <summary>
/// Thread-safe bounded ring buffer for live receiver logs and web diagnostics.
/// </summary>
public sealed class CastLogStore
{
    private readonly int _capacity;
    private readonly Queue<CastLogEntry> _entries;
    private readonly object _lock = new();

    public CastLogStore(int capacity = 500)
    {
        _capacity = Math.Max(10, capacity);
        _entries = new Queue<CastLogEntry>(_capacity);
    }

    public void Info(string category, string message) => Add("INFO", category, message);
    public void Warn(string category, string message) => Add("WARN", category, message);
    public void Error(string category, string message) => Add("ERROR", category, message);

    public void Add(string level, string category, string message)
    {
        var entry = new CastLogEntry(DateTimeOffset.Now, level, category, message);
        lock (_lock)
        {
            if (_entries.Count >= _capacity)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
        }
    }

    public IReadOnlyList<CastLogEntry> GetSnapshot()
    {
        lock (_lock)
        {
            return _entries.ToArray();
        }
    }

    public string RenderJson(PlaybackInfo? playback = null)
    {
        var payload = new
        {
            playback,
            logs = GetSnapshot()
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
    }

    public string RenderHtml(string deviceName, string baseUrl)
    {
        var safeName = WebUtility.HtmlEncode(deviceName);
        var safeUrl = WebUtility.HtmlEncode(baseUrl);

        return $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{safeName}} - 实时日志</title>
  <style>
    :root { color-scheme: dark; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; }
    body { margin: 0; background: #0f1117; color: #e6edf3; padding: 16px; }
    header { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; margin-bottom: 12px; }
    h1 { font-size: 18px; margin: 0; }
    .meta { font-size: 13px; color: #8b949e; }
    a { color: #58a6ff; text-decoration: none; }
    .status { background: #161b22; border: 1px solid #30363d; border-radius: 8px; padding: 10px 14px; margin-bottom: 12px; font-size: 13px; }
    .logs { background: #0d1117; border: 1px solid #30363d; border-radius: 8px; padding: 10px; font-family: ui-monospace, SFMono-Regular, Menlo, monospace; font-size: 12px; max-height: 75vh; overflow: auto; }
    .row { padding: 3px 0; border-bottom: 1px solid #161b22; white-space: pre-wrap; word-break: break-all; }
    .INFO { color: #8b949e; }
    .WARN { color: #d29922; }
    .ERROR { color: #f85149; }
    .cat { color: #79c0ff; }
  </style>
</head>
<body>
  <header>
    <div>
      <h1>{{safeName}} · 实时诊断日志</h1>
      <div class="meta">服务地址: {{safeUrl}} | <a href="/cast">手动推链测试页 (/cast)</a> | <a href="/description.xml">UPnP XML</a></div>
    </div>
    <div class="meta" id="refreshInfo">每 2 秒自动刷新</div>
  </header>
  <div class="status" id="playback">加载播放状态中...</div>
  <div class="logs" id="logList">加载日志中...</div>
  <script>
    function esc(s) {
      return String(s ?? '').replace(/[&<>"]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
    }
    async function poll() {
      try {
        const res = await fetch('/api/logs', { cache: 'no-store' });
        const data = await res.json();
        const pb = data.playback || {};
        document.getElementById('playback').innerHTML =
          `<b>状态:</b> ${esc(pb.state)} | <b>音量:</b> ${esc(pb.volume)} | <b>静音:</b> ${esc(pb.muted)} | <b>当前URL:</b> ${esc(pb.currentUri || '无')}` +
          (pb.lastError ? `<br/><span style="color:#f85149"><b>错误:</b> ${esc(pb.lastError)}</span>` : '');
        const list = document.getElementById('logList');
        const rows = (data.logs || []).slice().reverse().map(e => {
          const ts = new Date(e.timestamp).toLocaleTimeString();
          return `<div class="row"><span class="${esc(e.level)}">[${esc(ts)} ${esc(e.level)}]</span> <span class="cat">[${esc(e.category)}]</span> ${esc(e.message)}</div>`;
        });
        list.innerHTML = rows.join('') || '<div class="row">暂无日志</div>';
      } catch (err) {
        document.getElementById('refreshInfo').textContent = '刷新失败: ' + err;
      }
    }
    poll();
    setInterval(poll, 2000);
  </script>
</body>
</html>
""";
    }
}
