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

    [Fact]
    public void UpdateEqualizer_NotifiesStateChangedAndLogsHardwareFailure()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort { FailNextRenderWrite = true };
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        int stateChangedCount = 0;
        coord.StateChanged += () => stateChangedCount++;

        coord.UpdateEqualizer(false, coord.ActiveProfile.Equalizer.BandsDb, "Plano");

        Assert.True(stateChangedCount > 0);
        Assert.Contains(coord.GetActivityLog(), entry => entry.Contains("EQ", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UpdateSpeakerMute_NotifiesStateChanged()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        int stateChangedCount = 0;
        coord.StateChanged += () => stateChangedCount++;

        coord.UpdateSpeakerVolume(78, 78, 78, linkChannels: true, muted: true);

        Assert.True(stateChangedCount > 0);
        Assert.True(coord.ActiveProfile.Speaker.Muted);
    }

    [Fact]
    public void UpdateEqualizerBand_SetsSpanishCustomPresetName()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        coord.UpdateEqualizerBand(0, 4);

        Assert.Equal("Personalizado", coord.ActiveProfile.Equalizer.PresetName);
    }

    [Fact]
    public void ExternalSpeakerVolumeAndMuteChange_UpdatesProfileNotifiesStateAndPersists()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        int stateChanged = 0;
        coord.StateChanged += () => stateChanged++;

        // Simulate Windows taskbar / headset wheel changing speaker volume to 42% and muting
        audio.SimulateExternalVolume(new ExternalAudioStateChange(AudioFlowKind.Render, 42, 42, 42, Muted: true));

        Assert.True(stateChanged > 0);
        Assert.Equal(42, coord.ActiveProfile.Speaker.MasterVolume);
        Assert.True(coord.ActiveProfile.Speaker.LinkChannels);
        Assert.True(coord.ActiveProfile.Speaker.Muted);
        Assert.Equal(0, audio.SetSpeakerVolumeCalls); // Must NOT echo write back to Core Audio

        // Simulate unbalanced L/R change from Windows Sound Control Panel
        audio.SimulateExternalVolume(new ExternalAudioStateChange(AudioFlowKind.Render, 60, 40, 80, Muted: false));
        Assert.False(coord.ActiveProfile.Speaker.LinkChannels);
        Assert.Equal(40, coord.ActiveProfile.Speaker.LeftVolume);
        Assert.Equal(80, coord.ActiveProfile.Speaker.RightVolume);
        Assert.Equal(60, coord.ActiveProfile.Speaker.MasterVolume);
        Assert.False(coord.ActiveProfile.Speaker.Muted);

        coord.SaveNow();
        var reloaded = store.Load().GetActiveProfile();
        Assert.Equal(40, reloaded.Speaker.LeftVolume);
        Assert.Equal(80, reloaded.Speaker.RightVolume);
    }

    [Fact]
    public void ExternalMicMuteChange_UpdatesProfileAndSyncsHidLedWithoutEcho()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();
        int ledsBefore = hid.ApplyLightingCalls;

        audio.SimulateExternalVolume(new ExternalAudioStateChange(AudioFlowKind.Capture, 70, 70, 70, Muted: true));

        Assert.True(coord.ActiveProfile.Microphone.Muted);
        Assert.Equal(70, coord.ActiveProfile.Microphone.Volume);
        Assert.Equal(ledsBefore + 1, hid.ApplyLightingCalls);
        Assert.False(hid.LastStatusFlags.MicUnmuted);
        Assert.Equal(0, audio.SetMicVolumeCalls); // Must NOT echo back
    }

    [Fact]
    public void UpdateXearRender_UsesBatchedRenderWrites()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        coord.UpdateXearRender(x => x.DynamicBassLevel = 8);

        Assert.Equal(1, audio.RenderBatchCalls);
        Assert.Equal(0, audio.SingleRenderWriteCalls);
        Assert.Equal(8u, audio.RenderWrites[XearPropertyKeys.DynamicBassLevel]);
    }

    [Fact]
    public void RestartWindowsAudioElevated_InvalidatesCacheReappliesProfileAndRestartsMonitoring()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();
        int applyBefore = audio.ApplyProfileCalls;
        int monitorBefore = audio.StartMonitoringCalls;

        var res = coord.RestartWindowsAudioElevated(@"C:\Tools\ViperV380Control.exe");

        Assert.True(res.Success);
        Assert.True(audio.InvalidateCacheCalls >= 1);
        Assert.Equal(applyBefore + 1, audio.ApplyProfileCalls);
        Assert.True(audio.StartMonitoringCalls > monitorBefore);
    }

    [Fact]
    public async Task ConcurrentProfileMutationsHardwareButtonsAndSaves_DoNotThrow()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        var t1 = Task.Run(() =>
        {
            for (int i = 0; i < 40; i++)
            {
                hid.SimulateButton(HardwareButtonAction.MicMuteToggle);
                audio.SimulateExternalVolume(new ExternalAudioStateChange(AudioFlowKind.Render, (i * 2) % 101, (i * 2) % 101, (i * 2) % 101, i % 2 == 0));
            }
        });

        var t2 = Task.Run(() =>
        {
            for (int i = 0; i < 20; i++)
            {
                coord.SwitchProfile(i % 2 == 0 ? "CS2" : "Default");
                _ = coord.GetActiveProfileSnapshot();
                _ = coord.GetProfileNames();
                coord.SaveNow();
            }
        });

        await Task.WhenAll(t1, t2);
        Assert.NotNull(store.Load().GetActiveProfile());
    }

    [Fact]
    public void SetLanguage_PersistsAndUpdatesActiveLanguage()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        Assert.Equal("es", coord.Language);

        int stateChanged = 0;
        coord.StateChanged += () => stateChanged++;

        coord.SetLanguage("en");
        Assert.Equal("en", coord.Language);
        Assert.True(stateChanged > 0);
        Assert.Equal("en", store.Load().Language);

        // Restore Spanish default for clean static state across test suite
        coord.SetLanguage("es");
        Assert.Equal("es", coord.Language);
    }

    [Fact]
    public void SetMicMonitorEnabled_TogglesLiveMonitorAndStopsOnDispose()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        Assert.False(coord.IsMicMonitorActive);
        var onRes = coord.SetMicMonitorEnabled(true);
        Assert.True(onRes.Success);
        Assert.True(coord.IsMicMonitorActive);

        coord.Dispose();
        Assert.False(audio.IsMicMonitorActive);
    }

    [Fact]
    public void HidDisconnect_KeepsCoreAudioMonitoringActiveAfterCacheInvalidation()
    {
        var store = new JsonConfigStore(Path.Combine(_tempDir, "config.json"));
        var audio = new FakeAudioDspPort();
        var hid = new FakeHidLightingPort();
        var sys = new FakeSystemIntegrationPort();

        using var coord = new HeadsetCoordinator(store, audio, hid, sys);
        coord.InitializeAndApply();

        int monitorCallsBefore = audio.StartMonitoringCalls;
        int invalidateBefore = audio.InvalidateCacheCalls;

        // Simulate transient HID failure or USB HID disconnect while audio monitoring must remain alive
        hid.SimulateConnectionChange(false);

        Assert.Equal(invalidateBefore + 1, audio.InvalidateCacheCalls);
        Assert.Equal(monitorCallsBefore + 1, audio.StartMonitoringCalls);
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
        public int SetSpeakerVolumeCalls { get; private set; }
        public int SetMicVolumeCalls { get; private set; }
        public int SingleRenderWriteCalls { get; private set; }
        public int RenderBatchCalls { get; private set; }
        public int CaptureBatchCalls { get; private set; }
        public int StartMonitoringCalls { get; private set; }
        public int InvalidateCacheCalls { get; private set; }
        public bool FailNextRenderWrite { get; set; }
        public bool? LastSurround71 { get; private set; }
        public bool? LastMicMuted { get; private set; }
        public Dictionary<AudioPropertyKey, uint> RenderWrites { get; } = [];
        public Dictionary<AudioPropertyKey, uint> CaptureWrites { get; } = [];

        public event Action<ExternalAudioStateChange>? ExternalVolumeChanged;
        public event Action? EndpointsChanged;
        public event Action<bool>? MicMonitorStateChanged;

        public bool IsMicMonitorActive { get; private set; }

        public HardwareOperationResult SetMicMonitorEnabled(bool enabled)
        {
            IsMicMonitorActive = enabled;
            return new(true, "OK");
        }

        public void SimulateMicMonitorStopped()
        {
            IsMicMonitorActive = false;
            MicMonitorStateChanged?.Invoke(false);
        }

        public void StartMonitoring() => StartMonitoringCalls++;
        public void StopMonitoring() { }
        public void InvalidateEndpointCache() => InvalidateCacheCalls++;
        public void SimulateExternalVolume(ExternalAudioStateChange change) => ExternalVolumeChanged?.Invoke(change);
        public void SimulateEndpointsChanged() => EndpointsChanged?.Invoke();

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

        public HardwareOperationResult SetSpeakerVolume(int l, int r, bool m) { SetSpeakerVolumeCalls++; return new(true, "OK"); }
        public HardwareOperationResult SetMicrophoneVolume(int p, bool m) { SetMicVolumeCalls++; LastMicMuted = m; return new(true, "OK"); }
        public HardwareOperationResult SetSidetone(bool e, int v) => new(true, "OK");
        public HardwareOperationResult SetVirtualSurround71(bool e) { LastSurround71 = e; return new(true, "OK"); }
        public bool? GetVirtualSurround71() => LastSurround71;
        public HardwareOperationResult SetRenderProperty(AudioPropertyKey k, uint v)
        {
            SingleRenderWriteCalls++;
            if (FailNextRenderWrite)
            {
                FailNextRenderWrite = false;
                return new(false, "Simulated COM write failure");
            }
            RenderWrites[k] = v;
            return new(true, "OK");
        }

        public HardwareOperationResult SetRenderProperties(IReadOnlyList<XearPropertyWrite> writes)
        {
            RenderBatchCalls++;
            if (FailNextRenderWrite)
            {
                FailNextRenderWrite = false;
                return new(false, "Simulated COM batch write failure");
            }
            foreach (var w in writes)
            {
                RenderWrites[w.Key] = w.Value;
            }
            return new(true, "OK");
        }

        public HardwareOperationResult SetCaptureProperty(AudioPropertyKey k, uint v) { CaptureWrites[k] = v; return new(true, "OK"); }
        public HardwareOperationResult SetCaptureProperties(IReadOnlyList<XearPropertyWrite> writes)
        {
            CaptureBatchCalls++;
            foreach (var w in writes)
            {
                CaptureWrites[w.Key] = w.Value;
            }
            return new(true, "OK");
        }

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
        public event Action<string>? DiagnosticMessage;

        public void SimulateDiagnostic(string msg) => DiagnosticMessage?.Invoke(msg);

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
