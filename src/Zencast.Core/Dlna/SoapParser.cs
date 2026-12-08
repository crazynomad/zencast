using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Zencast.Core.Localization;

namespace Zencast.Core.Dlna;

/// <summary>
/// Namespace-agnostic SOAP XML parser and UPnP response builder with full UTF-8 / Chinese character support.
/// </summary>
public static class SoapParser
{
    private const string SoapEnvNs = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly Regex BareAmpersandRegex = new(
        "&(?!(?:amp|lt|gt|quot|apos|#\\d+|#x[0-9a-fA-F]+);)",
        RegexOptions.Compiled);
    private static readonly Regex TitleTagRegex = new(
        "<(?:[a-zA-Z0-9_-]+:)?title[^>]*>(.*?)</(?:[a-zA-Z0-9_-]+:)?title>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    public static string ExtractMediaTitle(string? didlMetadata, string? fallbackUrl, AppLanguage language = AppLanguage.ZhCn)
    {
        if (!string.IsNullOrWhiteSpace(didlMetadata))
        {
            var raw = didlMetadata!.Trim();
            var candidates = raw.IndexOf("&lt;", StringComparison.OrdinalIgnoreCase) >= 0
                ? new[] { raw, WebUtility.HtmlDecode(raw) }
                : new[] { raw };

            foreach (var candidate in candidates)
            {
                try
                {
                    var doc = XDocument.Parse(candidate);
                    var title = doc.Descendants()
                        .FirstOrDefault(e => string.Equals(e.Name.LocalName, "title", StringComparison.OrdinalIgnoreCase))
                        ?.Value?.Trim();
                    if (!string.IsNullOrEmpty(title))
                    {
                        return title!;
                    }
                }
                catch
                {
                    // Fall through to regex fallback
                }

                var match = TitleTagRegex.Match(candidate);
                if (match.Success)
                {
                    var decoded = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
                    if (!string.IsNullOrEmpty(decoded))
                    {
                        return decoded;
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackUrl) && Uri.TryCreate(fallbackUrl, UriKind.Absolute, out var uri))
        {
            var lastSegment = uri.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault();
            if (!string.IsNullOrWhiteSpace(lastSegment))
            {
                return Uri.UnescapeDataString(lastSegment!);
            }
        }

        return ZencastStrings.DefaultMediaTitle(language);
    }

    public static string? ExtractActionName(string? soapActionHeader, string xmlBody)
    {
        if (!string.IsNullOrWhiteSpace(soapActionHeader))
        {
            var trimmed = soapActionHeader!.Trim().Trim('"');
            var hashIndex = trimmed.LastIndexOf('#');
            if (hashIndex >= 0 && hashIndex < trimmed.Length - 1)
            {
                return trimmed.Substring(hashIndex + 1);
            }
        }

        if (string.IsNullOrWhiteSpace(xmlBody))
        {
            return null;
        }

        var doc = TryParseXmlLenient(xmlBody);
        var body = doc?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Body");
        return body?.Elements().FirstOrDefault()?.Name.LocalName;
    }

    public static string? ExtractArgument(string xmlBody, string argumentName)
    {
        if (string.IsNullOrWhiteSpace(xmlBody) || string.IsNullOrWhiteSpace(argumentName))
        {
            return null;
        }

        var doc = TryParseXmlLenient(xmlBody);
        if (doc is not null)
        {
            var element = doc.Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, argumentName, StringComparison.OrdinalIgnoreCase));
            if (element is not null)
            {
                return element.Value;
            }
        }

        var escapedArg = Regex.Escape(argumentName);
        var fallbackMatch = Regex.Match(
            xmlBody,
            $"<(?:[a-zA-Z0-9_-]+:)?{escapedArg}(?:\\s[^>]*)?>(.*?)</(?:[a-zA-Z0-9_-]+:)?{escapedArg}>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return fallbackMatch.Success
            ? WebUtility.HtmlDecode(fallbackMatch.Groups[1].Value)
            : null;
    }

    private static XDocument? TryParseXmlLenient(string xmlBody)
    {
        try
        {
            return XDocument.Parse(xmlBody);
        }
        catch
        {
            try
            {
                var sanitized = BareAmpersandRegex.Replace(xmlBody, "&amp;");
                return XDocument.Parse(sanitized);
            }
            catch
            {
                return null;
            }
        }
    }

    public static TimeSpan ParseUpnpTimeSpan(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TimeSpan.Zero;
        }

        var trimmed = value!.Trim();
        var formats = new[] { @"h\:mm\:ss", @"hh\:mm\:ss", @"h\:mm\:ss\.fff", @"hh\:mm\:ss\.fff" };
        if (TimeSpan.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        if (TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out parsed))
        {
            return parsed;
        }

        return TimeSpan.Zero;
    }

    public static string FormatUpnpTimeSpan(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero)
        {
            ts = TimeSpan.Zero;
        }

        var totalHours = (int)ts.TotalHours;
        return $"{totalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    public static string BuildSoapResponse(
        string serviceType,
        string actionName,
        IReadOnlyDictionary<string, string>? outputs = null)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.Append($"<s:Envelope xmlns:s=\"{SoapEnvNs}\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">");
        sb.Append("<s:Body>");
        sb.Append($"<u:{SecurityElement.Escape(actionName)}Response xmlns:u=\"{SecurityElement.Escape(serviceType)}\">");

        if (outputs is not null)
        {
            foreach (var kv in outputs)
            {
                var safeKey = SecurityElement.Escape(kv.Key);
                var safeVal = SecurityElement.Escape(kv.Value ?? string.Empty);
                sb.Append($"<{safeKey}>{safeVal}</{safeKey}>");
            }
        }

        sb.Append($"</u:{SecurityElement.Escape(actionName)}Response>");
        sb.Append("</s:Body>");
        sb.Append("</s:Envelope>");
        return sb.ToString();
    }

    public static string BuildSoapFault(string faultString, int errorCode = 401, string errorDescription = "Invalid Action")
    {
        var safeFault = SecurityElement.Escape(faultString);
        var safeDesc = SecurityElement.Escape(errorDescription);
        return $"""
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="{SoapEnvNs}" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
  <s:Body>
    <s:Fault>
      <faultcode>s:Client</faultcode>
      <faultstring>{safeFault}</faultstring>
      <detail>
        <UPnPError xmlns="urn:schemas-upnp-org:control-1-0">
          <errorCode>{errorCode}</errorCode>
          <errorDescription>{safeDesc}</errorDescription>
        </UPnPError>
      </detail>
    </s:Fault>
  </s:Body>
</s:Envelope>
""";
    }
}
