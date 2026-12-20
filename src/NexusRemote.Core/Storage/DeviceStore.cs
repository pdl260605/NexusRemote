using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Models;

namespace NexusRemote.Core.Storage;

public class DeviceStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _fileLock = new(1, 1);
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
        await _fileLock.WaitAsync().ConfigureAwait(false);
        try
        {
            return await LoadDevicesUnsafeAsync().ConfigureAwait(false);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private async Task<List<RemoteDevice>> LoadDevicesUnsafeAsync()
    {
        if (!File.Exists(_filePath))
        {
            return new List<RemoteDevice>();
        }

        try
        {
            using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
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
        var snapshot = devices.ToList();
        await _fileLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await SaveDevicesUnsafeAsync(snapshot).ConfigureAwait(false);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private async Task SaveDevicesUnsafeAsync(List<RemoteDevice> devices)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = _filePath + ".tmp";
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, devices, JsonOptions).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            // Ignore write failures in restricted environments
        }
    }

    public async Task AddOrUpdateDeviceAsync(RemoteDevice device)
    {
        await _fileLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var list = await LoadDevicesUnsafeAsync().ConfigureAwait(false);
            var existing = list.FirstOrDefault(d =>
                (!string.IsNullOrEmpty(device.Id) && d.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase)) ||
                (d.IpAddress == device.IpAddress && d.Port == device.Port && !string.IsNullOrEmpty(d.IpAddress)));

            if (existing != null)
            {
                if (!string.IsNullOrEmpty(device.Name)) existing.Name = device.Name;
                if (!string.IsNullOrEmpty(device.Hostname)) existing.Hostname = device.Hostname;
                existing.IpAddress = device.IpAddress;
                existing.Port = device.Port;
                if (!string.IsNullOrEmpty(device.OperatingSystem)) existing.OperatingSystem = device.OperatingSystem;
                if (!string.IsNullOrEmpty(device.AuthToken)) existing.AuthToken = device.AuthToken;
                if (!string.IsNullOrEmpty(device.Group)) existing.Group = device.Group;
                existing.Notes = device.Notes ?? existing.Notes;
                existing.LastSeen = device.LastSeen;
                existing.Status = device.Status;
            }
            else
            {
                list.Add(device);
            }

            await SaveDevicesUnsafeAsync(list).ConfigureAwait(false);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public async Task RemoveDeviceAsync(string deviceId)
    {
        await _fileLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var list = await LoadDevicesUnsafeAsync().ConfigureAwait(false);
            list.RemoveAll(d => d.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            await SaveDevicesUnsafeAsync(list).ConfigureAwait(false);
        }
        finally
        {
            _fileLock.Release();
        }
    }
}
