using System.IO;
using System.Text.Json;
using BluetoothEditor.Models;

namespace BluetoothEditor.Services;

public class SettingsService
{
    public static string SettingsDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BluetoothEditor");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _timerLock = new();
    private readonly object _writeLock = new();
    private System.Threading.Timer? _debounceTimer;

    /// <summary>Increments per Save so a late debounced write can never overwrite a newer snapshot.</summary>
    private long _sequence;
    private long _lastWrittenSequence = -1;

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
            // Corrupt file, use defaults
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        // Snapshot the JSON on the calling thread to avoid races with the timer thread
        var json = JsonSerializer.Serialize(settings, JsonOptions);

        lock (_timerLock)
        {
            var seq = ++_sequence;
            _debounceTimer?.Dispose();
            _debounceTimer = new System.Threading.Timer(_ => WriteToDisk(json, seq), null, 500, Timeout.Infinite);
        }
    }

    public void SaveImmediate(AppSettings settings)
    {
        long seq;
        lock (_timerLock)
        {
            seq = ++_sequence;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        WriteToDisk(json, seq);
    }

    private void WriteToDisk(string json, long sequence)
    {
        // Disposing the timer does not recall a callback that already started, so a stale write can still
        // arrive after SaveImmediate. The sequence check is what actually keeps the newest snapshot on disk.
        lock (_writeLock)
        {
            if (sequence <= _lastWrittenSequence) return;
            _lastWrittenSequence = sequence;

            try
            {
                Directory.CreateDirectory(SettingsDir);
                var tmpPath = SettingsPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, SettingsPath, overwrite: true);
            }
            catch
            {
                // Silently fail on save errors
            }
        }
    }
}
