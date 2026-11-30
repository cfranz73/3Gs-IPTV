using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using EyePeeOnMyTV.Models;

namespace EyePeeOnMyTV.Services;

/// <summary>
/// Loads/saves app settings as JSON under %AppData%\EyePeeOnMyTV\settings.json — this app has no
/// other persistence mechanism, so this is the one place settings are read or written.
/// </summary>
public static class SettingsService
{
    private static readonly string SettingsFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "EyePeeOnMyTV",
        "settings.json");

    // Captured when this class first loads — before the first Load()/Save() — so it stays true for
    // the whole first launch even after settings get written to disk.
    public static readonly bool IsFirstLaunch = !File.Exists(SettingsFilePath);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Corrupt or unreadable settings file — fall back to defaults rather than crash startup.
        }

        return CreateFirstRunDefaults();
    }

    public static void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(SettingsFilePath)!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// Old builds seeded this placeholder as the first-run M3U URL; a settings.json saved from
    /// those defaults still holds it, so it counts as "no IPTV source" (see HasIptvSource).
    /// </summary>
    public const string LegacyPlaceholderM3uUrl = "https://your-provider.example/m3u/USERNAME/PASSWORD";

    /// <summary>
    /// Seed for a brand-new settings file. No playlist source on purpose: with none set, startup
    /// opens Settings so the user enters their M3U URL or Xtream Codes login (see
    /// MainWindow.MainWindow_Loaded). Once saved once, the real file takes over.
    /// </summary>
    private static AppSettings CreateFirstRunDefaults() => new()
    {
        PlaylistMode = PlaylistSourceMode.M3uUrl,
        M3uUrl = string.Empty,
        EpgUrls = new List<string> { "https://epg.iptv.cat/epg.xml" },
    };

    /// <summary>
    /// Whether the settings hold enough to build a playlist URL: an M3U URL in M3U mode, or a
    /// server, username and password in Xtream Codes mode.
    /// </summary>
    public static bool HasIptvSource(AppSettings settings) => settings.PlaylistMode switch
    {
        PlaylistSourceMode.XtreamCodes =>
            !string.IsNullOrWhiteSpace(settings.Xtream.ServerUrl) &&
            !string.IsNullOrWhiteSpace(settings.Xtream.Username) &&
            !string.IsNullOrWhiteSpace(settings.Xtream.Password),
        _ => !string.IsNullOrWhiteSpace(settings.M3uUrl) &&
             !string.Equals(settings.M3uUrl.Trim(), LegacyPlaceholderM3uUrl, StringComparison.OrdinalIgnoreCase),
    };
}
