using System.IO;
using System.Text.Json;

namespace RelayClient.Services;

public enum WatcherState { Online, DriveOnly, Offline }

// Reads Data\heartbeat.json and Data\usage.json written by HomeServer.
public class StatusReader
{
    private long _lastTimestamp;
    private DateTime _lastChange = DateTime.MinValue;

    public Heartbeat? LastHeartbeat { get; private set; }

    // Online    = the drive is reachable and HomeServer updated the heartbeat in the last 10 s.
    // DriveOnly = the drive is reachable but the heartbeat is old or missing (HomeServer not running).
    // Offline   = the Data folder can't be reached at all.
    public WatcherState Check()
    {
        if (!Directory.Exists(AppPaths.DataDir)) { LastHeartbeat = null; return WatcherState.Offline; }

        LastHeartbeat = ReadJson<Heartbeat>(AppPaths.HeartbeatFile);
        if (LastHeartbeat == null || LastHeartbeat.Status != "online") return WatcherState.DriveOnly;

        // Compare against our own clock only when the timestamp changes, so a clock difference
        // between the home PC and the school PC doesn't matter.
        if (LastHeartbeat.Timestamp != _lastTimestamp)
        {
            bool firstRead = _lastTimestamp == 0;
            _lastTimestamp = LastHeartbeat.Timestamp;
            long ageMs = DateTimeOffset.Now.ToUnixTimeMilliseconds() - LastHeartbeat.Timestamp;
            _lastChange = firstRead && Math.Abs(ageMs) > 15000 ? DateTime.MinValue : DateTime.Now;
        }
        return DateTime.Now - _lastChange < TimeSpan.FromSeconds(10) ? WatcherState.Online : WatcherState.DriveOnly;
    }

    // The heartbeat as it is on disk (a stopped HomeServer leaves status "offline").
    public Heartbeat? ReadHeartbeat() => ReadJson<Heartbeat>(AppPaths.HeartbeatFile);

    public UsageFile? ReadUsage() => ReadJson<UsageFile>(AppPaths.UsageFile);

    private static T? ReadJson<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null;
        }
        catch (Exception)
        {
            return null; // file is being replaced right now; the next check will read it
        }
    }
}
