using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// When each person's Scrunchee last synced with the plugin, from which device and app
/// version, for the settings page's People and Overview. Recorded on <c>/keys</c> and kept in
/// one small file in the plugin's data folder, outside the configuration, so a save from the
/// settings page can't overwrite it.
/// </summary>
internal static class PeopleSeenStore
{
    /// <summary>How many devices are kept per person; the oldest goes first.</summary>
    internal const int MaxDevicesPerPerson = 10;

    // A device syncing again with nothing new is written at most this often.
    private static readonly TimeSpan WriteEvery = TimeSpan.FromMinutes(5);

    private static readonly object _lock = new();
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private static Dictionary<Guid, List<DeviceSeen>>? _seen;
    private static string? _loadedFrom;

    /// <summary>
    /// Gets or sets the folder the file lives in. Defaults to the plugin's own data folder;
    /// tests point it elsewhere.
    /// </summary>
    public static string? FolderOverride { get; set; }

    private static string FilePath => Path.Combine(FolderOverride ?? Plugin.Instance!.DataFolderPath, "people-seen.json");

    /// <summary>
    /// Records a sync. A device name or app version that isn't known keeps the last one seen.
    /// </summary>
    /// <param name="userId">The person.</param>
    /// <param name="deviceId">The device's id, as the app sends it.</param>
    /// <param name="deviceName">The device's name, if known.</param>
    /// <param name="appVersion">The app's version, if known.</param>
    /// <param name="when">When (UTC).</param>
    public static void Record(Guid userId, string? deviceId, string? deviceName, string? appVersion, DateTime when)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        lock (_lock)
        {
            var seen = Load();
            if (!seen.TryGetValue(userId, out var devices))
            {
                devices = new List<DeviceSeen>();
                seen[userId] = devices;
            }

            var device = devices.FirstOrDefault(d => d.DeviceId == deviceId);
            var changed = device == null
                || (!string.IsNullOrWhiteSpace(appVersion) && appVersion != device.AppVersion)
                || (!string.IsNullOrWhiteSpace(deviceName) && deviceName != device.DeviceName)
                || when - device.LastSync >= WriteEvery;
            if (device == null)
            {
                device = new DeviceSeen { DeviceId = deviceId };
                devices.Add(device);
            }

            device.LastSync = when;
            device.DeviceName = string.IsNullOrWhiteSpace(deviceName) ? device.DeviceName : deviceName;
            device.AppVersion = string.IsNullOrWhiteSpace(appVersion) ? device.AppVersion : appVersion;
            devices.Sort((a, b) => b.LastSync.CompareTo(a.LastSync));
            if (devices.Count > MaxDevicesPerPerson)
            {
                devices.RemoveRange(MaxDevicesPerPerson, devices.Count - MaxDevicesPerPerson);
            }

            if (changed)
            {
                Write(seen);
            }
        }
    }

    /// <summary>
    /// A person's devices, the most recent sync first; empty when they have never synced.
    /// </summary>
    /// <param name="userId">The person.</param>
    /// <returns>Copies of their device entries.</returns>
    public static List<DeviceSeen> For(Guid userId)
    {
        lock (_lock)
        {
            return Load().TryGetValue(userId, out var devices)
                ? devices.Select(d => new DeviceSeen { DeviceId = d.DeviceId, DeviceName = d.DeviceName, AppVersion = d.AppVersion, LastSync = d.LastSync }).ToList()
                : new List<DeviceSeen>();
        }
    }

    /// <summary>
    /// Forgets a person's devices, for someone no longer on the server.
    /// </summary>
    /// <param name="userId">The person.</param>
    public static void Forget(Guid userId)
    {
        lock (_lock)
        {
            var seen = Load();
            if (seen.Remove(userId))
            {
                Write(seen);
            }
        }
    }

    private static Dictionary<Guid, List<DeviceSeen>> Load()
    {
        var path = FilePath;
        if (_seen != null && _loadedFrom == path)
        {
            return _seen;
        }

        _loadedFrom = path;
        try
        {
            _seen = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<Guid, List<DeviceSeen>>>(File.ReadAllText(path)) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // A damaged file only loses who synced when; it fills again.
            _seen = new();
        }

        return _seen;
    }

    private static void Write(Dictionary<Guid, List<DeviceSeen>> seen)
    {
        try
        {
            var path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(seen, _json));
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            // Best effort: tried again at the next sync.
        }
    }
}

/// <summary>
/// One device a person's Scrunchee synced from.
/// </summary>
public class DeviceSeen
{
    /// <summary>
    /// Gets or sets the device's id, as the app sends it.
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the device's name, as Jellyfin's session has it (empty when not known).
    /// </summary>
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the app's version (empty when not known).
    /// </summary>
    public string AppVersion { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when it last synced (UTC).
    /// </summary>
    public DateTime LastSync { get; set; }
}
