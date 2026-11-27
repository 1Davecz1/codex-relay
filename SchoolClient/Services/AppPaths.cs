using System.IO;
using System.Text.Json;

namespace SchoolClient.Services;

// Where everything lives. Layout (same at C:\ClaudeCode\Codex and at X:\Codex):
//   <root>\Data\in, Data\out, Data\heartbeat.json, Data\usage.json   (shared with HomeServer)
//   <root>\SchoolClient\saved_chats\                                  (saved conversations)
//   <root>\SchoolClient\bin\SchoolClient.exe                          (published app)
// settings.json next to the .exe can point DataDir somewhere else, e.g. "X:\\Codex\\Data".
public static class AppPaths
{
    public static string Root { get; }
    public static string DataDir { get; }
    public static string? Notice { get; }   // set when a fallback folder is in use
    private const string HomeData = @"C:\ClaudeCode\Codex\Data";
    public static string InDir => Path.Combine(DataDir, "in");
    public static string OutDir => Path.Combine(DataDir, "out");
    public static string HeartbeatFile => Path.Combine(DataDir, "heartbeat.json");
    public static string UsageFile => Path.Combine(DataDir, "usage.json");
    public static string SavedChatsDir { get; }
    public static string HistoryFile => Path.Combine(Root, "SchoolClient", "cache", "history.json");

    static AppPaths()
    {
        string exeDir = AppContext.BaseDirectory;
        Root = FindRoot(exeDir);
        DataDir = ReadConfiguredDataDir(exeDir) ?? Path.Combine(Root, "Data");
        // The configured drive (e.g. X:) isn't mounted: use the local project folder and say so.
        string drive = Path.GetPathRoot(DataDir) ?? "";
        if (!Directory.Exists(drive) && Directory.Exists(HomeData))
        {
            Notice = $"{drive} isn't reachable, so {HomeData} is used.";
            DataDir = HomeData;
        }
        SavedChatsDir = Path.Combine(Root, "SchoolClient", "saved_chats");
    }

    // Walk up from the .exe until we find the folder that holds SchoolClient next to Data or HomeServer.
    private static string FindRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            bool hasClient = Directory.Exists(Path.Combine(dir.FullName, "SchoolClient"));
            bool hasData = Directory.Exists(Path.Combine(dir.FullName, "Data")) || Directory.Exists(Path.Combine(dir.FullName, "HomeServer"));
            if (hasClient && hasData) return dir.FullName;
            dir = dir.Parent;
        }
        // Fallback for SchoolClient\bin\SchoolClient.exe: two folders up.
        return Path.GetFullPath(Path.Combine(start, "..", ".."));
    }

    private static string? ReadConfiguredDataDir(string exeDir)
    {
        try
        {
            string file = Path.Combine(exeDir, "settings.json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("DataDir", out var value) && value.GetString() is { Length: > 0 } path)
                return Path.GetFullPath(path, exeDir);
        }
        catch (Exception)
        {
            // A broken settings.json falls back to the default layout.
        }
        return null;
    }
}
