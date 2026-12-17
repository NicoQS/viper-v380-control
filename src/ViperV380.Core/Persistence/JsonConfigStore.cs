using System.Text.Json;
using System.Text.Json.Serialization;
using ViperV380.Core.Abstractions;
using ViperV380.Core.Models;

namespace ViperV380.Core.Persistence;

public sealed class JsonConfigStore : IConfigStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ConfigFilePath { get; }

    public JsonConfigStore(string? configFilePath = null)
    {
        ConfigFilePath = string.IsNullOrWhiteSpace(configFilePath)
            ? GetDefaultConfigPath()
            : configFilePath;
    }

    public static string GetDefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ViperV380Control");

    public static string GetDefaultConfigPath() =>
        Path.Combine(GetDefaultDirectory(), "config.json");

    public AppConfig Load()
    {
        if (!File.Exists(ConfigFilePath))
        {
            var defaults = AppConfig.CreateDefault();
            Save(defaults);
            return defaults;
        }

        try
        {
            string json = File.ReadAllText(ConfigFilePath);
            var loaded = JsonSerializer.Deserialize<AppConfig>(json, SerializerOptions);
            if (loaded is null)
            {
                return RecoverFromCorruptFile();
            }

            loaded.Normalize();
            if (loaded.SchemaVersion < AppConfig.CurrentSchemaVersion)
            {
                if (!loaded.Profiles.Any(p => string.Equals(p.Name, "CS2", StringComparison.OrdinalIgnoreCase)))
                {
                    loaded.Profiles.Add(HeadsetProfile.CreateCs2Competitive("CS2"));
                }

                loaded.SchemaVersion = AppConfig.CurrentSchemaVersion;
                Save(loaded);
            }

            return loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return RecoverFromCorruptFile();
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Normalize();

        string? directory = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{ConfigFilePath}.{Guid.NewGuid():N}.tmp";
        string json = JsonSerializer.Serialize(config, SerializerOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigFilePath, overwrite: true);
    }

    public string ExportProfileJson(HeadsetProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Normalize();
        return JsonSerializer.Serialize(profile, SerializerOptions);
    }

    public HeadsetProfile ImportProfileJson(string json)
    {
        var profile = JsonSerializer.Deserialize<HeadsetProfile>(json, SerializerOptions)
            ?? throw new InvalidDataException("Profile JSON is empty or invalid.");
        profile.Normalize();
        return profile;
    }

    private AppConfig RecoverFromCorruptFile()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string backupPath = $"{ConfigFilePath}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}";
                File.Move(ConfigFilePath, backupPath, overwrite: true);
            }
        }
        catch
        {
            // Ignore secondary backup IO failure and still return safe defaults.
        }

        var defaults = AppConfig.CreateDefault();
        Save(defaults);
        return defaults;
    }
}

public static class ProfileManager
{
    public static HeadsetProfile CreateOrClone(AppConfig config, string requestedName, bool cloneActive)
    {
        config.Normalize();
        string uniqueName = MakeUniqueName(config, requestedName);
        var created = cloneActive
            ? config.GetActiveProfile().DeepClone(uniqueName)
            : HeadsetProfile.CreateDefault(uniqueName);

        config.Profiles.Add(created);
        config.ActiveProfileName = created.Name;
        return created;
    }

    public static bool Rename(AppConfig config, string currentName, string newName)
    {
        config.Normalize();
        string trimmed = newName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        var target = config.Profiles.FirstOrDefault(p =>
            string.Equals(p.Name, currentName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return false;
        }

        bool duplicate = config.Profiles.Any(p =>
            !ReferenceEquals(p, target) &&
            string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            return false;
        }

        bool wasActive = string.Equals(config.ActiveProfileName, target.Name, StringComparison.OrdinalIgnoreCase);
        target.Name = trimmed;
        if (wasActive)
        {
            config.ActiveProfileName = target.Name;
        }

        return true;
    }

    public static bool Delete(AppConfig config, string profileName)
    {
        config.Normalize();
        if (config.Profiles.Count <= 1)
        {
            return false;
        }

        int index = config.Profiles.FindIndex(p =>
            string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        config.Profiles.RemoveAt(index);
        if (string.Equals(config.ActiveProfileName, profileName, StringComparison.OrdinalIgnoreCase))
        {
            config.ActiveProfileName = config.Profiles[0].Name;
        }

        return true;
    }

    public static HeadsetProfile ResetActiveToFactory(AppConfig config)
    {
        config.Normalize();
        var active = config.GetActiveProfile();
        int idx = config.Profiles.IndexOf(active);
        var fresh = string.Equals(active.Name, "CS2", StringComparison.OrdinalIgnoreCase)
            ? HeadsetProfile.CreateCs2Competitive(active.Name)
            : HeadsetProfile.CreateDefault(active.Name);
        config.Profiles[idx] = fresh;
        return fresh;
    }

    private static string MakeUniqueName(AppConfig config, string baseName)
    {
        string clean = string.IsNullOrWhiteSpace(baseName) ? "Profile" : baseName.Trim();
        if (!config.Profiles.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)))
        {
            return clean;
        }

        for (int i = 2; i < 1000; i++)
        {
            string candidate = $"{clean} ({i})";
            if (!config.Profiles.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return $"{clean} ({Guid.NewGuid().ToString("N")[..4]})";
    }
}
