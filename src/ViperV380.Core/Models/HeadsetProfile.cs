using System.Text.Json;
using ViperV380.Core.Localization;

namespace ViperV380.Core.Models;

public enum LightingMode
{
    Constant = 0,
    Streaming = 1,
    Breathing = 2,
    Neon = 3,
    Rhythm = 4
}

public enum MagicVoiceMode
{
    Monster = 0,
    Cartoon = 1,
    Male = 2,
    Female = 3
}

public enum SurroundRoomSize
{
    Small = 0,
    Medium = 1,
    Large = 2
}

public enum SurroundMaxMode
{
    MusicGaming = 0,
    Movie = 1
}

public enum SmartVolumeMode
{
    Music = 0,
    Speech = 1
}

public enum DynamicBassMode
{
    Headphone = 0,
    Speaker = 1
}

public sealed class SpeakerSettings
{
    public int MasterVolume { get; set; } = 75;
    public int LeftVolume { get; set; } = 75;
    public int RightVolume { get; set; } = 75;
    public bool LinkChannels { get; set; } = true;
    public bool Muted { get; set; }
    public bool VirtualSurround71 { get; set; }

    public void Normalize()
    {
        MasterVolume = Math.Clamp(MasterVolume, 0, 100);
        LeftVolume = Math.Clamp(LeftVolume, 0, 100);
        RightVolume = Math.Clamp(RightVolume, 0, 100);
        if (LinkChannels)
        {
            LeftVolume = MasterVolume;
            RightVolume = MasterVolume;
        }
    }
}

public sealed class EqualizerSettings
{
    public const int BandCount = 10;
    public const int MinDb = -20;
    public const int MaxDb = 20;

    public static readonly string[] BandLabels =
        ["30 Hz", "60 Hz", "120 Hz", "250 Hz", "500 Hz", "1 kHz", "2 kHz", "4 kHz", "8 kHz", "16 kHz"];

    public bool Enabled { get; set; }
    public string PresetName { get; set; } = "Plano";
    public int[] BandsDb { get; set; } = new int[BandCount];

    public void Normalize()
    {
        if (BandsDb is null || BandsDb.Length != BandCount)
        {
            var fixedBands = new int[BandCount];
            if (BandsDb is not null)
            {
                Array.Copy(BandsDb, fixedBands, Math.Min(BandsDb.Length, BandCount));
            }
            BandsDb = fixedBands;
        }

        for (int i = 0; i < BandCount; i++)
        {
            BandsDb[i] = Math.Clamp(BandsDb[i], MinDb, MaxDb);
        }

        if (string.IsNullOrWhiteSpace(PresetName) ||
            string.Equals(PresetName.Trim(), "Custom", StringComparison.OrdinalIgnoreCase))
        {
            PresetName = "Personalizado";
        }
        else if (string.Equals(PresetName.Trim(), "Flat", StringComparison.OrdinalIgnoreCase))
        {
            PresetName = "Plano";
        }
    }
}

public sealed class XearRenderSettings
{
    public bool VoiceClarityEnabled { get; set; }
    public int VoiceClarityLevel { get; set; } = 3;
    public int VoiceClarityNoiseSuppressionDb { get; set; } = 10;

    public bool SurroundMaxEnabled { get; set; }
    public SurroundRoomSize SurroundMaxRoomSize { get; set; } = SurroundRoomSize.Medium;
    public SurroundMaxMode SurroundMaxMode { get; set; } = SurroundMaxMode.MusicGaming;

    public bool DynamicBassEnabled { get; set; }
    public DynamicBassMode DynamicBassMode { get; set; } = DynamicBassMode.Headphone;
    public int DynamicBassLevel { get; set; } = 5;
    public int DynamicBassCutoffHz { get; set; } = 150;

    public bool AudioBrilliantEnabled { get; set; }
    public int AudioBrilliantLevel { get; set; } = 3;

    public bool SmartVolumeEnabled { get; set; }
    public int SmartVolumeLevel { get; set; } = 50;
    public SmartVolumeMode SmartVolumeMode { get; set; } = SmartVolumeMode.Music;

    public void Normalize()
    {
        VoiceClarityLevel = Math.Clamp(VoiceClarityLevel, 0, 6);
        VoiceClarityNoiseSuppressionDb = Math.Clamp(VoiceClarityNoiseSuppressionDb, 0, 20);
        DynamicBassLevel = Math.Clamp(DynamicBassLevel, 0, 10);
        int clampedCutoff = Math.Clamp(DynamicBassCutoffHz, 100, 400);
        DynamicBassCutoffHz = (int)(Math.Round(clampedCutoff / 50.0) * 50);
        AudioBrilliantLevel = Math.Clamp(AudioBrilliantLevel, 0, 6);
        SmartVolumeLevel = Math.Clamp(SmartVolumeLevel, 0, 100);
    }
}

public sealed class MicrophoneSettings
{
    public int Volume { get; set; } = 85;
    public bool Muted { get; set; }
    public bool SidetoneEnabled { get; set; }
    public int SidetoneVolume { get; set; } = 40;

    public bool MagicVoiceEnabled { get; set; }
    public MagicVoiceMode MagicVoiceMode { get; set; } = MagicVoiceMode.Monster;

    public bool EncEnabled { get; set; } = true;
    public int EncStrengthDb { get; set; } = 14;
    public bool EncSelfCalibration { get; set; }

    public bool MicEchoEnabled { get; set; }
    public int MicEchoLevelDb { get; set; } = -6;

    public void Normalize()
    {
        Volume = Math.Clamp(Volume, 0, 100);
        SidetoneVolume = Math.Clamp(SidetoneVolume, 0, 100);
        EncStrengthDb = Math.Clamp(EncStrengthDb, 8, 20);
        MicEchoLevelDb = Math.Clamp(MicEchoLevelDb, -12, 12);
    }
}

public sealed class LightingSettings
{
    public bool Enabled { get; set; } = true;
    public LightingMode Mode { get; set; } = LightingMode.Constant;
    public byte Red { get; set; } = 229;
    public byte Green { get; set; } = 25;
    public byte Blue { get; set; } = 55;
    public int Brightness { get; set; } = 8;
    public int Speed { get; set; } = 5;

    public void Normalize()
    {
        Brightness = Math.Clamp(Brightness, 0, 10);
        Speed = Math.Clamp(Speed, 0, 10);
    }
}

public sealed class HeadsetProfile
{
    public string Name { get; set; } = "Default";
    public SpeakerSettings Speaker { get; set; } = new();
    public EqualizerSettings Equalizer { get; set; } = new();
    public XearRenderSettings XearRender { get; set; } = new();
    public MicrophoneSettings Microphone { get; set; } = new();
    public LightingSettings Lighting { get; set; } = new();

    public static HeadsetProfile CreateDefault(string name = "Default")
    {
        var profile = new HeadsetProfile
        {
            Name = name,
            Speaker = new SpeakerSettings
            {
                MasterVolume = 78,
                LeftVolume = 78,
                RightVolume = 78,
                LinkChannels = true,
                Muted = false,
                VirtualSurround71 = false
            },
            Equalizer = new EqualizerSettings
            {
                Enabled = true,
                PresetName = "Música y Uso Diario",
                BandsDb = [3, 2, 1, 0, -1, 0, 2, 3, 4, 3]
            },
            XearRender = new XearRenderSettings
            {
                DynamicBassEnabled = true,
                DynamicBassMode = DynamicBassMode.Headphone,
                DynamicBassLevel = 4,
                DynamicBassCutoffHz = 150,
                AudioBrilliantEnabled = true,
                AudioBrilliantLevel = 2,
                SurroundMaxEnabled = false,
                SurroundMaxRoomSize = SurroundRoomSize.Medium,
                SurroundMaxMode = SurroundMaxMode.MusicGaming,
                SmartVolumeEnabled = false,
                SmartVolumeLevel = 45,
                SmartVolumeMode = SmartVolumeMode.Music,
                VoiceClarityEnabled = false,
                VoiceClarityLevel = 3,
                VoiceClarityNoiseSuppressionDb = 10
            },
            Microphone = new MicrophoneSettings
            {
                Volume = 85,
                Muted = false,
                SidetoneEnabled = false,
                SidetoneVolume = 35,
                MagicVoiceEnabled = false,
                MagicVoiceMode = MagicVoiceMode.Monster,
                EncEnabled = true,
                EncStrengthDb = 14,
                EncSelfCalibration = false,
                MicEchoEnabled = false,
                MicEchoLevelDb = -6
            },
            Lighting = new LightingSettings
            {
                Enabled = true,
                Mode = LightingMode.Constant,
                Red = 229,
                Green = 25,
                Blue = 55,
                Brightness = 8,
                Speed = 5
            }
        };
        profile.Normalize();
        return profile;
    }

    public static HeadsetProfile CreateCs2Competitive(string name = "CS2")
    {
        // Tuned specifically for Counter-Strike 2 on Viper V380 53mm drivers:
        // - Keep 7.1 Virtual Surround, Surround Max, and Dynamic Bass OFF so Source 2 native HRTF stays razor-sharp
        // - Cut 30-250 Hz explosion/smoke boominess; boost 1-8 kHz footsteps, reloads, scope clicks, and callouts
        // - Audio Brilliant + Voice Clarity sharpen micro-cues and team comms; ENC 16 dB blocks keyboard clicks
        var profile = new HeadsetProfile
        {
            Name = name,
            Speaker = new SpeakerSettings
            {
                MasterVolume = 82,
                LeftVolume = 82,
                RightVolume = 82,
                LinkChannels = true,
                Muted = false,
                VirtualSurround71 = false
            },
            Equalizer = new EqualizerSettings
            {
                Enabled = true,
                PresetName = "CS2 Competitivo",
                BandsDb = [-6, -5, -3, -1, 1, 3, 6, 7, 5, 2]
            },
            XearRender = new XearRenderSettings
            {
                DynamicBassEnabled = false,
                DynamicBassMode = DynamicBassMode.Headphone,
                DynamicBassLevel = 0,
                DynamicBassCutoffHz = 150,
                SurroundMaxEnabled = false,
                SurroundMaxRoomSize = SurroundRoomSize.Small,
                SurroundMaxMode = SurroundMaxMode.MusicGaming,
                AudioBrilliantEnabled = true,
                AudioBrilliantLevel = 3,
                SmartVolumeEnabled = false,
                SmartVolumeLevel = 35,
                SmartVolumeMode = SmartVolumeMode.Speech,
                VoiceClarityEnabled = true,
                VoiceClarityLevel = 3,
                VoiceClarityNoiseSuppressionDb = 8
            },
            Microphone = new MicrophoneSettings
            {
                Volume = 88,
                Muted = false,
                SidetoneEnabled = false,
                SidetoneVolume = 35,
                MagicVoiceEnabled = false,
                MagicVoiceMode = MagicVoiceMode.Monster,
                EncEnabled = true,
                EncStrengthDb = 16,
                EncSelfCalibration = false,
                MicEchoEnabled = false,
                MicEchoLevelDb = -6
            },
            Lighting = new LightingSettings
            {
                Enabled = true,
                Mode = LightingMode.Constant,
                Red = 255,
                Green = 176,
                Blue = 0,
                Brightness = 7,
                Speed = 5
            }
        };
        profile.Normalize();
        return profile;
    }

    public HeadsetProfile DeepClone(string? newName = null)
    {
        string json = JsonSerializer.Serialize(this);
        var clone = JsonSerializer.Deserialize<HeadsetProfile>(json) ?? CreateDefault();
        if (!string.IsNullOrWhiteSpace(newName))
        {
            clone.Name = newName.Trim();
        }
        clone.Normalize();
        return clone;
    }

    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Default" : Name.Trim();
        Speaker ??= new();
        Equalizer ??= new();
        XearRender ??= new();
        Microphone ??= new();
        Lighting ??= new();

        Speaker.Normalize();
        Equalizer.Normalize();
        XearRender.Normalize();
        Microphone.Normalize();
        Lighting.Normalize();
    }
}

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Language { get; set; } = "es";
    public string ActiveProfileName { get; set; } = "Default";
    public bool StartMinimized { get; set; } = true;
    public bool AutoApplyOnConnect { get; set; } = true;
    public bool SyncHardwareButtons { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public List<HeadsetProfile> Profiles { get; set; } = [];

    public static AppConfig CreateDefault()
    {
        var config = new AppConfig
        {
            SchemaVersion = CurrentSchemaVersion,
            ActiveProfileName = "Default",
            Profiles =
            [
                HeadsetProfile.CreateDefault("Default"),
                HeadsetProfile.CreateCs2Competitive("CS2")
            ]
        };
        return config;
    }

    public HeadsetProfile GetActiveProfile()
    {
        if (Profiles is not null && Profiles.Count > 0)
        {
            var found = Profiles.FirstOrDefault(p =>
                p is not null && string.Equals(p.Name, ActiveProfileName, StringComparison.OrdinalIgnoreCase));
            if (found is not null)
            {
                return found;
            }
        }

        Normalize();
        return Profiles!.First(p => string.Equals(p.Name, ActiveProfileName, StringComparison.OrdinalIgnoreCase));
    }

    public void Normalize()
    {
        Language = AppStrings.NormalizeLanguage(Language);
        Profiles ??= [];
        Profiles.RemoveAll(p => p is null);
        if (Profiles.Count == 0)
        {
            Profiles.Add(HeadsetProfile.CreateDefault("Default"));
        }

        foreach (var profile in Profiles)
        {
            profile.Normalize();
        }

        if (!Profiles.Any(p => string.Equals(p.Name, ActiveProfileName, StringComparison.OrdinalIgnoreCase)))
        {
            ActiveProfileName = Profiles[0].Name;
        }
    }
}
