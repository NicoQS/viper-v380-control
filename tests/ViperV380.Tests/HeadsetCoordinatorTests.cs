using ViperV380.Core.Abstractions;
using ViperV380.Core.Diagnostics;
using ViperV380.Core.Models;
using ViperV380.Core.Persistence;
using ViperV380.Core.Protocols;
using ViperV380.Core.Services;
using Xunit;

namespace ViperV380.Tests;

public sealed class HeadsetCoordinatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"viper-coord-{Guid.NewGuid():N}");

    [Fact]
    public void HardwareButtonPress_TogglesStatePersistsAndSyncsAudioAndLed()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        Assert.False(coord.ActiveProfile.Speaker.VirtualSurround71);
        Assert.False(coord.ActiveProfile.Microphone.Muted);
        Assert.True(coord.ActiveProfile.Microphone.EncEnabled);

        hid.SimulateButton(HardwareButtonAction.Surround71Toggle);
        Assert.True(coord.ActiveProfile.Speaker.VirtualSurround71);
        Assert.Equal(true, audio.LastSurround71);
        Assert.True(hid.LastStatusFlags.Surround71);

        hid.SimulateButton(HardwareButtonAction.MicMuteToggle);
        Assert.True(coord.ActiveProfile.Microphone.Muted);
        Assert.Equal(true, audio.LastMicMuted);
        Assert.False(hid.LastStatusFlags.MicUnmuted);

        hid.SimulateButton(HardwareButtonAction.EncToggle);
        Assert.False(coord.ActiveProfile.Microphone.EncEnabled);
        Assert.Equal(0u, audio.CaptureWrites[XearPropertyKeys.EncEnable]);

        // Reload from disk to prove hardware button toggles persisted immediately
        var reloaded = store.Load().GetActiveProfile();
        Assert.True(reloaded.Speaker.VirtualSurround71);
        Assert.True(reloaded.Microphone.Muted);
        Assert.False(reloaded.Microphone.EncEnabled);
    }

    [Fact]
    public void HotPlugReconnect_ReappliesSavedProfileAutomatically()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();
        int initialApplyCount = audio.ApplyProfileCalls;
        int initialLedCalls = hid.ApplyLightingCalls;

        hid.SimulateConnectionChange(false);
        hid.SimulateConnectionChange(true);

        Assert.Equal(initialApplyCount + 1, audio.ApplyProfileCalls);
        Assert.Equal(initialLedCalls + 1, hid.ApplyLightingCalls);
    }

    [Fact]
    public void InitializeAndApply_AppliesProfileExactlyOnceEvenWhenTryConnectFiresConnectionChanged()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort { FireConnectionEventOnFirstConnect = true };
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        Assert.Equal(1, audio.ApplyProfileCalls);
        Assert.Equal(1, hid.ApplyLightingCalls);
    }

    [Fact]
    public void ApplyVoicePreset_PushesCalibratedCaptureParametersAndPersists()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        var mordekaiser = VoiceEffectPresets.All.First(p => p.Name == "Mordekaiser");
        coord.ApplyVoicePreset(mordekaiser);

        Assert.True(coord.ActiveProfile.Microphone.MagicVoiceEnabled);
        Assert.Equal(MagicVoiceMode.Monster, coord.ActiveProfile.Microphone.MagicVoiceMode);
        Assert.True(coord.ActiveProfile.Microphone.MicEchoEnabled);
        Assert.Equal(7, coord.ActiveProfile.Microphone.MicEchoLevelDb);
        Assert.Equal(10, coord.ActiveProfile.Microphone.EncStrengthDb);
        Assert.Equal(90, coord.ActiveProfile.Microphone.Volume);
        Assert.Equal(1u, audio.CaptureWrites[XearPropertyKeys.MagicVoiceEnable]);
        Assert.Equal(7u, audio.CaptureWrites[XearPropertyKeys.MicEchoLevel]);
        Assert.Equal(10u, audio.CaptureWrites[XearPropertyKeys.EncStrength]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeAudioDspPort : IAudioDspPort
    {
        public int ApplyProfileCalls { get; private set; }
        public bool? LastSurround71 { get; private set; }
        public bool? LastMicMuted { get; private set; }
        public Dictionary<AudioPropertyKey, uint> RenderWrites { get; } = [];
        public Dictionary<AudioPropertyKey, uint> CaptureWrites { get; } = [];

        public HeadsetConnectionSnapshot InspectConnection() => new(
            true, true, true,
            new AudioEndpointInfo("{0.0.0}.{11111111-1111-1111-1111-111111111111}", "Viper V380", true, XearPropertyKeys.DefaultViperV380FeatureMask),
            new AudioEndpointInfo("{0.0.1}.{22222222-2222-2222-2222-222222222222}", "Viper V380 Mic", true, XearPropertyKeys.DefaultViperV380FeatureMask),
            "hid://mock",
            XearDspCodec.DecodeFeatureMask(XearPropertyKeys.DefaultViperV380FeatureMask),
            CaptureApoRepairPlanner.Analyze([CaptureApoRepairPlanner.DefaultModeGuid]),
            false);

        public HardwareOperationResult ApplyProfile(HeadsetProfile profile)
        {
            ApplyProfileCalls++;
            LastSurround71 = profile.Speaker.VirtualSurround71;
            LastMicMuted = profile.Microphone.Muted;
            return new(true, "OK");
        }

        public HardwareOperationResult SetSpeakerVolume(int l, int r, bool m) => new(true, "OK");
        public HardwareOperationResult SetMicrophoneVolume(int p, bool m) { LastMicMuted = m; return new(true, "OK"); }
        public HardwareOperationResult SetSidetone(bool e, int v) => new(true, "OK");
        public HardwareOperationResult SetVirtualSurround71(bool e) { LastSurround71 = e; return new(true, "OK"); }
        public bool? GetVirtualSurround71() => LastSurround71;
        public HardwareOperationResult SetRenderProperty(AudioPropertyKey k, uint v) { RenderWrites[k] = v; return new(true, "OK"); }
        public HardwareOperationResult SetCaptureProperty(AudioPropertyKey k, uint v) { CaptureWrites[k] = v; return new(true, "OK"); }
        public uint? ReadRenderProperty(AudioPropertyKey k) => RenderWrites.TryGetValue(k, out uint v) ? v : null;
        public uint? ReadCaptureProperty(AudioPropertyKey k) => CaptureWrites.TryGetValue(k, out uint v) ? v : null;
        public PeakMeterSnapshot ReadPeakMeters() => default;
        public LiveProbeReport RunNonDestructiveProbe() => new(InspectConnection(), new Dictionary<string, string>(), new Dictionary<string, string>(), LastSurround71, true, "Mock OK");
        public void Dispose() { }
    }

    private sealed class FakeHidLightingPort : IHidLightingPort
    {
        public bool IsConnected { get; private set; } = true;
        public bool FireConnectionEventOnFirstConnect { get; set; }
        public string? DevicePath => "hid://mock";
        public int ApplyLightingCalls { get; private set; }
        public HardwareStatusFlags LastStatusFlags { get; private set; }

        public event Action<HardwareButtonAction>? ButtonPressed;
        public event Action<bool>? ConnectionChanged;

        public bool TryConnect()
        {
            if (FireConnectionEventOnFirstConnect)
            {
                FireConnectionEventOnFirstConnect = false;
                ConnectionChanged?.Invoke(true);
            }
            return IsConnected;
        }
        public void StartListening() { }
        public void StopListening() { }
        public HardwareOperationResult ApplyLighting(LightingSettings lighting, HardwareStatusFlags status)
        {
            ApplyLightingCalls++;
            LastStatusFlags = status;
            return new(true, "OK");
        }

        public void SimulateButton(HardwareButtonAction action) => ButtonPressed?.Invoke(action);
        public void SimulateConnectionChange(bool connected)
        {
            IsConnected = connected;
            ConnectionChanged?.Invoke(connected);
        }

        public void Dispose() { }
    }

    private sealed class FakeSystemIntegrationPort : ISystemIntegrationPort
    {
        public bool IsStartupEnabled() => false;
        public HardwareOperationResult SetStartupEnabled(bool e, string p) => new(true, "OK");
        public bool HasLegacyPatriotAutostart() => false;
        public HardwareOperationResult DisableLegacyPatriotAutostart() => new(true, "OK");
        public CaptureApoPlan InspectCaptureVoipModes(string? id) => CaptureApoRepairPlanner.Analyze([CaptureApoRepairPlanner.DefaultModeGuid]);
        public bool HasCaptureApoBackup() => false;
        public HardwareOperationResult LaunchElevatedCaptureApoRepair(string exe, bool restore) => new(true, "OK");
        public HardwareOperationResult ExecuteCaptureApoRepairElevated(bool restore, string? ep = null) => new(true, "OK");
        public HardwareOperationResult LaunchElevatedAudioServiceRestart(string exe) => new(true, "OK");
        public HardwareOperationResult ExecuteAudioServiceRestartElevated() => new(true, "OK");
    }
}
