using System.Globalization;

namespace Zencast.Core.Localization;

/// <summary>
/// Supported UI and status languages for Zencast TV and web consoles.
/// </summary>
public enum AppLanguage
{
    ZhCn,
    En
}

/// <summary>
/// Zero-dependency language preference normalization and locale/header resolution helpers.
/// </summary>
public static class LanguageHelper
{
    public const string AutoCode = "auto";
    public const string ZhCnCode = "zh-CN";
    public const string EnCode = "en";

    public static string NormalizePreference(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return AutoCode;
        }

        var trimmed = raw!.Trim();
        if (string.Equals(trimmed, AutoCode, StringComparison.OrdinalIgnoreCase))
        {
            return AutoCode;
        }

        if (StartsWithLanguage(trimmed, "zh"))
        {
            return ZhCnCode;
        }

        if (StartsWithLanguage(trimmed, "en"))
        {
            return EnCode;
        }

        return AutoCode;
    }

    public static bool TryParseExplicit(string? raw, out AppLanguage language)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var trimmed = raw!.Trim();
            if (StartsWithLanguage(trimmed, "zh"))
            {
                language = AppLanguage.ZhCn;
                return true;
            }

            if (StartsWithLanguage(trimmed, "en"))
            {
                language = AppLanguage.En;
                return true;
            }
        }

        language = AppLanguage.En;
        return false;
    }

    public static AppLanguage ResolveFromLocale(string? locale)
    {
        if (!string.IsNullOrWhiteSpace(locale) && StartsWithLanguage(locale!.Trim(), "zh"))
        {
            return AppLanguage.ZhCn;
        }

        return AppLanguage.En;
    }

    public static AppLanguage Resolve(string? preference, string? systemLocale = null)
    {
        if (TryParseExplicit(preference, out var explicitLang))
        {
            return explicitLang;
        }

        var effectiveLocale = string.IsNullOrWhiteSpace(systemLocale)
            ? CultureInfo.CurrentUICulture.Name
            : systemLocale;
        return ResolveFromLocale(effectiveLocale);
    }

    public static AppLanguage ResolveFromAcceptLanguage(
        string? acceptLanguageHeader,
        string? configuredPreference,
        string? systemLocale = null)
    {
        if (TryParseExplicit(configuredPreference, out var explicitLang))
        {
            return explicitLang;
        }

        if (!string.IsNullOrWhiteSpace(acceptLanguageHeader))
        {
            var weighted = new List<(AppLanguage Lang, double Quality, int Order)>();
            var parts = acceptLanguageHeader!.Split(',');
            for (var i = 0; i < parts.Length; i++)
            {
                var segment = parts[i].Trim();
                if (segment.Length == 0)
                {
                    continue;
                }

                var subParts = segment.Split(';');
                var tag = subParts[0].Trim();
                var q = 1.0;

                for (var j = 1; j < subParts.Length; j++)
                {
                    var param = subParts[j].Trim();
                    if (param.StartsWith("q=", StringComparison.OrdinalIgnoreCase))
                    {
                        var qStr = param.Substring(2).Trim();
                        if (double.TryParse(qStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedQ))
                        {
                            q = parsedQ;
                        }
                    }
                }

                if (q <= 0)
                {
                    continue;
                }

                if (StartsWithLanguage(tag, "zh"))
                {
                    weighted.Add((AppLanguage.ZhCn, q, i));
                }
                else if (StartsWithLanguage(tag, "en"))
                {
                    weighted.Add((AppLanguage.En, q, i));
                }
            }

            if (weighted.Count > 0)
            {
                var best = weighted
                    .OrderByDescending(x => x.Quality)
                    .ThenBy(x => x.Order)
                    .First();
                return best.Lang;
            }
        }

        return Resolve(configuredPreference, systemLocale);
    }

    public static string ToCode(AppLanguage language) =>
        language == AppLanguage.ZhCn ? ZhCnCode : EnCode;

    private static bool StartsWithLanguage(string value, string prefix)
    {
        if (value.Length < prefix.Length)
        {
            return false;
        }

        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (value.Length == prefix.Length)
        {
            return true;
        }

        var next = value[prefix.Length];
        return next == '-' || next == '_';
    }
}
