using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using WattSpent.Core.Calculations;

namespace WattSpent;

public sealed record SessionEntry(DateTimeOffset Started, double Seconds, double Skipped,
    double Average, double Peak, double Energy, double Rate, string Currency, bool Interrupted)
{
    [JsonIgnore]
    internal string FilePath { get; init; } = "";

    [JsonIgnore]
    public string Title => $"{Started:g}  ·  {(Interrupted ? "Recovered" : "Completed")}";
    [JsonIgnore]
    public string Duration
    {
        get
        {
            var time = TimeSpan.FromSeconds(Seconds + Skipped);
            return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
        }
    }
    private string CurrencyLabel => Currency == "OWN" ? "Own currency" : Currency;
    [JsonIgnore]
    public string Totals => Seconds > 0
        ? $"{Energy:F6} kWh   ·   {Energy * Rate:F4} {CurrencyLabel}   ·   {Rate} {CurrencyLabel}/kWh"
        : "No measured intervals";
    [JsonIgnore]
    public string Power => (Seconds > 0 ? $"Average {Average:F1} W   ·   " : "")
        + $"Peak {Peak:F1} W" + (Skipped > 0 ? $"   ·   Skipped {Skipped:F1} s" : "");
}

public partial class MainWindow
{
    private string SessionDirectory => Path.Combine(Path.GetDirectoryName(_settingsPath)!, "Sessions");
    private string _sessionId = "";
    private DateTimeOffset _sessionStart;
    private double _nextCheckpoint;
    private FileStream? _sessionLock;

    // A second copy of WattSpent must not recover a session that is still running.
    private static FileStream LockSession(string path) => new(path + ".lock", FileMode.OpenOrCreate,
        FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    private void SaveSession(Session session, bool interrupted)
    {
        _nextCheckpoint = session.Seconds + session.Skipped + 10;
        var entry = new SessionEntry(_sessionStart, session.Seconds, session.Skipped,
            session.Average, session.Peak, session.Energy, session.Rate, Currency, interrupted);
        try
        {
            Directory.CreateDirectory(SessionDirectory);
            string pending = Path.Combine(SessionDirectory, _sessionId + ".pending");
            _sessionLock ??= LockSession(pending);
            File.WriteAllBytes(pending + ".tmp", JsonSerializer.SerializeToUtf8Bytes(entry, StorageJson.Default.SessionEntry));
            File.Move(pending + ".tmp", pending, true);
            if (!interrupted) File.Move(pending, Path.ChangeExtension(pending, ".json"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HistoryNotice.Text = "Could not save the latest session data. Check storage and permissions.";
        }
    }

    private void FinishSession()
    {
        SaveSession(_active!, interrupted: false);
        _sessionLock?.Dispose();
        _sessionLock = null;
        _active = null;
    }

    private void RecoverSessions()
    {
        if (!Directory.Exists(SessionDirectory)) return;
        try
        {
            foreach (var pending in Directory.EnumerateFiles(SessionDirectory, "*.pending"))
            {
                try
                {
                    using var handle = LockSession(pending);
                    File.Move(pending, Path.ChangeExtension(pending, ".json"));
                    HistoryNotice.Text = "Interrupted session saved in History through the last checkpoint.";
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) == 32)
                {
                    // Another window owns this session.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HistoryNotice.Text = "Could not recover session data. Check storage and permissions.";
        }
    }

    private void ShowHistory(object sender, RoutedEventArgs e)
    {
        var entries = new List<SessionEntry>();
        try
        {
            if (Directory.Exists(SessionDirectory))
                foreach (var path in Directory.EnumerateFiles(SessionDirectory, "*.json"))
                    if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _)
                        && Load(path, StorageJson.Default.SessionEntry) is { } entry && entry.Seconds >= 0 && entry.Skipped >= 0
                        && entry.Seconds + entry.Skipped < TimeSpan.MaxValue.TotalSeconds)
                        entries.Add(entry with { FilePath = path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HistoryNotice.Text = "Could not read session history.";
            return;
        }
        entries.Sort(static (a, b) => b.Started.CompareTo(a.Started));
        new HistoryWindow(entries) { Owner = this }.ShowDialog();
    }
}
