using ViperV380.Core.Abstractions;
using ViperV380.Core.Localization;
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
    private HeadsetConnectionSnapshot _connection;
    private bool _initialized;
    private bool _dirty;
    private bool _disposed;

    public AppConfig Config { get; }
    public string ConfigFilePath => _configStore.ConfigFilePath;
    public bool IsMicMonitorActive => _audio.IsMicMonitorActive;

    public string Language
    {
        get
        {
            lock (_lock)
            {
                return Config.Language;
            }
        }
    }

    public HeadsetProfile ActiveProfile
    {
        get
        {
            lock (_lock)
            {
                return Config.GetActiveProfile();
            }
        }
    }

    public HeadsetConnectionSnapshot Connection
    {
        get
        {
            lock (_lock)
            {
                return _connection;
            }
        }
        private set
        {
            lock (_lock)
            {
                _connection = value;
            }
        }
    }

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
        AppStrings.ActiveLanguage = Config.Language;
        _connection = BuildMergedConnectionSnapshot();

        _hid.ButtonPressed += OnHardwareButtonPressed;
        _hid.ConnectionChanged += OnHidConnectionChanged;
        _hid.DiagnosticMessage += OnHidDiagnosticMessage;
        _audio.ExternalVolumeChanged += OnExternalVolumeChanged;
        _audio.EndpointsChanged += OnAudioEndpointsChanged;
        _audio.MicMonitorStateChanged += OnMicMonitorStateChanged;
    }

    public IReadOnlyList<string> GetActivityLog()
    {
        lock (_lock)
        {
            return _activityLog.ToArray();
        }
    }

    public IReadOnlyList<string> GetProfileNames()
    {
        lock (_lock)
        {
            return Config.Profiles.Select(p => p.Name).ToArray();
        }
    }

    public HeadsetProfile GetActiveProfileSnapshot()
    {
        lock (_lock)
        {
            return Config.GetActiveProfile().DeepClone();
        }
    }

    public void InitializeAndApply()
    {
        _hid.TryConnect();
        lock (_lock)
        {
            _initialized = true;
        }

        Connection = BuildMergedConnectionSnapshot();
        ApplyActiveProfileToHardware("Inicio automático");
        _audio.StartMonitoring();
        _hid.StartListening();
        NotifyStateChanged();
    }

    public HeadsetConnectionSnapshot RefreshConnection()
    {
        _audio.InvalidateEndpointCache();
        _hid.TryConnect();
        var snap = BuildMergedConnectionSnapshot();
        Connection = snap;
        _audio.StartMonitoring();
        NotifyStateChanged();
        return snap;
    }

    public HardwareOperationResult ApplyActiveProfileToHardware(string reason = "Perfil aplicado")
    {
        HeadsetProfile snapshot;
        lock (_lock)
        {
            snapshot = Config.GetActiveProfile().DeepClone();
        }

        var audioRes = _audio.ApplyProfile(snapshot);
        var ledRes = _hid.ApplyLighting(snapshot.Lighting, HardwareStatusFlags.FromProfile(snapshot));

        Log($"{reason}: Audio={(audioRes.Success ? "OK" : audioRes.Message)} | LED={(ledRes.Success ? "OK" : ledRes.Message)}");
        return audioRes.Success && ledRes.Success
            ? new HardwareOperationResult(true, "Audio DSP y LED RGB aplicados.")
            : new HardwareOperationResult(audioRes.Success || ledRes.Success, $"{audioRes.Message} / {ledRes.Message}");
    }

    public void UpdateSpeakerVolume(int master, int left, int right, bool linkChannels, bool muted, bool notifyState = true)
    {
        int appliedLeft;
        int appliedRight;
        bool appliedMuted;
        bool stateToggleChanged;

        lock (_lock)
        {
            var spk = Config.GetActiveProfile().Speaker;
            stateToggleChanged = spk.Muted != muted || spk.LinkChannels != linkChannels;
            spk.LinkChannels = linkChannels;
            spk.MasterVolume = Math.Clamp(master, 0, 100);
            spk.LeftVolume = linkChannels ? spk.MasterVolume : Math.Clamp(left, 0, 100);
            spk.RightVolume = linkChannels ? spk.MasterVolume : Math.Clamp(right, 0, 100);
            spk.Muted = muted;

            appliedLeft = spk.LeftVolume;
            appliedRight = spk.RightVolume;
            appliedMuted = spk.Muted;
        }

        var res = _audio.SetSpeakerVolume(appliedLeft, appliedRight, appliedMuted);
        LogIfFailed("Volumen de salida", res);
        ScheduleSave();

        if (notifyState || stateToggleChanged)
        {
            NotifyStateChanged();
        }
    }

    public void UpdateVirtualSurround71(bool enabled, bool syncLed = true)
    {
        lock (_lock)
        {
            Config.GetActiveProfile().Speaker.VirtualSurround71 = enabled;
        }

        var res = _audio.SetVirtualSurround71(enabled);
        Log($"Surround 7.1 -> {(enabled ? "ON" : "OFF")} ({res.Message})");
        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        NotifyStateChanged();
    }

    public void UpdateEqualizer(bool enabled, int[] bandsDb, string presetName)
    {
        var writes = new List<XearPropertyWrite>(EqualizerSettings.BandCount + 2);
        lock (_lock)
        {
            var eq = Config.GetActiveProfile().Equalizer;
            eq.Enabled = enabled;
            eq.PresetName = presetName;
            Array.Copy(bandsDb, eq.BandsDb, Math.Min(bandsDb.Length, EqualizerSettings.BandCount));
            eq.Normalize();

            writes.Add(new(XearPropertyKeys.DisableSysFx, 0u));
            writes.Add(new(XearPropertyKeys.EqEnable, eq.Enabled ? 1u : 0u));
            for (int i = 0; i < EqualizerSettings.BandCount; i++)
            {
                writes.Add(new(
                    XearPropertyKeys.EqBand(i),
                    XearDspCodec.EncodeSignedInt32(eq.BandsDb[i], EqualizerSettings.MinDb, EqualizerSettings.MaxDb)));
            }
        }

        var res = _audio.SetRenderProperties(writes);
        LogIfFailed("EQ", res);
        ScheduleSave();
        NotifyStateChanged();
    }

    public void UpdateEqualizerBand(int index, int valueDb)
    {
        if (index is < 0 or >= EqualizerSettings.BandCount)
        {
            return;
        }

        uint encoded;
        lock (_lock)
        {
            var eq = Config.GetActiveProfile().Equalizer;
            eq.BandsDb[index] = Math.Clamp(valueDb, EqualizerSettings.MinDb, EqualizerSettings.MaxDb);
            eq.PresetName = "Personalizado";
            encoded = XearDspCodec.EncodeSignedInt32(eq.BandsDb[index], EqualizerSettings.MinDb, EqualizerSettings.MaxDb);
        }

        var res = _audio.SetRenderProperty(XearPropertyKeys.EqBand(index), encoded);
        LogIfFailed($"EQ banda {index + 1}", res);
        ScheduleSave();
    }

    public void UpdateXearRender(Action<XearRenderSettings> mutate, bool syncLed = false, bool notifyState = true)
    {
        IReadOnlyList<XearPropertyWrite> batch;
        lock (_lock)
        {
            var profile = Config.GetActiveProfile();
            mutate(profile.XearRender);
            profile.XearRender.Normalize();
            batch = XearDspCodec.BuildRenderPropertyBatch(profile);
        }

        var res = _audio.SetRenderProperties(batch);
        LogIfFailed("Xear Render DSP", res);

        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        if (notifyState)
        {
            NotifyStateChanged();
        }
    }

    public void UpdateMicrophoneVolume(int volume, bool muted, bool syncLed = true, bool notifyState = true)
    {
        int appliedVolume;
        bool appliedMuted;
        bool muteChanged;

        lock (_lock)
        {
            var mic = Config.GetActiveProfile().Microphone;
            muteChanged = mic.Muted != muted;
            mic.Volume = Math.Clamp(volume, 0, 100);
            mic.Muted = muted;
            appliedVolume = mic.Volume;
            appliedMuted = mic.Muted;
        }

        var res = _audio.SetMicrophoneVolume(appliedVolume, appliedMuted);
        LogIfFailed("Volumen de micrófono", res);

        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        if (notifyState || muteChanged)
        {
            NotifyStateChanged();
        }
    }

    public void UpdateSidetone(bool enabled, int volume, bool notifyState = true)
    {
        int appliedVolume;
        lock (_lock)
        {
            var mic = Config.GetActiveProfile().Microphone;
            mic.SidetoneEnabled = enabled;
            mic.SidetoneVolume = Math.Clamp(volume, 0, 100);
            appliedVolume = mic.SidetoneVolume;
        }

        var res = _audio.SetSidetone(enabled, appliedVolume);
        LogIfFailed("Retorno por hardware", res);
        ScheduleSave();

        if (notifyState)
        {
            NotifyStateChanged();
        }
    }

    public void UpdateMicrophoneEffects(Action<MicrophoneSettings> mutate, bool syncLed = true, bool notifyState = true)
    {
        IReadOnlyList<XearPropertyWrite> batch;
        lock (_lock)
        {
            var profile = Config.GetActiveProfile();
            mutate(profile.Microphone);
            profile.Microphone.Normalize();
            batch = XearDspCodec.BuildCapturePropertyBatch(profile);
        }

        var res = _audio.SetCaptureProperties(batch);
        LogIfFailed("Efectos de micrófono", res);

        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        if (notifyState)
        {
            NotifyStateChanged();
        }
    }

    public void UpdateLighting(Action<LightingSettings> mutate, bool notifyState = true)
    {
        lock (_lock)
        {
            var lighting = Config.GetActiveProfile().Lighting;
            mutate(lighting);
            lighting.Normalize();
        }

        SyncLightingInternal();
        ScheduleSave();
        if (notifyState)
        {
            NotifyStateChanged();
        }
    }

    public void SwitchProfile(string profileName)
    {
        string? switchedTo = null;
        lock (_lock)
        {
            var target = Config.Profiles.FirstOrDefault(p =>
                string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return;
            }

            Config.ActiveProfileName = target.Name;
            switchedTo = target.Name;
        }

        SaveNow();
        ApplyActiveProfileToHardware($"Cambio al perfil '{switchedTo}'");
        NotifyStateChanged();
    }

    public HeadsetProfile CreateProfile(string name, bool cloneActive)
    {
        HeadsetProfile created;
        lock (_lock)
        {
            created = ProfileManager.CreateOrClone(Config, name, cloneActive);
        }

        SaveNow();
        ApplyActiveProfileToHardware($"Perfil creado '{created.Name}'");
        NotifyStateChanged();
        return created;
    }

    public bool RenameActiveProfile(string newName)
    {
        string renamedTo;
        lock (_lock)
        {
            if (!ProfileManager.Rename(Config, Config.GetActiveProfile().Name, newName))
            {
                return false;
            }

            renamedTo = Config.GetActiveProfile().Name;
        }

        SaveNow();
        Log($"Perfil renombrado a '{renamedTo}'.");
        NotifyStateChanged();
        return true;
    }

    public bool DeleteActiveProfile()
    {
        string removed;
        string nowActive;
        lock (_lock)
        {
            removed = Config.GetActiveProfile().Name;
            if (!ProfileManager.Delete(Config, removed))
            {
                return false;
            }

            nowActive = Config.GetActiveProfile().Name;
        }

        SaveNow();
        ApplyActiveProfileToHardware($"Perfil '{removed}' eliminado; activo: '{nowActive}'");
        NotifyStateChanged();
        return true;
    }

    public void ResetActiveProfile()
    {
        string activeName;
        lock (_lock)
        {
            ProfileManager.ResetActiveToFactory(Config);
            activeName = Config.GetActiveProfile().Name;
        }

        SaveNow();
        ApplyActiveProfileToHardware($"Perfil '{activeName}' restablecido");
        NotifyStateChanged();
    }

    public void UpdateAppPreferences(Action<AppConfig> mutate)
    {
        lock (_lock)
        {
            mutate(Config);
            Config.Language = AppStrings.NormalizeLanguage(Config.Language);
            AppStrings.ActiveLanguage = Config.Language;
        }

        SaveNow();
        NotifyStateChanged();
    }

    public void SetLanguage(string language)
    {
        string normalized = AppStrings.NormalizeLanguage(language);
        bool changed;
        lock (_lock)
        {
            changed = !string.Equals(Config.Language, normalized, StringComparison.OrdinalIgnoreCase);
            Config.Language = normalized;
            AppStrings.ActiveLanguage = normalized;
        }

        if (changed)
        {
            SaveNow();
            Log(normalized == "en" ? "Interface language switched to English." : "Idioma de interfaz cambiado a Español.");
            NotifyStateChanged();
        }
    }

    public HardwareOperationResult SetMicMonitorEnabled(bool enabled)
    {
        var res = _audio.SetMicMonitorEnabled(enabled);
        if (res.Success)
        {
            Log(AppStrings.IsEnglish
                ? $"Live mic monitor -> {(enabled ? "ON (post-APO)" : "OFF")}"
                : $"Escucha de micrófono en vivo -> {(enabled ? "ACTIVA (con efectos)" : "APAGADA")}");
        }
        else
        {
            LogIfFailed(AppStrings.IsEnglish ? "Live mic monitor" : "Escucha de micrófono", res);
        }

        NotifyStateChanged();
        return res;
    }

    public PeakMeterSnapshot ReadPeakMeters() => _audio.ReadPeakMeters();

    public LiveProbeReport RunLiveProbe()
    {
        var report = _audio.RunNonDestructiveProbe();
        Connection = report.Connection with { HidConnected = _hid.IsConnected, HidDevicePath = _hid.DevicePath };
        Log($"Prueba en vivo: {report.Summary}");
        NotifyStateChanged();
        return report;
    }

    public bool IsStartupEnabled() => _system.IsStartupEnabled();

    public HardwareOperationResult SetStartupEnabled(bool enabled, string exePath)
    {
        var res = _system.SetStartupEnabled(enabled, exePath);
        Log($"Inicio con Windows -> {(enabled ? "ON" : "OFF")}: {res.Message}");
        return res;
    }

    public bool HasLegacyPatriotAutostart() => _system.HasLegacyPatriotAutostart();

    public HardwareOperationResult DisableLegacyPatriotAutostart()
    {
        var res = _system.DisableLegacyPatriotAutostart();
        Log($"Inicio antiguo de Patriot: {res.Message}");
        NotifyStateChanged();
        return res;
    }

    public bool HasCaptureApoBackup() => _system.HasCaptureApoBackup();

    public HardwareOperationResult RunElevatedCaptureApoRepair(string exePath, bool restore)
    {
        var res = _system.LaunchElevatedCaptureApoRepair(exePath, restore);
        Connection = BuildMergedConnectionSnapshot();
        Log($"APO de captura ({(restore ? "Restauración" : "Reparación")}): {res.Message}");
        NotifyStateChanged();
        return res;
    }

    public HardwareOperationResult RestartWindowsAudioElevated(string exePath)
    {
        var res = _system.LaunchElevatedAudioServiceRestart(exePath);
        if (res.Success)
        {
            _audio.InvalidateEndpointCache();

            HeadsetConnectionSnapshot snap = BuildMergedConnectionSnapshot();
            for (int attempt = 0; attempt < 6 && !snap.RenderConnected && !snap.CaptureConnected; attempt++)
            {
                Thread.Sleep(250);
                snap = BuildMergedConnectionSnapshot();
            }

            Connection = snap;
            if (snap.RenderConnected || snap.CaptureConnected)
            {
                ApplyActiveProfileToHardware("Reaplicación tras reinicio de Audio");
            }
            _audio.StartMonitoring();
        }
        else
        {
            Connection = BuildMergedConnectionSnapshot();
        }

        Log($"Reinicio de Audio de Windows: {res.Message}");
        NotifyStateChanged();
        return res;
    }

    public void ApplyVoicePreset(VoiceEffectPreset preset)
    {
        IReadOnlyList<XearPropertyWrite> batch;
        int micVolume;
        bool micMuted;

        lock (_lock)
        {
            var profile = Config.GetActiveProfile();
            var mic = profile.Microphone;
            mic.MagicVoiceEnabled = preset.MagicEnabled;
            mic.MagicVoiceMode = preset.MagicMode;
            mic.MicEchoEnabled = preset.EchoEnabled;
            mic.MicEchoLevelDb = preset.EchoLevelDb;
            mic.EncEnabled = preset.EncEnabled;
            mic.EncStrengthDb = preset.EncStrengthDb;
            mic.Volume = preset.MicVolume;
            mic.Normalize();

            batch = XearDspCodec.BuildCapturePropertyBatch(profile);
            micVolume = mic.Volume;
            micMuted = mic.Muted;
        }

        var dspRes = _audio.SetCaptureProperties(batch);
        LogIfFailed("Voz de LOL DSP", dspRes);

        var volRes = _audio.SetMicrophoneVolume(micVolume, micMuted);
        LogIfFailed("Voz de LOL volumen", volRes);

        SyncLightingInternal();
        SaveNow();
        Log($"Voz de LOL aplicada: {preset.Name} ({preset.Subtitle})");
        NotifyStateChanged();
    }

    public void SaveNow()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _saveDebounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _dirty = false;
            _configStore.Save(Config);
        }
    }

    private void ScheduleSave()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _dirty = true;
            _saveDebounceTimer ??= new Timer(_ => FlushPendingSave(), null, Timeout.Infinite, Timeout.Infinite);
            _saveDebounceTimer.Change(250, Timeout.Infinite);
        }
    }

    private void FlushPendingSave()
    {
        string? saveError = null;
        lock (_lock)
        {
            if (!_dirty || _disposed)
            {
                return;
            }

            _dirty = false;
            try
            {
                _configStore.Save(Config);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _dirty = true;
                saveError = ex.Message;
            }
        }

        if (saveError is not null)
        {
            Log(AppStrings.IsEnglish
                ? $"Warning (Config save): {saveError}"
                : $"Aviso (Guardar config): {saveError}");
        }
    }

    private void SyncLightingInternal()
    {
        HeadsetProfile snapshot;
        lock (_lock)
        {
            snapshot = Config.GetActiveProfile().DeepClone();
        }

        var res = _hid.ApplyLighting(snapshot.Lighting, HardwareStatusFlags.FromProfile(snapshot));
        LogIfFailed("LED RGB HID", res);
    }

    private void OnHardwareButtonPressed(HardwareButtonAction action)
    {
        bool syncEnabled;
        bool toggleMic = false;
        int micVolume = 85;
        bool micMuted = false;
        bool toggle71 = false;
        bool surround71 = false;
        bool toggleEnc = false;
        bool encEnabled = false;

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            syncEnabled = Config.SyncHardwareButtons;
            if (!syncEnabled)
            {
                return;
            }

            var profile = Config.GetActiveProfile();

            if (action.HasFlag(HardwareButtonAction.MicMuteToggle))
            {
                profile.Microphone.Muted = !profile.Microphone.Muted;
                micVolume = profile.Microphone.Volume;
                micMuted = profile.Microphone.Muted;
                toggleMic = true;
            }

            if (action.HasFlag(HardwareButtonAction.Surround71Toggle))
            {
                profile.Speaker.VirtualSurround71 = !profile.Speaker.VirtualSurround71;
                surround71 = profile.Speaker.VirtualSurround71;
                toggle71 = true;
            }

            if (action.HasFlag(HardwareButtonAction.EncToggle))
            {
                profile.Microphone.EncEnabled = !profile.Microphone.EncEnabled;
                encEnabled = profile.Microphone.EncEnabled;
                toggleEnc = true;
            }
        }

        if (!toggleMic && !toggle71 && !toggleEnc)
        {
            return;
        }

        if (toggleMic)
        {
            var res = _audio.SetMicrophoneVolume(micVolume, micMuted);
            LogIfFailed(AppStrings.IsEnglish ? "Physical Mic button" : "Botón físico Mic", res);
            Log(AppStrings.IsEnglish
                ? $"Headset button: Microphone {(micMuted ? "MUTED" : "LIVE")}"
                : $"Botón del auricular: Micrófono {(micMuted ? "SILENCIADO" : "ACTIVO")}");
        }

        if (toggle71)
        {
            var res = _audio.SetVirtualSurround71(surround71);
            LogIfFailed(AppStrings.IsEnglish ? "Physical 7.1 button" : "Botón físico 7.1", res);
            Log(AppStrings.IsEnglish
                ? $"Headset button: 7.1 Surround {(surround71 ? "ON" : "OFF")}"
                : $"Botón del auricular: Surround 7.1 {(surround71 ? "ON" : "OFF")}");
        }

        if (toggleEnc)
        {
            var res = _audio.SetCaptureProperty(XearPropertyKeys.EncEnable, encEnabled ? 1u : 0u);
            LogIfFailed(AppStrings.IsEnglish ? "Physical ENC button" : "Botón físico ENC", res);
            Log(AppStrings.IsEnglish
                ? $"Headset button: ENC {(encEnabled ? "ON" : "OFF")}"
                : $"Botón del auricular: ENC {(encEnabled ? "ON" : "OFF")}");
        }

        SyncLightingInternal();
        SaveNow();
        NotifyStateChanged();
    }

    private void OnExternalVolumeChanged(ExternalAudioStateChange change)
    {
        bool changed = false;
        bool syncLed = false;
        string? logMessage = null;

        lock (_lock)
        {
            if (_disposed || !_initialized)
            {
                return;
            }

            var profile = Config.GetActiveProfile();
            if (change.Flow == AudioFlowKind.Render)
            {
                var spk = profile.Speaker;
                bool linked = Math.Abs(change.LeftVolumePercent - change.RightVolumePercent) <= 1;
                int left = linked ? Math.Clamp(change.MasterVolumePercent, 0, 100) : Math.Clamp(change.LeftVolumePercent, 0, 100);
                int right = linked ? Math.Clamp(change.MasterVolumePercent, 0, 100) : Math.Clamp(change.RightVolumePercent, 0, 100);
                int master = linked ? left : (left + right) / 2;

                if (spk.MasterVolume == master &&
                    spk.LeftVolume == left &&
                    spk.RightVolume == right &&
                    spk.LinkChannels == linked &&
                    spk.Muted == change.Muted)
                {
                    return;
                }

                if (spk.Muted != change.Muted)
                {
                    logMessage = AppStrings.IsEnglish
                        ? $"External audio (Windows): Speakers {(change.Muted ? "MUTED" : "ACTIVE")}"
                        : $"Audio externo (Windows): Salida {(change.Muted ? "SILENCIADA" : "ACTIVA")}";
                }

                spk.LinkChannels = linked;
                spk.MasterVolume = master;
                spk.LeftVolume = left;
                spk.RightVolume = right;
                spk.Muted = change.Muted;
                changed = true;
            }
            else
            {
                var mic = profile.Microphone;
                int vol = Math.Clamp(change.MasterVolumePercent, 0, 100);
                if (mic.Volume == vol && mic.Muted == change.Muted)
                {
                    return;
                }

                if (mic.Muted != change.Muted)
                {
                    syncLed = true;
                    logMessage = AppStrings.IsEnglish
                        ? $"External audio (Windows): Microphone {(change.Muted ? "MUTED" : "LIVE")}"
                        : $"Audio externo (Windows): Micrófono {(change.Muted ? "SILENCIADO" : "ACTIVO")}";
                }

                mic.Volume = vol;
                mic.Muted = change.Muted;
                changed = true;
            }
        }

        if (!changed)
        {
            return;
        }

        if (logMessage is not null)
        {
            Log(logMessage);
        }

        if (syncLed)
        {
            SyncLightingInternal();
        }

        ScheduleSave();
        NotifyStateChanged();
    }

    private void OnAudioEndpointsChanged()
    {
        bool shouldAutoApply;
        bool wasRender;
        bool wasCapture;
        lock (_lock)
        {
            if (!_initialized || _disposed)
            {
                return;
            }

            shouldAutoApply = Config.AutoApplyOnConnect;
            wasRender = _connection.RenderConnected;
            wasCapture = _connection.CaptureConnected;
        }

        var next = BuildMergedConnectionSnapshot();
        Connection = next;

        bool newlyConnected = (!wasRender && next.RenderConnected) || (!wasCapture && next.CaptureConnected);
        bool disconnected = (wasRender && !next.RenderConnected) || (wasCapture && !next.CaptureConnected);

        if (newlyConnected)
        {
            Log(AppStrings.IsEnglish ? "Viper V380 audio device connected." : "Dispositivo de audio Viper V380 conectado.");
            if (shouldAutoApply)
            {
                ApplyActiveProfileToHardware(AppStrings.IsEnglish ? "USB audio reconnect" : "Reconexión de audio USB");
            }
        }
        else if (disconnected)
        {
            Log(AppStrings.IsEnglish ? "Viper V380 audio device disconnected." : "Dispositivo de audio Viper V380 desconectado.");
        }

        NotifyStateChanged();
    }

    private void OnHidConnectionChanged(bool connected)
    {
        bool shouldAutoApply;
        lock (_lock)
        {
            if (!_initialized || _disposed)
            {
                return;
            }

            shouldAutoApply = Config.AutoApplyOnConnect;
        }

        _audio.InvalidateEndpointCache();
        _audio.StartMonitoring();
        Connection = BuildMergedConnectionSnapshot();
        Log(AppStrings.IsEnglish
            ? (connected ? "Viper V380 USB HID connected." : "Viper V380 USB HID disconnected.")
            : (connected ? "Viper V380 USB HID conectado." : "Viper V380 USB HID desconectado."));

        if (connected && shouldAutoApply)
        {
            ApplyActiveProfileToHardware(AppStrings.IsEnglish ? "Hot-plug auto-reapply" : "Reconexión USB automática");
        }

        NotifyStateChanged();
    }

    private void OnHidDiagnosticMessage(string message) => Log($"HID: {message}");

    private void OnMicMonitorStateChanged(bool active)
    {
        if (!active)
        {
            Log(AppStrings.IsEnglish ? "Live mic monitor stopped." : "Escucha de micrófono detenida.");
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

    private void LogIfFailed(string operation, HardwareOperationResult result)
    {
        if (!result.Success)
        {
            Log($"Aviso ({operation}): {result.Message}");
        }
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
        Timer? timerToDispose;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            if (_dirty)
            {
                _dirty = false;
                _configStore.Save(Config);
            }

            _disposed = true;
            timerToDispose = _saveDebounceTimer;
            _saveDebounceTimer = null;
        }

        timerToDispose?.Dispose();
        _hid.ButtonPressed -= OnHardwareButtonPressed;
        _hid.ConnectionChanged -= OnHidConnectionChanged;
        _hid.DiagnosticMessage -= OnHidDiagnosticMessage;
        _audio.ExternalVolumeChanged -= OnExternalVolumeChanged;
        _audio.EndpointsChanged -= OnAudioEndpointsChanged;
        _audio.MicMonitorStateChanged -= OnMicMonitorStateChanged;
        _audio.SetMicMonitorEnabled(false);
        _audio.StopMonitoring();
        _hid.Dispose();
        _audio.Dispose();
    }
}
