using System.Globalization;
using System.Text;
using Zencast.Core.Dlna;
using Zencast.Core.Localization;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;

namespace Zencast.Core.Internal;

/// <summary>
/// Zero-dependency JSON serialization and extraction helpers compatible with netstandard2.0 and net8.0.
/// </summary>
internal static class SimpleJson
{
    public static string Escape(string? value)
    {
        if (value is null)
        {
            return "null";
        }

        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');

        foreach (var ch in value)
        {
            switch (ch)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    if (ch < 0x20)
                    {
                        sb.Append("\\u");
                        sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }

    public static string SerializePlaybackInfo(PlaybackInfo? playback, AppLanguage language = AppLanguage.ZhCn)
    {
        if (playback is null)
        {
            return "null";
        }

        var sb = new StringBuilder(256);
        sb.Append('{');
        sb.Append("\"state\":").Append(Escape(playback.State.ToString())).Append(',');
        sb.Append("\"title\":").Append(Escape(SoapParser.ExtractMediaTitle(playback.CurrentMetadata, playback.CurrentUri, language))).Append(',');
        sb.Append("\"currentUri\":").Append(Escape(playback.CurrentUri)).Append(',');
        sb.Append("\"currentMetadata\":").Append(Escape(playback.CurrentMetadata)).Append(',');
        sb.Append("\"duration\":").Append(Escape(playback.Duration.ToString("c", CultureInfo.InvariantCulture))).Append(',');
        sb.Append("\"position\":").Append(Escape(playback.Position.ToString("c", CultureInfo.InvariantCulture))).Append(',');
        sb.Append("\"volume\":").Append(playback.Volume.ToString(CultureInfo.InvariantCulture)).Append(',');
        sb.Append("\"muted\":").Append(playback.Muted ? "true" : "false").Append(',');
        sb.Append("\"lastError\":").Append(Escape(playback.LastError));
        sb.Append('}');
        return sb.ToString();
    }

    public static string SerializeLogsPayload(PlaybackInfo? playback, IReadOnlyList<CastLogEntry> logs, AppLanguage language = AppLanguage.ZhCn)
    {
        var sb = new StringBuilder(512);
        sb.Append("{\"playback\":");
        sb.Append(SerializePlaybackInfo(playback, language));
        sb.Append(",\"logs\":[");

        for (var i = 0; i < logs.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            var entry = logs[i];
            sb.Append('{');
            sb.Append("\"timestamp\":").Append(Escape(entry.Timestamp.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append("\"level\":").Append(Escape(entry.Level)).Append(',');
            sb.Append("\"category\":").Append(Escape(entry.Category)).Append(',');
            sb.Append("\"message\":").Append(Escape(entry.Message));
            sb.Append('}');
        }

        sb.Append("]}");
        return sb.ToString();
    }

    public static string SerializeHealthPayload(
        string device,
        string baseUrl,
        PlaybackInfo playback,
        double speedBytesPerSec = 0,
        bool showNetworkSpeed = true,
        bool humorousBuffering = true,
        string language = LanguageHelper.AutoCode,
        AppLanguage resolvedLanguage = AppLanguage.En)
    {
        var roundedSpeed = speedBytesPerSec > 0 ? (long)Math.Round(speedBytesPerSec) : 0L;
        var isDirectLan = playback is not null
                          && playback.State != PlaybackTransportState.NoMediaPresent
                          && playback.State != PlaybackTransportState.Stopped
                          && MediaProxyHandler.ShouldBypassProxy(playback.CurrentUri);
        var speedText = isDirectLan && speedBytesPerSec <= 0
            ? ZencastStrings.DirectLanBadge(resolvedLanguage)
            : TransferSpeedMeter.FormatSpeed(speedBytesPerSec);

        var sb = new StringBuilder(384);
        sb.Append('{');
        sb.Append("\"status\":\"ok\",");
        sb.Append("\"device\":").Append(Escape(device)).Append(',');
        sb.Append("\"baseUrl\":").Append(Escape(baseUrl)).Append(',');
        sb.Append("\"directLan\":").Append(isDirectLan ? "true" : "false").Append(',');
        sb.Append("\"speedBytesPerSec\":").Append(roundedSpeed.ToString(CultureInfo.InvariantCulture)).Append(',');
        sb.Append("\"speedText\":").Append(Escape(speedText)).Append(',');
        sb.Append("\"settings\":{");
        sb.Append("\"showNetworkSpeed\":").Append(showNetworkSpeed ? "true" : "false").Append(',');
        sb.Append("\"humorousBuffering\":").Append(humorousBuffering ? "true" : "false").Append(',');
        sb.Append("\"language\":").Append(Escape(LanguageHelper.NormalizePreference(language))).Append(',');
        sb.Append("\"resolvedLanguage\":").Append(Escape(LanguageHelper.ToCode(resolvedLanguage)));
        sb.Append("},");
        sb.Append("\"playback\":").Append(SerializePlaybackInfo(playback, resolvedLanguage));
        sb.Append('}');
        return sb.ToString();
    }

    public static bool TryExtractStringProperty(string json, string propertyName, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrEmpty(propertyName))
        {
            return false;
        }

        var index = 0;
        while (index < json.Length)
        {
            if (json[index] != '"')
            {
                index++;
                continue;
            }

            if (!TryReadJsonString(json, ref index, out var key))
            {
                return false;
            }

            SkipWhitespace(json, ref index);
            if (index < json.Length && json[index] == ':')
            {
                index++;
                SkipWhitespace(json, ref index);
                if (string.Equals(key, propertyName, StringComparison.Ordinal))
                {
                    return index < json.Length && json[index] == '"' && TryReadJsonString(json, ref index, out value);
                }
            }
        }

        return false;
    }

    public static bool TryExtractIntProperty(string json, string propertyName, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrEmpty(propertyName))
        {
            return false;
        }

        var index = 0;
        while (index < json.Length)
        {
            if (json[index] != '"')
            {
                index++;
                continue;
            }

            if (!TryReadJsonString(json, ref index, out var key))
            {
                return false;
            }

            SkipWhitespace(json, ref index);
            if (index < json.Length && json[index] == ':')
            {
                index++;
                SkipWhitespace(json, ref index);
                if (string.Equals(key, propertyName, StringComparison.Ordinal))
                {
                    var start = index;
                    if (index < json.Length && (json[index] == '-' || json[index] == '+'))
                    {
                        index++;
                    }
                    while (index < json.Length && char.IsDigit(json[index]))
                    {
                        index++;
                    }

                    return index > start
                           && int.TryParse(json.Substring(start, index - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
                }
            }
        }

        return false;
    }

    public static bool TryExtractBoolProperty(string json, string propertyName, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrEmpty(propertyName))
        {
            return false;
        }

        var index = 0;
        while (index < json.Length)
        {
            if (json[index] != '"')
            {
                index++;
                continue;
            }

            if (!TryReadJsonString(json, ref index, out var key))
            {
                return false;
            }

            SkipWhitespace(json, ref index);
            if (index < json.Length && json[index] == ':')
            {
                index++;
                SkipWhitespace(json, ref index);
                if (string.Equals(key, propertyName, StringComparison.Ordinal))
                {
                    if (index + 4 <= json.Length &&
                        string.Compare(json, index, "true", 0, 4, StringComparison.Ordinal) == 0 &&
                        (index + 4 == json.Length || IsJsonDelimiter(json[index + 4])))
                    {
                        value = true;
                        return true;
                    }

                    if (index + 5 <= json.Length &&
                        string.Compare(json, index, "false", 0, 5, StringComparison.Ordinal) == 0 &&
                        (index + 5 == json.Length || IsJsonDelimiter(json[index + 5])))
                    {
                        value = false;
                        return true;
                    }

                    return false;
                }
            }
        }

        return false;
    }

    private static bool IsJsonDelimiter(char ch) =>
        char.IsWhiteSpace(ch) || ch == ',' || ch == '}' || ch == ']';

    private static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }
    }

    private static bool TryReadJsonString(string json, ref int index, out string result)
    {
        result = string.Empty;
        if (index >= json.Length || json[index] != '"')
        {
            return false;
        }

        index++;
        var sb = new StringBuilder();
        while (index < json.Length)
        {
            var ch = json[index++];
            if (ch == '"')
            {
                result = sb.ToString();
                return true;
            }

            if (ch != '\\')
            {
                sb.Append(ch);
                continue;
            }

            if (index >= json.Length)
            {
                return false;
            }

            var esc = json[index++];
            switch (esc)
            {
                case '"':
                    sb.Append('"');
                    break;
                case '\\':
                    sb.Append('\\');
                    break;
                case '/':
                    sb.Append('/');
                    break;
                case 'b':
                    sb.Append('\b');
                    break;
                case 'f':
                    sb.Append('\f');
                    break;
                case 'n':
                    sb.Append('\n');
                    break;
                case 'r':
                    sb.Append('\r');
                    break;
                case 't':
                    sb.Append('\t');
                    break;
                case 'u':
                    if (index + 4 > json.Length)
                    {
                        return false;
                    }

                    var hex = json.Substring(index, 4);
                    if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codePoint))
                    {
                        return false;
                    }

                    sb.Append((char)codePoint);
                    index += 4;
                    break;
                default:
                    sb.Append(esc);
                    break;
            }
        }

        return false;
    }
}
