using Zencast.Core.Localization;

namespace Zencast.Core.Player;

/// <summary>
/// Living-room friendly device name presets and remote-control cyclers for TV settings.
/// </summary>
public static class DeviceNamePresets
{
    private static readonly string[] ZhPresets =
    {
        "Zencast Samsung TV",
        "客厅三星电视",
        "卧室三星电视",
        "书房三星电视",
        "影音室三星电视"
    };

    private static readonly string[] EnPresets =
    {
        "Zencast Samsung TV",
        "Living Room TV",
        "Bedroom TV",
        "Study TV",
        "Home Theater TV"
    };

    private static readonly string[] LanguageOptions =
    {
        LanguageHelper.AutoCode,
        LanguageHelper.ZhCnCode,
        LanguageHelper.EnCode
    };

    public static IReadOnlyList<string> GetPresets(AppLanguage language) =>
        language == AppLanguage.ZhCn ? ZhPresets : EnPresets;

    public static string CycleName(string? currentName, int delta, AppLanguage language)
    {
        var presets = GetPresets(language);
        var trimmed = string.IsNullOrWhiteSpace(currentName) ? string.Empty : currentName!.Trim();
        var step = delta < 0 ? -1 : 1;

        var currentIndex = -1;
        for (var i = 0; i < presets.Count; i++)
        {
            if (string.Equals(presets[i], trimmed, StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = i;
                break;
            }
        }

        if (currentIndex < 0)
        {
            return step > 0 ? presets[0] : presets[presets.Count - 1];
        }

        var nextIndex = ((currentIndex + step) % presets.Count + presets.Count) % presets.Count;
        return presets[nextIndex];
    }

    public static string CycleLanguage(string? currentPreference, int delta)
    {
        var normalized = LanguageHelper.NormalizePreference(currentPreference);
        var step = delta < 0 ? -1 : 1;

        var currentIndex = 0;
        for (var i = 0; i < LanguageOptions.Length; i++)
        {
            if (string.Equals(LanguageOptions[i], normalized, StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = i;
                break;
            }
        }

        var nextIndex = ((currentIndex + step) % LanguageOptions.Length + LanguageOptions.Length) % LanguageOptions.Length;
        return LanguageOptions[nextIndex];
    }
}
