using ViperV380.Core.Abstractions;
using ViperV380.Core.Models;
using ViperV380.Core.Persistence;
using ViperV380.Core.Protocols;

namespace ViperV380.Core.Services;

public sealed class HeadsetCoordinator : IDisposable
{
    private readonly object _lock = new();
    private readonly IConfigStore _configStore;
    private readonly IAudioDspPort _audio;
    private readonly IHidLightingPort _hid;
    private readonly ISystemIntegrationPort _system;
    private readonly List<string> _activityLog = [];
    private Timer? _saveDebounceTimer;
    private bool _initialized;
    private bool _dirty;
    private bool _disposed;

    public AppConfig Config { get; private set; }
    public HeadsetProfile ActiveProfile => Config.GetActiveProfile();
    public HeadsetConnectionSnapshot Connection { get; private set; }
    public string ConfigFilePath => _configStore.ConfigFilePath;

    public event Action? StateChanged;
    public event Action<string>? ActivityLogged;

    public HeadsetCoordinator(
        IConfigStore configStore,
        IAudioDspPort audio,
        IHidLightingPort hid,
        ISystemIntegrationPort system)
    {
        _configStore = configStore;
        _audio = audio;
        _hid = hid;
        _system = system;

        Config = _configStore.Load();
        Connection = BuildMergedConnectionSnapshot();

        _hid.ButtonPressed += OnHardwareButtonPressed;
        _hid.ConnectionChanged += OnHidConnectionChanged;
    }

    public IReadOnlyList<string> GetActivityLog()
    {
        lock (_lock)
        {
            return _activityLog.ToArray();
        }
    }

    public void InitializeAndApply()
    {
        _hid.TryConnect();
        _initialized = true;
        Connection = BuildMergedConnectionSnapshot();
        ApplyActiveProfileToHardware("Startup auto-apply");
        _hid.StartListening();
        NotifyStateChanged();
    }

    public HeadsetConnectionSnapshot RefreshConnection()
    {
        _hid.TryConnect();
        Connection = BuildMergedConnectionSnapshot();
        NotifyStateChanged();
        return Connection;
    }

    public HardwareOperationResult ApplyActiveProfileToHardware(string reason = "Profile applied")
    {
        HeadsetProfile profile;
        lock (_lock)
        {
            profile = ActiveProfile;
        }

        var audioRes = _audio.ApplyProfile(profile);
        var ledRes = _hid.ApplyLighting(profile.Lighting, HardwareStatusFlags.FromProfile(profile));

        Log($"{reason}: Audio={(audioRes.Success ? "OK" : audioRes.Message)} | LED={(ledRes.Success ? "OK" : ledRes.Message)}");
        return audioRes.Success && ledRes.Success
            ? new HardwareOperationResult(true, "Audio DSP and RGB LED applied.")
            : new HardwareOperationResult(audioRes.Success || ledRes.Success, $"{audioRes.Message} / {ledRes.Message}");
    }

    public void UpdateSpeakerVolume(int master, int left, int right, bool linkChannels, bool muted)
    {
        var spk = ActiveProfile.Speaker;
        spk.LinkChannels = linkChannels;
        spk.MasterVolume = Math.Clamp(master, 0, 100);
        spk.LeftVolume = linkChannels ? spk.MasterVolume : Math.Clamp(left, 0, 100);
        spk.RightVolume = linkChannels ? spk.MasterVolume : Math.Clamp(right, 0, 100);
        spk.Muted = muted;

        _audio.SetSpeakerVolume(spk.LeftVolume, spk.RightVolume, spk.Muted);
        ScheduleSave();
    }

    public void UpdateVirtualSurround71(bool enabled, bool syncLed = true)
    {
        ActiveProfile.Speaker.VirtualSurround71 = enabled;
        var res = _audio.SetVirtualSurround71(enabled);
        Log($"7.1 Virtual Surround -> {(enabled ? "ON" : "OFF")} ({res.Message})");
        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        NotifyStateChanged();
    }

    public void UpdateEqualizer(bool enabled, int[] bandsDb, string presetName)
    {
        var eq = ActiveProfile.Equalizer;
        eq.Enabled = enabled;
        eq.PresetName = presetName;
        Array.Copy(bandsDb, eq.BandsDb, Math.Min(bandsDb.Length, EqualizerSettings.BandCount));
        eq.Normalize();

        _audio.SetRenderProperty(XearPropertyKeys.DisableSysFx, 0u);
        _audio.SetRenderProperty(XearPropertyKeys.EqEnable, eq.Enabled ? 1u : 0u);
        for (int i = 0; i < EqualizerSettings.BandCount; i++)
        {
            _audio.SetRenderProperty(
                XearPropertyKeys.EqBand(i),
                XearDspCodec.EncodeSignedInt32(eq.BandsDb[i], EqualizerSettings.MinDb, EqualizerSettings.MaxDb));
        }

        ScheduleSave();
    }

    public void UpdateEqualizerBand(int index, int valueDb)
    {
        if (index is < 0 or >= EqualizerSettings.BandCount)
        {
            return;
        }

        var eq = ActiveProfile.Equalizer;
        eq.BandsDb[index] = Math.Clamp(valueDb, EqualizerSettings.MinDb, EqualizerSettings.MaxDb);
        eq.PresetName = "Custom";
        _audio.SetRenderProperty(
            XearPropertyKeys.EqBand(index),
            XearDspCodec.EncodeSignedInt32(eq.BandsDb[index], EqualizerSettings.MinDb, EqualizerSettings.MaxDb));
        ScheduleSave();
    }

    public void UpdateXearRender(Action<XearRenderSettings> mutate, bool syncLed = false)
    {
        mutate(ActiveProfile.XearRender);
        ActiveProfile.XearRender.Normalize();

        foreach (var write in XearDspCodec.BuildRenderPropertyBatch(ActiveProfile))
        {
            _audio.SetRenderProperty(write.Key, write.Value);
        }

        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        NotifyStateChanged();
    }

    public void UpdateMicrophoneVolume(int volume, bool muted, bool syncLed = true)
    {
        var mic = ActiveProfile.Microphone;
        mic.Volume = Math.Clamp(volume, 0, 100);
        mic.Muted = muted;

        _audio.SetMicrophoneVolume(mic.Volume, mic.Muted);
        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        NotifyStateChanged();
    }

    public void UpdateSidetone(bool enabled, int volume)
    {
        var mic = ActiveProfile.Microphone;
        mic.SidetoneEnabled = enabled;
        mic.SidetoneVolume = Math.Clamp(volume, 0, 100);
        _audio.SetSidetone(mic.SidetoneEnabled, mic.SidetoneVolume);
        ScheduleSave();
    }

    public void UpdateMicrophoneEffects(Action<MicrophoneSettings> mutate, bool syncLed = true)
    {
        mutate(ActiveProfile.Microphone);
        ActiveProfile.Microphone.Normalize();

        foreach (var write in XearDspCodec.BuildCapturePropertyBatch(ActiveProfile))
        {
            _audio.SetCaptureProperty(write.Key, write.Value);
        }

        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        NotifyStateChanged();
    }

    public void UpdateLighting(Action<LightingSettings> mutate)
    {
        mutate(ActiveProfile.Lighting);
        ActiveProfile.Lighting.Normalize();
        SyncLightingInternal();
        ScheduleSave();
        NotifyStateChanged();
    }

    public void SwitchProfile(string profileName)
    {
        var target = Config.Profiles.FirstOrDefault(p =>
            string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        Config.ActiveProfileName = target.Name;
        SaveNow();
        ApplyActiveProfileToHardware($"Switched to profile '{target.Name}'");
        NotifyStateChanged();
    }

    public HeadsetProfile CreateProfile(string name, bool cloneActive)
    {
        var created = ProfileManager.CreateOrClone(Config, name, cloneActive);
        SaveNow();
        ApplyActiveProfileToHardware($"Created profile '{created.Name}'");
        NotifyStateChanged();
        return created;
    }

    public bool RenameActiveProfile(string newName)
    {
        if (!ProfileManager.Rename(Config, ActiveProfile.Name, newName))
        {
            return false;
        }

        SaveNow();
        Log($"Renamed active profile to '{ActiveProfile.Name}'.");
        NotifyStateChanged();
        return true;
    }

    public bool DeleteActiveProfile()
    {
        string removed = ActiveProfile.Name;
        if (!ProfileManager.Delete(Config, removed))
        {
            return false;
        }

        SaveNow();
        ApplyActiveProfileToHardware($"Deleted '{removed}', active is now '{ActiveProfile.Name}'");
        NotifyStateChanged();
        return true;
    }

    public void ResetActiveProfile()
    {
        ProfileManager.ResetActiveToFactory(Config);
        SaveNow();
        ApplyActiveProfileToHardware($"Reset '{ActiveProfile.Name}' to factory defaults");
        NotifyStateChanged();
    }

    public void UpdateAppPreferences(Action<AppConfig> mutate)
    {
        mutate(Config);
        SaveNow();
        NotifyStateChanged();
    }

    public PeakMeterSnapshot ReadPeakMeters() => _audio.ReadPeakMeters();
    public LiveProbeReport RunLiveProbe()
    {
        var report = _audio.RunNonDestructiveProbe();
        Connection = report.Connection with { HidConnected = _hid.IsConnected, HidDevicePath = _hid.DevicePath };
        Log($"Live Probe: {report.Summary}");
        NotifyStateChanged();
        return report;
    }

    public bool IsStartupEnabled() => _system.IsStartupEnabled();
    public HardwareOperationResult SetStartupEnabled(bool enabled, string exePath)
    {
        var res = _system.SetStartupEnabled(enabled, exePath);
        Log($"Windows Startup -> {(enabled ? "ON" : "OFF")}: {res.Message}");
        return res;
    }

    public bool HasLegacyPatriotAutostart() => _system.HasLegacyPatriotAutostart();
    public HardwareOperationResult DisableLegacyPatriotAutostart()
    {
        var res = _system.DisableLegacyPatriotAutostart();
        Log($"Legacy Patriot Autostart: {res.Message}");
        NotifyStateChanged();
        return res;
    }

    public bool HasCaptureApoBackup() => _system.HasCaptureApoBackup();
    public HardwareOperationResult RunElevatedCaptureApoRepair(string exePath, bool restore)
    {
        var res = _system.LaunchElevatedCaptureApoRepair(exePath, restore);
        Connection = BuildMergedConnectionSnapshot();
        Log($"Capture APO {(restore ? "Restore" : "Repair")}: {res.Message}");
        NotifyStateChanged();
        return res;
    }

    public HardwareOperationResult RestartWindowsAudioElevated(string exePath)
    {
        var res = _system.LaunchElevatedAudioServiceRestart(exePath);
        Connection = BuildMergedConnectionSnapshot();
        Log($"Reinicio de Audio de Windows: {res.Message}");
        NotifyStateChanged();
        return res;
    }

    public void ApplyVoicePreset(VoiceEffectPreset preset)
    {
        var mic = ActiveProfile.Microphone;
        mic.MagicVoiceEnabled = preset.MagicEnabled;
        mic.MagicVoiceMode = preset.MagicMode;
        mic.MicEchoEnabled = preset.EchoEnabled;
        mic.MicEchoLevelDb = preset.EchoLevelDb;
        mic.EncEnabled = preset.EncEnabled;
        mic.EncStrengthDb = preset.EncStrengthDb;
        mic.Volume = preset.MicVolume;
        mic.Normalize();

        foreach (var write in XearDspCodec.BuildCapturePropertyBatch(ActiveProfile))
        {
            _audio.SetCaptureProperty(write.Key, write.Value);
        }

        _audio.SetMicrophoneVolume(mic.Volume, mic.Muted);
        SyncLightingInternal();
        SaveNow();
        Log($"Voz de LOL aplicada: {preset.Name} ({preset.Subtitle})");
        NotifyStateChanged();
    }

    public void SaveNow()
    {
        lock (_lock)
        {
            _saveDebounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _dirty = false;
            _configStore.Save(Config);
        }
    }

    private void ScheduleSave()
    {
        lock (_lock)
        {
            _dirty = true;
            _saveDebounceTimer ??= new Timer(_ => FlushPendingSave(), null, Timeout.Infinite, Timeout.Infinite);
            _saveDebounceTimer.Change(250, Timeout.Infinite);
        }
    }

    private void FlushPendingSave()
    {
        lock (_lock)
        {
            if (!_dirty || _disposed)
            {
                return;
            }

            _dirty = false;
            _configStore.Save(Config);
        }
    }

    private void SyncLightingInternal()
    {
        var profile = ActiveProfile;
        _hid.ApplyLighting(profile.Lighting, HardwareStatusFlags.FromProfile(profile));
    }

    private void OnHardwareButtonPressed(HardwareButtonAction action)
    {
        if (!Config.SyncHardwareButtons)
        {
            return;
        }

        bool changed = false;

        if (action.HasFlag(HardwareButtonAction.MicMuteToggle))
        {
            ActiveProfile.Microphone.Muted = !ActiveProfile.Microphone.Muted;
            _audio.SetMicrophoneVolume(ActiveProfile.Microphone.Volume, ActiveProfile.Microphone.Muted);
            Log($"Hardware button: Mic {(ActiveProfile.Microphone.Muted ? "MUTED" : "LIVE")}");
            changed = true;
        }

        if (action.HasFlag(HardwareButtonAction.Surround71Toggle))
        {
            ActiveProfile.Speaker.VirtualSurround71 = !ActiveProfile.Speaker.VirtualSurround71;
            _audio.SetVirtualSurround71(ActiveProfile.Speaker.VirtualSurround71);
            Log($"Hardware button: 7.1 Surround {(ActiveProfile.Speaker.VirtualSurround71 ? "ON" : "OFF")}");
            changed = true;
        }

        if (action.HasFlag(HardwareButtonAction.EncToggle))
        {
            ActiveProfile.Microphone.EncEnabled = !ActiveProfile.Microphone.EncEnabled;
            _audio.SetCaptureProperty(XearPropertyKeys.EncEnable, ActiveProfile.Microphone.EncEnabled ? 1u : 0u);
            Log($"Hardware button: ENC {(ActiveProfile.Microphone.EncEnabled ? "ON" : "OFF")}");
            changed = true;
        }

        if (changed)
        {
            SyncLightingInternal();
            SaveNow();
            NotifyStateChanged();
        }
    }

    private void OnHidConnectionChanged(bool connected)
    {
        if (!_initialized)
        {
            return;
        }

        Connection = BuildMergedConnectionSnapshot();
        Log(connected ? "Viper V380 USB HID connected." : "Viper V380 USB HID disconnected.");

        if (connected && Config.AutoApplyOnConnect)
        {
            ApplyActiveProfileToHardware("Hot-plug auto-reapply");
        }

        NotifyStateChanged();
    }

    private HeadsetConnectionSnapshot BuildMergedConnectionSnapshot()
    {
        var audioSnap = _audio.InspectConnection();
        return audioSnap with
        {
            HidConnected = _hid.IsConnected,
            HidDevicePath = _hid.DevicePath
        };
    }

    private void Log(string message)
    {
        string entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_lock)
        {
            _activityLog.Add(entry);
            if (_activityLog.Count > 150)
            {
                _activityLog.RemoveAt(0);
            }
        }

        ActivityLogged?.Invoke(entry);
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushPendingSave();
        _disposed = true;
        _saveDebounceTimer?.Dispose();
        _hid.ButtonPressed -= OnHardwareButtonPressed;
        _hid.ConnectionChanged -= OnHidConnectionChanged;
        _hid.Dispose();
        _audio.Dispose();
    }
}
