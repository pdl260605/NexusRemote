using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using NexusRemote.Core.Models;

namespace NexusRemote.Core.Storage;

public class DeviceStore
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public DeviceStore(string? customPath = null)
    {
        if (!string.IsNullOrEmpty(customPath))
        {
            _filePath = customPath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData))
            {
                appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            string dir = Path.Combine(appData, "NexusRemote");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, "devices.json");
        }
    }

    public async Task<List<RemoteDevice>> LoadDevicesAsync()
    {
        if (!File.Exists(_filePath))
        {
            return new List<RemoteDevice>();
        }

        try
        {
            using var stream = File.OpenRead(_filePath);
            var devices = await JsonSerializer.DeserializeAsync<List<RemoteDevice>>(stream, JsonOptions).ConfigureAwait(false);
            return devices ?? new List<RemoteDevice>();
        }
        catch
        {
            return new List<RemoteDevice>();
        }
    }

    public async Task SaveDevicesAsync(IEnumerable<RemoteDevice> devices)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var stream = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(stream, devices.ToList(), JsonOptions).ConfigureAwait(false);
        }
        catch
        {
            // Ignore write failures in restricted environments
        }
    }

    public async Task AddOrUpdateDeviceAsync(RemoteDevice device)
    {
        var list = await LoadDevicesAsync().ConfigureAwait(false);
        var existing = list.FirstOrDefault(d => d.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase) ||
                                               (d.IpAddress == device.IpAddress && d.Port == device.Port && !string.IsNullOrEmpty(d.IpAddress)));
        if (existing != null)
        {
            existing.Name = string.IsNullOrEmpty(device.Name) ? existing.Name : device.Name;
            existing.Hostname = string.IsNullOrEmpty(device.Hostname) ? existing.Hostname : device.Hostname;
            existing.IpAddress = device.IpAddress;
            existing.Port = device.Port;
            existing.OperatingSystem = string.IsNullOrEmpty(device.OperatingSystem) ? existing.OperatingSystem : device.OperatingSystem;
            if (!string.IsNullOrEmpty(device.AuthToken))
            {
                existing.AuthToken = device.AuthToken;
            }
            existing.LastSeen = device.LastSeen;
            existing.Status = device.Status;
        }
        else
        {
            list.Add(device);
        }

        await SaveDevicesAsync(list).ConfigureAwait(false);
    }

    public async Task RemoveDeviceAsync(string deviceId)
    {
        var list = await LoadDevicesAsync().ConfigureAwait(false);
        list.RemoveAll(d => d.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
        await SaveDevicesAsync(list).ConfigureAwait(false);
    }
}
