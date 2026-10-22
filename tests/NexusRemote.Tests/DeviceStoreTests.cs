using System;
using System.IO;
using System.Threading.Tasks;
using NexusRemote.Core.Models;
using NexusRemote.Core.Storage;
using Xunit;

namespace NexusRemote.Tests;

public class DeviceStoreTests : IDisposable
{
    private readonly string _tempFile;

    public DeviceStoreTests()
    {
        _tempFile = Path.Combine(Path.GetTempPath(), $"nexus_test_{Guid.NewGuid():N}.json");
    }

    [Fact]
    public async Task AddOrUpdateDevice_PersistsAndLoadsCorrectly()
    {
        var store = new DeviceStore(_tempFile);
        var dev = new RemoteDevice
        {
            Id = "999-888-777",
            Name = "Production Server",
            IpAddress = "10.0.0.5",
            Port = 52100,
            AuthToken = "token_abc"
        };

        await store.AddOrUpdateDeviceAsync(dev);

        var loaded = await store.LoadDevicesAsync();
        Assert.Single(loaded);
        Assert.Equal("999-888-777", loaded[0].Id);
        Assert.Equal("Production Server", loaded[0].Name);
        Assert.Equal("token_abc", loaded[0].AuthToken);

        // Update existing device
        dev.Name = "Renamed Server";
        await store.AddOrUpdateDeviceAsync(dev);

        var updated = await store.LoadDevicesAsync();
        Assert.Single(updated);
        Assert.Equal("Renamed Server", updated[0].Name);

        // Remove device
        await store.RemoveDeviceAsync(dev.Id);
        var afterRemove = await store.LoadDevicesAsync();
        Assert.Empty(afterRemove);
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_tempFile)) File.Delete(_tempFile);
        }
        catch { }
    }
}
