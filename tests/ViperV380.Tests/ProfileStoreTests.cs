using ViperV380.Core.Models;
using ViperV380.Core.Persistence;
using Xunit;

namespace ViperV380.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"viper-v380-test-{Guid.NewGuid():N}");

    [Fact]
    public void SaveAndLoad_RoundTripsAllSettingsAtomically()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var config = AppConfig.CreateDefault();
        config.StartMinimized = true;
        var profile = config.GetActiveProfile();
        profile.Speaker.VirtualSurround71 = true;
        profile.Equalizer.Enabled = true;
        profile.Equalizer.BandsDb[2] = 7;
        profile.Equalizer.BandsDb[6] = -4;
        profile.Microphone.MagicVoiceEnabled = true;
        profile.Microphone.MagicVoiceMode = MagicVoiceMode.Monster;
        profile.Microphone.EncEnabled = true;
        profile.Microphone.EncStrengthDb = 19;
        profile.Lighting.Mode = LightingMode.Streaming;
        profile.Lighting.Red = 229;
        profile.Lighting.Green = 25;
        profile.Lighting.Blue = 55;
        profile.Lighting.Brightness = 8;
        profile.Lighting.Speed = 9;

        store.Save(config);
        var loaded = store.Load();

        var loadedProfile = loaded.GetActiveProfile();
        Assert.True(loaded.StartMinimized);
        Assert.True(loadedProfile.Speaker.VirtualSurround71);
        Assert.True(loadedProfile.Equalizer.Enabled);
        Assert.Equal(7, loadedProfile.Equalizer.BandsDb[2]);
        Assert.Equal(-4, loadedProfile.Equalizer.BandsDb[6]);
        Assert.True(loadedProfile.Microphone.MagicVoiceEnabled);
        Assert.Equal(MagicVoiceMode.Monster, loadedProfile.Microphone.MagicVoiceMode);
        Assert.Equal(19, loadedProfile.Microphone.EncStrengthDb);
        Assert.Equal(LightingMode.Streaming, loadedProfile.Lighting.Mode);
        Assert.Equal((229, 25, 55), (loadedProfile.Lighting.Red, loadedProfile.Lighting.Green, loadedProfile.Lighting.Blue));
        Assert.Equal(8, loadedProfile.Lighting.Brightness);
        Assert.Equal(9, loadedProfile.Lighting.Speed);
    }

    [Fact]
    public void Load_WhenJsonIsCorrupt_RecoversDefaultsAndPreservesCorruptBackup()
    {
        Directory.CreateDirectory(_tempDir);
        string path = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(path, "{ NOT VALID JSON !!!");

        var store = new JsonConfigStore(path);
        var loaded = store.Load();

        Assert.NotEmpty(loaded.Profiles);
        Assert.Single(Directory.GetFiles(_tempDir, "config.json.corrupt.*"));
    }

    [Fact]
    public void Load_WhenProfilesArrayContainsNull_RecoversWithoutThrowing()
    {
        Directory.CreateDirectory(_tempDir);
        string path = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(path, "{\"profiles\":[null]}");

        var store = new JsonConfigStore(path);
        var loaded = store.Load();

        Assert.NotEmpty(loaded.Profiles);
        Assert.All(loaded.Profiles, Assert.NotNull);
    }

    [Fact]
    public void ProfileManager_CrudOperations_NeverDeletesLastProfile()
    {
        var config = AppConfig.CreateDefault();
        int initialCount = config.Profiles.Count;
        var created = ProfileManager.CreateOrClone(config, "FPS Pro", cloneActive: true);
        Assert.Equal("FPS Pro", created.Name);
        Assert.Equal(initialCount + 1, config.Profiles.Count);

        ProfileManager.Rename(config, "FPS Pro", "Competitive");
        Assert.Equal("Competitive", config.ActiveProfileName);

        Assert.True(ProfileManager.Delete(config, "Competitive"));
        Assert.Equal(initialCount, config.Profiles.Count);

        while (config.Profiles.Count > 1)
        {
            Assert.True(ProfileManager.Delete(config, config.Profiles[^1].Name));
        }

        // Last remaining profile cannot be deleted
        Assert.False(ProfileManager.Delete(config, config.Profiles[0].Name));
        Assert.Single(config.Profiles);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
