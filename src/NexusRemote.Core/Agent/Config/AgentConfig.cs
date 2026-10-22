using System;
using System.IO;
using System.Text.Json;
using NexusRemote.Core.Security;

namespace NexusRemote.Core.Agent.Config;

public class AgentConfig
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = Environment.MachineName;
    public string Password { get; set; } = string.Empty;
    public int ListenPort { get; set; } = 52100;
    public string SignalingServerUrl { get; set; } = "http://localhost:52150";
    public bool EnableLanDiscovery { get; set; } = true;
    public int FpsLimit { get; set; } = 25;
    public int JpegQuality { get; set; } = 75;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AgentConfig LoadOrCreate(string? configPath = null)
    {
        string path = configPath ?? GetDefaultConfigPath();
        if (File.Exists(path))
        {
            try
            {
                string json = File.ReadAllText(path);
                var config = JsonSerializer.Deserialize<AgentConfig>(json, JsonOptions);
                if (config != null)
                {
                    if (string.IsNullOrEmpty(config.DeviceId))
                    {
                        config.DeviceId = CryptoService.GenerateDeviceId();
                    }
                    if (string.IsNullOrEmpty(config.Password))
                    {
                        config.Password = CryptoService.GenerateRandomPassword(8);
                    }
                    return config;
                }
            }
            catch
            {
                // Fall back to new creation on corrupt config
            }
        }

        var newConfig = new AgentConfig
        {
            DeviceId = CryptoService.GenerateDeviceId(),
            DeviceName = Environment.MachineName,
            Password = CryptoService.GenerateRandomPassword(8),
            ListenPort = 52100,
            SignalingServerUrl = "http://localhost:52150",
            EnableLanDiscovery = true,
            FpsLimit = 25,
            JpegQuality = 75
        };

        newConfig.Save(path);
        return newConfig;
    }

    public void Save(string? configPath = null)
    {
        try
        {
            string path = configPath ?? GetDefaultConfigPath();
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Ignore failures in restricted environments
        }
    }

    public static string GetDefaultConfigPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrEmpty(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
        return Path.Combine(appData, "NexusRemote", "agent_config.json");
    }
}
