using System.IO;
using System.Text.Json;

namespace RelayClient.Services;

// Where everything lives. Layout (same at C:\ClaudeCode\Codex and at X:\Codex):
//   <root>\Data\in, Data\out, Data\heartbeat.json, Data\usage.json   (shared with HomeServer)
//   <root>\RelayClient\saved_chats\                                  (saved conversations)
//   <root>\RelayClient\bin\RelayClient.exe                          (published app)
// settings.json next to the .exe can point DataDir somewhere else, e.g. "X:\\Codex\\Data".
public static class AppPaths
{
    public static string Root { get; }
    public static string DataDir { get; }
    public static string InDir => Path.Combine(DataDir, "in");
    public static string OutDir => Path.Combine(DataDir, "out");
    public static string HeartbeatFile => Path.Combine(DataDir, "heartbeat.json");
    public static string UsageFile => Path.Combine(DataDir, "usage.json");
    public static string SavedChatsDir { get; }
    public static string HistoryFile => Path.Combine(Root, "RelayClient", "cache", "history.json");

    static AppPaths()
    {
        string exeDir = AppContext.BaseDirectory;
        Root = FindRoot(exeDir);
        string local = Path.Combine(Root, "Data");
        DataDir = Environment.GetEnvironmentVariable("CODEX_RELAY_DATA") is { Length: > 0 } overrideDir ? Path.GetFullPath(overrideDir) : ReadConfiguredDataDir(exeDir) ?? (!Directory.Exists(local) && Directory.Exists(@"X:\Codex\Data") ? @"X:\Codex\Data" : local);
        SavedChatsDir = Path.Combine(Root, "RelayClient", "saved_chats");
    }

    // Walk up from the .exe until we find the folder that holds RelayClient next to Data or HomeServer.
    private static string FindRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            bool hasClient = Directory.Exists(Path.Combine(dir.FullName, "RelayClient"));
            bool hasData = Directory.Exists(Path.Combine(dir.FullName, "Data")) || Directory.Exists(Path.Combine(dir.FullName, "HomeServer"));
            if (hasClient && hasData) return dir.FullName;
            dir = dir.Parent;
        }
        // Fallback for RelayClient\bin\RelayClient.exe: two folders up.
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
