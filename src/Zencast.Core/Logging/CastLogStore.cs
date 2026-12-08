using System.Net;
using Zencast.Core.Internal;
using Zencast.Core.Localization;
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

    public string RenderJson(PlaybackInfo? playback = null, AppLanguage language = AppLanguage.ZhCn)
    {
        return SimpleJson.SerializeLogsPayload(playback, GetSnapshot(), language);
    }

    public string RenderHtml(string deviceName, string baseUrl, AppLanguage language = AppLanguage.ZhCn)
    {
        var safeName = WebUtility.HtmlEncode(deviceName);
        var safeUrl = WebUtility.HtmlEncode(baseUrl);
        var langCode = ZencastStrings.HtmlLang(language);
        var titleSuffix = WebUtility.HtmlEncode(ZencastStrings.LogsPageTitleSuffix(language));
        var headingSuffix = WebUtility.HtmlEncode(ZencastStrings.LogsHeadingSuffix(language));
        var serviceUrlLabel = WebUtility.HtmlEncode(ZencastStrings.LogsServiceUrlLabel(language));
        var castLinkLabel = WebUtility.HtmlEncode(ZencastStrings.LogsCastLinkLabel(language));
        var refreshLabel = WebUtility.HtmlEncode(ZencastStrings.LogsRefreshLabel(language));
        var loadingPlayback = WebUtility.HtmlEncode(ZencastStrings.LogsLoadingPlayback(language));
        var loadingEntries = WebUtility.HtmlEncode(ZencastStrings.LogsLoadingEntries(language));

        var stateLabel = SimpleJson.Escape(ZencastStrings.LogsStateLabel(language));
        var volLabel = SimpleJson.Escape(ZencastStrings.LogsVolumeLabel(language));
        var mutedLabel = SimpleJson.Escape(ZencastStrings.LogsMutedLabel(language));
        var urlLabel = SimpleJson.Escape(ZencastStrings.LogsUrlLabel(language));
        var errLabel = SimpleJson.Escape(ZencastStrings.LogsErrorLabel(language));
        var noneLabel = SimpleJson.Escape(ZencastStrings.LogsNoneLabel(language));
        var emptyList = SimpleJson.Escape(ZencastStrings.LogsEmptyList(language));
        var refreshFailed = SimpleJson.Escape(ZencastStrings.LogsRefreshFailedPrefix(language));
        var langParam = LanguageHelper.ToCode(language);

        return $$"""
<!DOCTYPE html>
<html lang="{{langCode}}">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{safeName}} - {{titleSuffix}}</title>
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
      <h1>{{safeName}} · {{headingSuffix}}</h1>
      <div class="meta">{{serviceUrlLabel}} {{safeUrl}} | <a href="/cast?lang={{langParam}}">{{castLinkLabel}}</a> | <a href="/description.xml">UPnP XML</a> | <a href="/logs?lang=zh-CN">中文</a> / <a href="/logs?lang=en">EN</a></div>
    </div>
    <div class="meta" id="refreshInfo">{{refreshLabel}}</div>
  </header>
  <div class="status" id="playback">{{loadingPlayback}}</div>
  <div class="logs" id="logList">{{loadingEntries}}</div>
  <script>
    const L = {
      state: {{stateLabel}},
      vol: {{volLabel}},
      muted: {{mutedLabel}},
      url: {{urlLabel}},
      err: {{errLabel}},
      none: {{noneLabel}},
      empty: {{emptyList}},
      fail: {{refreshFailed}}
    };
    function esc(s) {
      return String(s ?? '').replace(/[&<>"]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
    }
    async function poll() {
      try {
        const res = await fetch('/api/logs?lang={{langParam}}', { cache: 'no-store' });
        const data = await res.json();
        const pb = data.playback || {};
        document.getElementById('playback').innerHTML =
          `<b>${esc(L.state)}</b> ${esc(pb.state)} | <b>${esc(L.vol)}</b> ${esc(pb.volume)} | <b>${esc(L.muted)}</b> ${esc(pb.muted)} | <b>${esc(L.url)}</b> ${esc(pb.currentUri || L.none)}` +
          (pb.lastError ? `<br/><span style="color:#f85149"><b>${esc(L.err)}</b> ${esc(pb.lastError)}</span>` : '');
        const list = document.getElementById('logList');
        const rows = (data.logs || []).slice().reverse().map(e => {
          const ts = new Date(e.timestamp).toLocaleTimeString();
          return `<div class="row"><span class="${esc(e.level)}">[${esc(ts)} ${esc(e.level)}]</span> <span class="cat">[${esc(e.category)}]</span> ${esc(e.message)}</div>`;
        });
        list.innerHTML = rows.join('') || `<div class="row">${esc(L.empty)}</div>`;
      } catch (err) {
        document.getElementById('refreshInfo').textContent = L.fail + err;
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
