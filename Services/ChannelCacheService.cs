using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EyePeeOnMyTV.Models;

namespace EyePeeOnMyTV.Services;

/// <summary>
/// Persists the last downloaded channel list under %AppData%\EyePeeOnMyTV\channels-cache.json so
/// the app can skip re-downloading it until the user's "refresh every N days" interval has passed.
/// The cache is tagged with a hash of the playlist URL (not the URL itself — Xtream URLs embed the
/// password), so changing the playlist source in Settings invalidates it automatically.
/// </summary>
public static class ChannelCacheService
{
    private sealed class CacheFile
    {
        public DateTime FetchedUtc { get; set; }
        public string SourceHash { get; set; } = string.Empty;
        public List<Channel> Channels { get; set; } = new();
    }

    private static readonly string CacheFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "EyePeeOnMyTV",
        "channels-cache.json");

    public static void Save(string playlistUrl, List<Channel> channels)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFilePath)!);
            var cache = new CacheFile
            {
                FetchedUtc = DateTime.UtcNow,
                SourceHash = Hash(playlistUrl),
                Channels = channels,
            };
            File.WriteAllText(CacheFilePath, JsonSerializer.Serialize(cache));
        }
        catch
        {
            // Cache is an optimization; failing to write it must never break channel loading.
        }
    }

    /// <summary>
    /// Returns the cached channels and when they were downloaded, or null when there's no usable
    /// cache for this playlist URL (missing, unreadable, empty, or from a different source).
    /// </summary>
    public static (List<Channel> Channels, DateTime FetchedUtc)? Load(string playlistUrl)
    {
        var cache = Read();
        if (cache is null || cache.Channels.Count == 0 || cache.SourceHash != Hash(playlistUrl))
        {
            return null;
        }

        return (cache.Channels, cache.FetchedUtc);
    }

    /// <summary>When the cached list was downloaded, regardless of source; null if there is none.</summary>
    public static DateTime? GetLastRefreshedUtc() => Read()?.FetchedUtc;

    private static CacheFile? Read()
    {
        try
        {
            return File.Exists(CacheFilePath)
                ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(CacheFilePath))
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
