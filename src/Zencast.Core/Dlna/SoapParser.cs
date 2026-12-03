using System.Globalization;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace Zencast.Core.Dlna;

/// <summary>
/// Namespace-agnostic SOAP XML parser and UPnP response builder with full UTF-8 / Chinese character support.
/// </summary>
public static class SoapParser
{
    private const string SoapEnvNs = "http://schemas.xmlsoap.org/soap/envelope/";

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

        try
        {
            var doc = XDocument.Parse(xmlBody);
            var body = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Body");
            return body?.Elements().FirstOrDefault()?.Name.LocalName;
        }
        catch
        {
            return null;
        }
    }

    public static string? ExtractArgument(string xmlBody, string argumentName)
    {
        if (string.IsNullOrWhiteSpace(xmlBody))
        {
            return null;
        }

        try
        {
            var doc = XDocument.Parse(xmlBody);
            var element = doc.Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, argumentName, StringComparison.OrdinalIgnoreCase));
            return element?.Value;
        }
        catch
        {
            return null;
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
