using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public sealed class AppSettings
{
    public bool LiveDataEnabled { get; set; }
    public bool SoundEnabled { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool FollowLocalTime { get; set; }
    public string ProtectedApiKey { get; set; } = "";
}

public sealed class LocalStore
{
    private readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TakeAFlight");
    private readonly JsonSerializerOptions options = new() { WriteIndented = true };

    public AppSettings LoadSettings()
    {
        try
        {
            var path = Path.Combine(folder, "settings.json");
            return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), options) ?? new AppSettings() : new AppSettings();
        }
        catch (IOException)
        {
            return new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        WriteAtomic(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(settings, options));
    }

    public IReadOnlyList<FocusSession> LoadPassport()
    {
        try
        {
            var path = Path.Combine(folder, "passport.json");
            return File.Exists(path) ? JsonSerializer.Deserialize<List<FocusSession>>(File.ReadAllText(path), options) ?? [] : [];
        }
        catch (IOException)
        {
            return [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void SavePassport(IEnumerable<FocusSession> sessions)
    {
        WriteAtomic(Path.Combine(folder, "passport.json"), JsonSerializer.Serialize(sessions.ToList(), options));
    }

    public IReadOnlyList<RecentRoute> LoadRecentRoutes()
    {
        try
        {
            var path = Path.Combine(folder, "recent-routes.json");
            return File.Exists(path) ? JsonSerializer.Deserialize<List<RecentRoute>>(File.ReadAllText(path), options) ?? [] : [];
        }
        catch (IOException)
        {
            return [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void SaveRecentRoutes(IEnumerable<RecentRoute> routes)
    {
        WriteAtomic(Path.Combine(folder, "recent-routes.json"), JsonSerializer.Serialize(routes.ToList(), options));
    }

    public static string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return "";
        var bytes = Encoding.UTF8.GetBytes(plainText);
        return Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
    }

    public static string Unprotect(string protectedText)
    {
        if (string.IsNullOrEmpty(protectedText))
            return "";
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedText), null, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            return "";
        }
    }

    private void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(folder);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content, Encoding.UTF8);
        File.Move(temporary, path, true);
    }
}
