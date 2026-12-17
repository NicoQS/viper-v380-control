using ViperV380.Core.Models;
using ViperV380.Core.Persistence;
using ViperV380.Core.Protocols;
using Xunit;

namespace ViperV380.Tests;

public sealed class ProfilesAndVoicePresetsTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"viper-v2-test-{Guid.NewGuid():N}");

    [Fact]
    public void CreateDefaultConfig_IncludesDefaultAndCs2CompetitiveProfiles()
    {
        var config = AppConfig.CreateDefault();

        Assert.Equal("Default", config.ActiveProfileName);
        Assert.Equal(2, config.Profiles.Count);
        Assert.Contains(config.Profiles, p => p.Name == "Default");
        Assert.Contains(config.Profiles, p => p.Name == "CS2");

        var cs2 = config.Profiles.First(p => p.Name == "CS2");
        // CS2 uses native Source 2 stereo HRTF: keep virtual 7.1, Surround Max, and Dynamic Bass OFF
        Assert.False(cs2.Speaker.VirtualSurround71);
        Assert.False(cs2.XearRender.SurroundMaxEnabled);
        Assert.False(cs2.XearRender.DynamicBassEnabled);
        Assert.True(cs2.Equalizer.Enabled);
        Assert.True(cs2.Equalizer.BandsDb[0] < 0); // Sub-bass rumble cut
        Assert.True(cs2.Equalizer.BandsDb[6] >= 5); // 2 kHz footsteps boosted
        Assert.True(cs2.Equalizer.BandsDb[7] >= 6); // 4 kHz footsteps/reloads boosted
        Assert.True(cs2.XearRender.AudioBrilliantEnabled);
        Assert.True(cs2.XearRender.VoiceClarityEnabled);
        Assert.True(cs2.Microphone.EncEnabled);
        Assert.Equal(16, cs2.Microphone.EncStrengthDb);
        Assert.False(cs2.Microphone.MagicVoiceEnabled);
    }

    [Fact]
    public void Load_UpgradesSchemaV1Config_AddsCs2WithoutOverwritingUserDefault()
    {
        Directory.CreateDirectory(_tempDir);
        string path = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(path, """
        {
          "schemaVersion": 1,
          "activeProfileName": "Default",
          "profiles": [
            {
              "name": "Default",
              "speaker": { "masterVolume": 63, "leftVolume": 63, "rightVolume": 63, "linkChannels": true, "muted": false, "virtualSurround71": true }
            }
          ]
        }
        """);

        var store = new JsonConfigStore(path);
        var loaded = store.Load();

        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Contains(loaded.Profiles, p => p.Name == "CS2");
        var userDefault = loaded.Profiles.First(p => p.Name == "Default");
        Assert.Equal(63, userDefault.Speaker.MasterVolume);
        Assert.True(userDefault.Speaker.VirtualSurround71);
    }

    [Fact]
    public void VoiceEffectPresets_AllHaveValidModesAndClampedEchoDepth()
    {
        Assert.True(VoiceEffectPresets.All.Count >= 10);
        foreach (var preset in VoiceEffectPresets.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Name));
            Assert.False(string.IsNullOrWhiteSpace(preset.LatamProfileNote));
            Assert.InRange((int)preset.MagicMode, 0, 3);
            Assert.InRange(preset.EchoLevelDb, -12, 12);
            Assert.InRange(preset.EncStrengthDb, 8, 20);
            Assert.InRange(preset.MicVolume, 0, 100);
        }
    }

    [Theory]
    [InlineData("Flat", "Plano")]
    [InlineData("Custom", "Personalizado")]
    [InlineData("", "Personalizado")]
    public void EqualizerSettings_Normalize_MapsLegacyEnglishNamesToSpanish(string input, string expected)
    {
        var eq = new EqualizerSettings { PresetName = input };
        eq.Normalize();
        Assert.Equal(expected, eq.PresetName);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
