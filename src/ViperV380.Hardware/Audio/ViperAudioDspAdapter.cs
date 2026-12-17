using System.Runtime.InteropServices;
using Microsoft.Win32;
using ViperV380.Core.Abstractions;
using ViperV380.Core.Diagnostics;
using ViperV380.Core.Models;
using ViperV380.Core.Protocols;

namespace ViperV380.Hardware.Audio;

public sealed class ViperAudioDspAdapter : IAudioDspPort
{
    private const uint ClsCtxAll = 23;
    private const uint StgmRead = 0;
    private const uint DeviceStateActive = 1;
    private const int FlowRender = 0;
    private const int FlowCapture = 1;
    private const uint KsPropertyTypeGetTopology = 0x10000001u;
    private const uint KsPropertyTypeSetTopology = 0x10000002u;

    // Dedicated event context GUID so our own Core Audio writes do not echo back through IAudioEndpointVolumeCallback
    private static readonly Guid AppVolumeEventContext = new("7B6C3E18-4D92-48D1-9E5F-380C6533A101");

    private readonly object _sync = new();
    private readonly ISystemIntegrationPort? _systemIntegration;
    private readonly WasapiMicMonitor _micMonitor = new();
    private string? _cachedRenderId;
    private string? _cachedCaptureId;
    private IMeterInfoCom? _cachedRenderMeter;
    private IMeterInfoCom? _cachedCaptureMeter;
    private DateTime _lastEndpointProbeUtc = DateTime.MinValue;

    private bool _monitoring;
    private int _endpointRefreshPending;
    private IAudioDeviceEnumerator? _notificationEnumerator;
    private EndpointNotificationClient? _notificationClient;
    private string? _monitoredRenderId;
    private string? _monitoredCaptureId;
    private IEndpointVolumeCom? _renderVolumeMonitor;
    private EndpointVolumeCallback? _renderVolumeCallback;
    private IEndpointVolumeCom? _captureVolumeMonitor;
    private EndpointVolumeCallback? _captureVolumeCallback;
    private volatile bool _disposed;

    public event Action<ExternalAudioStateChange>? ExternalVolumeChanged;
    public event Action? EndpointsChanged;
    public event Action<bool>? MicMonitorStateChanged;

    public bool IsMicMonitorActive => _micMonitor.IsActive;

    public ViperAudioDspAdapter(ISystemIntegrationPort? systemIntegration = null)
    {
        _systemIntegration = systemIntegration;
        _micMonitor.StateChanged += active => MicMonitorStateChanged?.Invoke(active);
    }

    public HardwareOperationResult SetMicMonitorEnabled(bool enabled)
    {
        if (!enabled)
        {
            _micMonitor.Stop();
            return new HardwareOperationResult(true, "OK");
        }

        string? captureId;
        string? renderId;
        lock (_sync)
        {
            if (_disposed)
            {
                return new HardwareOperationResult(false, "Audio adapter is disposed.");
            }

            captureId = FindViperEndpoint(FlowCapture)?.Id;
            renderId = FindViperEndpoint(FlowRender)?.Id;
        }

        if (captureId is null || renderId is null)
        {
            return new HardwareOperationResult(false, ViperV380.Core.Localization.AppStrings.IsEnglish
                ? "Both Viper V380 microphone and speaker must be connected to listen live."
                : "El micrófono y los auriculares Viper V380 deben estar conectados para escuchar en vivo.");
        }

        return _micMonitor.Start(captureId, renderId);
    }

    public void StartMonitoring()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _monitoring = true;
            EnsureNotificationClientUnsafe();
            RefreshVolumeMonitorsUnsafe(out _);
        }
    }

    public void StopMonitoring()
    {
        MonitoringHandles handles;
        lock (_sync)
        {
            _monitoring = false;
            handles = DetachMonitoringUnsafe();
        }

        ReleaseMonitoringHandles(handles);
    }

    public void InvalidateEndpointCache()
    {
        _micMonitor.Stop();

        MonitoringHandles oldHandles;
        bool shouldReattach;
        lock (_sync)
        {
            ReleaseCachedMetersUnsafe();
            oldHandles = DetachMonitoringUnsafe();
            _cachedRenderId = null;
            _cachedCaptureId = null;
            _lastEndpointProbeUtc = DateTime.MinValue;
            shouldReattach = _monitoring && !_disposed;
        }

        ReleaseMonitoringHandles(oldHandles);

        if (shouldReattach)
        {
            lock (_sync)
            {
                if (_monitoring && !_disposed)
                {
                    EnsureNotificationClientUnsafe();
                    RefreshVolumeMonitorsUnsafe(out _);
                }
            }
        }
    }

    private void EnsureNotificationClientUnsafe()
    {
        if (_notificationEnumerator is not null)
        {
            return;
        }

        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return;
        }

        var client = new EndpointNotificationClient(ScheduleEndpointNotificationRefresh);
        int hr = enumerator.RegisterEndpointNotificationCallback(client);
        if (hr >= 0)
        {
            _notificationEnumerator = enumerator;
            _notificationClient = client;
        }
        else
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private void RefreshVolumeMonitorsUnsafe(out bool endpointsChanged)
    {
        string? nextRender = FindViperEndpoint(FlowRender)?.Id;
        string? nextCapture = FindViperEndpoint(FlowCapture)?.Id;

        bool renderChanged = !string.Equals(nextRender, _monitoredRenderId, StringComparison.OrdinalIgnoreCase);
        bool captureChanged = !string.Equals(nextCapture, _monitoredCaptureId, StringComparison.OrdinalIgnoreCase);
        endpointsChanged = renderChanged || captureChanged;

        if (renderChanged || (_renderVolumeMonitor is null && nextRender is not null))
        {
            ReleaseVolumeMonitorUnsafe(ref _renderVolumeMonitor, ref _renderVolumeCallback);
            _monitoredRenderId = nextRender;
            if (nextRender is not null)
            {
                TryAttachVolumeMonitor(nextRender, AudioFlowKind.Render, out _renderVolumeMonitor, out _renderVolumeCallback);
            }
        }

        if (captureChanged || (_captureVolumeMonitor is null && nextCapture is not null))
        {
            ReleaseVolumeMonitorUnsafe(ref _captureVolumeMonitor, ref _captureVolumeCallback);
            _monitoredCaptureId = nextCapture;
            if (nextCapture is not null)
            {
                TryAttachVolumeMonitor(nextCapture, AudioFlowKind.Capture, out _captureVolumeMonitor, out _captureVolumeCallback);
            }
        }
    }

    private void TryAttachVolumeMonitor(
        string endpointId,
        AudioFlowKind flow,
        out IEndpointVolumeCom? volumeMonitor,
        out EndpointVolumeCallback? callback)
    {
        volumeMonitor = null;
        callback = null;

        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return;
        }

        try
        {
            if (enumerator.GetDevice(endpointId, out var device) < 0 || device is null)
            {
                return;
            }

            try
            {
                Guid volIid = CoreAudioGuids.IidEndpointVolume;
                if (device.Activate(ref volIid, ClsCtxAll, IntPtr.Zero, out object rawVol) < 0 || rawVol is not IEndpointVolumeCom vol)
                {
                    return;
                }

                var cb = new EndpointVolumeCallback(flow, DispatchExternalVolumeChanged);
                if (vol.RegisterControlChangeNotify(cb) >= 0)
                {
                    volumeMonitor = vol;
                    callback = cb;
                }
                else
                {
                    Marshal.ReleaseComObject(vol);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch
        {
            // Device may have disappeared mid-attach; subsequent endpoint notifications will re-attach.
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private readonly record struct MonitoringHandles(
        IEndpointVolumeCom? RenderVol,
        EndpointVolumeCallback? RenderCb,
        IEndpointVolumeCom? CaptureVol,
        EndpointVolumeCallback? CaptureCb,
        IAudioDeviceEnumerator? Enumerator,
        EndpointNotificationClient? Client);

    private MonitoringHandles DetachMonitoringUnsafe()
    {
        var handles = new MonitoringHandles(
            _renderVolumeMonitor,
            _renderVolumeCallback,
            _captureVolumeMonitor,
            _captureVolumeCallback,
            _notificationEnumerator,
            _notificationClient);

        _renderVolumeMonitor = null;
        _renderVolumeCallback = null;
        _captureVolumeMonitor = null;
        _captureVolumeCallback = null;
        _monitoredRenderId = null;
        _monitoredCaptureId = null;
        _notificationEnumerator = null;
        _notificationClient = null;
        return handles;
    }

    private static void ReleaseMonitoringHandles(MonitoringHandles handles)
    {
        var rVol = handles.RenderVol;
        var rCb = handles.RenderCb;
        ReleaseVolumeMonitorUnsafe(ref rVol, ref rCb);

        var cVol = handles.CaptureVol;
        var cCb = handles.CaptureCb;
        ReleaseVolumeMonitorUnsafe(ref cVol, ref cCb);

        if (handles.Enumerator is not null)
        {
            try
            {
                if (handles.Client is not null)
                {
                    handles.Enumerator.UnregisterEndpointNotificationCallback(handles.Client);
                }
            }
            catch
            {
                // Expected if Audiosrv restarted.
            }

            try
            {
                Marshal.ReleaseComObject(handles.Enumerator);
            }
            catch
            {
            }
        }
    }

    private static void ReleaseVolumeMonitorUnsafe(
        ref IEndpointVolumeCom? monitor,
        ref EndpointVolumeCallback? callback)
    {
        if (monitor is null)
        {
            callback = null;
            return;
        }

        try
        {
            if (callback is not null)
            {
                monitor.UnregisterControlChangeNotify(callback);
            }
        }
        catch
        {
            // Expected if endpoint disconnected or Audiosrv restarted.
        }

        try
        {
            Marshal.ReleaseComObject(monitor);
        }
        catch
        {
        }

        monitor = null;
        callback = null;
    }

    private void DispatchExternalVolumeChanged(ExternalAudioStateChange change)
    {
        if (_disposed)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (!_disposed)
            {
                ExternalVolumeChanged?.Invoke(change);
            }
        });
    }

    private void ScheduleEndpointNotificationRefresh()
    {
        if (_disposed || Interlocked.Exchange(ref _endpointRefreshPending, 1) != 0)
        {
            return;
        }

        try
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Thread.Sleep(150);
                    Interlocked.Exchange(ref _endpointRefreshPending, 0);

                    bool changed = false;
                    lock (_sync)
                    {
                        if (_disposed || !_monitoring)
                        {
                            return;
                        }

                        RefreshVolumeMonitorsUnsafe(out changed);
                        if (changed)
                        {
                            ReleaseCachedMetersUnsafe();
                            _cachedRenderId = null;
                            _cachedCaptureId = null;
                            _lastEndpointProbeUtc = DateTime.MinValue;
                        }
                    }

                    if (changed && !_disposed)
                    {
                        EndpointsChanged?.Invoke();
                    }
                }
                catch
                {
                    Interlocked.Exchange(ref _endpointRefreshPending, 0);
                }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _endpointRefreshPending, 0);
        }
    }

    private static int ScalarToPercent(float scalar)
    {
        if (!float.IsFinite(scalar))
        {
            return 0;
        }

        return (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100f);
    }

    public static ExternalAudioStateChange ParseVolumeNotification(
        AudioFlowKind flow,
        bool muted,
        float masterScalar,
        ReadOnlySpan<float> channelScalars)
    {
        int master = ScalarToPercent(masterScalar);
        if (flow == AudioFlowKind.Render && channelScalars.Length >= 2)
        {
            int left = ScalarToPercent(channelScalars[0]);
            int right = ScalarToPercent(channelScalars[1]);
            if (Math.Abs(left - right) <= 1)
            {
                return new ExternalAudioStateChange(flow, master, master, master, muted);
            }

            return new ExternalAudioStateChange(flow, (left + right) / 2, left, right, muted);
        }

        return new ExternalAudioStateChange(flow, master, master, master, muted);
    }

    private void ReleaseCachedMetersUnsafe()
    {
        if (_cachedRenderMeter is not null)
        {
            Marshal.ReleaseComObject(_cachedRenderMeter);
            _cachedRenderMeter = null;
        }

        if (_cachedCaptureMeter is not null)
        {
            Marshal.ReleaseComObject(_cachedCaptureMeter);
            _cachedCaptureMeter = null;
        }
    }

    public HeadsetConnectionSnapshot InspectConnection()
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            var capture = FindViperEndpoint(FlowCapture);

            uint mask = render?.FeatureMask ?? capture?.FeatureMask ?? XearPropertyKeys.DefaultViperV380FeatureMask;
            if (mask == 0)
            {
                mask = XearPropertyKeys.DefaultViperV380FeatureMask;
            }

            bool hasSidetone = false;
            if (render is not null && TryFindSidetoneSubunit(render.Id, out var probeMute, out var probeVol))
            {
                hasSidetone = true;
                if (probeMute is not null) Marshal.ReleaseComObject(probeMute);
                if (probeVol is not null) Marshal.ReleaseComObject(probeVol);
            }
            CaptureApoPlan? voipPlan = capture is not null && _systemIntegration is not null
                ? _systemIntegration.InspectCaptureVoipModes(capture.Id)
                : null;

            return new HeadsetConnectionSnapshot(
                RenderConnected: render is not null,
                CaptureConnected: capture is not null,
                HidConnected: false,
                RenderEndpoint: render,
                CaptureEndpoint: capture,
                HidDevicePath: null,
                Capabilities: XearDspCodec.DecodeFeatureMask(mask),
                CaptureVoipPlan: voipPlan,
                HasSidetoneControl: hasSidetone);
        }
    }

    public HardwareOperationResult ApplyProfile(HeadsetProfile profile)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            var capture = FindViperEndpoint(FlowCapture);

            if (render is null && capture is null)
            {
                return new HardwareOperationResult(false, "Patriot Viper V380 audio endpoints not detected.");
            }

            var errors = new List<string>();

            if (render is not null)
            {
                var renderBatch = XearDspCodec.BuildRenderPropertyBatch(profile);
                var renderBatchRes = WriteFxPropertiesBatchInternal(render.Id, renderBatch);
                if (!renderBatchRes.Success)
                {
                    errors.Add($"Render DSP: {renderBatchRes.Message}");
                }

                var surRes = SetVirtualSurroundInternal(render.Id, profile.Speaker.VirtualSurround71);
                if (!surRes.Success)
                {
                    errors.Add($"7.1 Surround: {surRes.Message}");
                }

                var volRes = SetSpeakerVolumeInternal(render.Id, profile.Speaker.LeftVolume, profile.Speaker.RightVolume, profile.Speaker.Muted);
                if (!volRes.Success)
                {
                    errors.Add($"Speaker volume: {volRes.Message}");
                }

                if (TryFindSidetoneSubunit(render.Id, out var muteSub, out var volSub))
                {
                    var stRes = ApplySidetoneSubunits(muteSub, volSub, profile.Microphone.SidetoneEnabled, profile.Microphone.SidetoneVolume);
                    if (!stRes.Success)
                    {
                        errors.Add($"Sidetone: {stRes.Message}");
                    }
                }
            }

            if (capture is not null)
            {
                var captureBatch = XearDspCodec.BuildCapturePropertyBatch(profile);
                var captureBatchRes = WriteFxPropertiesBatchInternal(capture.Id, captureBatch);
                if (!captureBatchRes.Success)
                {
                    errors.Add($"Capture DSP: {captureBatchRes.Message}");
                }

                var micVolRes = SetMicrophoneVolumeInternal(capture.Id, profile.Microphone.Volume, profile.Microphone.Muted);
                if (!micVolRes.Success)
                {
                    errors.Add($"Mic volume: {micVolRes.Message}");
                }
            }

            return errors.Count == 0
                ? new HardwareOperationResult(true, "Full DSP profile applied.")
                : new HardwareOperationResult(false, string.Join("; ", errors.Take(3)));
        }
    }

    public HardwareOperationResult SetSpeakerVolume(int leftPercent, int rightPercent, bool muted)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            return render is null
                ? new HardwareOperationResult(false, "Speaker endpoint unavailable.")
                : SetSpeakerVolumeInternal(render.Id, leftPercent, rightPercent, muted);
        }
    }

    public HardwareOperationResult SetMicrophoneVolume(int percent, bool muted)
    {
        lock (_sync)
        {
            var capture = FindViperEndpoint(FlowCapture);
            return capture is null
                ? new HardwareOperationResult(false, "Microphone endpoint unavailable.")
                : SetMicrophoneVolumeInternal(capture.Id, percent, muted);
        }
    }

    public HardwareOperationResult SetSidetone(bool enabled, int volumePercent)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            if (render is null)
            {
                return new HardwareOperationResult(false, "Speaker endpoint unavailable.");
            }

            if (!TryFindSidetoneSubunit(render.Id, out var muteSub, out var volSub))
            {
                return new HardwareOperationResult(false, "Hardware sidetone subunit not exposed by driver topology.");
            }

            return ApplySidetoneSubunits(muteSub, volSub, enabled, volumePercent);
        }
    }

    public HardwareOperationResult SetVirtualSurround71(bool enabled)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            return render is null
                ? new HardwareOperationResult(false, "Speaker endpoint unavailable.")
                : SetVirtualSurroundInternal(render.Id, enabled);
        }
    }

    public bool? GetVirtualSurround71()
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            if (render is null)
            {
                return null;
            }

            return TryQueryVirtualSurround(render.Id, out bool state) ? state : null;
        }
    }

    public HardwareOperationResult SetRenderProperty(AudioPropertyKey key, uint value)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            return render is null
                ? new HardwareOperationResult(false, "Speaker endpoint unavailable.")
                : WriteFxPropertyInternal(render.Id, key, value);
        }
    }

    public HardwareOperationResult SetRenderProperties(IReadOnlyList<XearPropertyWrite> writes)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            return render is null
                ? new HardwareOperationResult(false, "Speaker endpoint unavailable.")
                : WriteFxPropertiesBatchInternal(render.Id, writes);
        }
    }

    public HardwareOperationResult SetCaptureProperty(AudioPropertyKey key, uint value)
    {
        lock (_sync)
        {
            var capture = FindViperEndpoint(FlowCapture);
            return capture is null
                ? new HardwareOperationResult(false, "Microphone endpoint unavailable.")
                : WriteFxPropertyInternal(capture.Id, key, value);
        }
    }

    public HardwareOperationResult SetCaptureProperties(IReadOnlyList<XearPropertyWrite> writes)
    {
        lock (_sync)
        {
            var capture = FindViperEndpoint(FlowCapture);
            return capture is null
                ? new HardwareOperationResult(false, "Microphone endpoint unavailable.")
                : WriteFxPropertiesBatchInternal(capture.Id, writes);
        }
    }

    public uint? ReadRenderProperty(AudioPropertyKey key)
    {
        lock (_sync)
        {
            var render = FindViperEndpoint(FlowRender);
            return render is null ? null : ReadFxPropertyInternal(render.Id, FlowRender, key);
        }
    }

    public uint? ReadCaptureProperty(AudioPropertyKey key)
    {
        lock (_sync)
        {
            var capture = FindViperEndpoint(FlowCapture);
            return capture is null ? null : ReadFxPropertyInternal(capture.Id, FlowCapture, key);
        }
    }

    public PeakMeterSnapshot ReadPeakMeters()
    {
        if (_disposed)
        {
            return default;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return default;
            }
            if ((DateTime.UtcNow - _lastEndpointProbeUtc).TotalSeconds >= 5 || (_cachedRenderId is null && _cachedCaptureId is null))
            {
                string? nextRender = FindViperEndpoint(FlowRender)?.Id;
                string? nextCapture = FindViperEndpoint(FlowCapture)?.Id;

                if (!string.Equals(nextRender, _cachedRenderId, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cachedRenderMeter is not null) { Marshal.ReleaseComObject(_cachedRenderMeter); _cachedRenderMeter = null; }
                    _cachedRenderId = nextRender;
                }

                if (!string.Equals(nextCapture, _cachedCaptureId, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cachedCaptureMeter is not null) { Marshal.ReleaseComObject(_cachedCaptureMeter); _cachedCaptureMeter = null; }
                    _cachedCaptureId = nextCapture;
                }

                _lastEndpointProbeUtc = DateTime.UtcNow;
            }

            float spkL = 0f, spkR = 0f, mic = 0f;
            try
            {
                if (_cachedRenderId is not null)
                {
                    _cachedRenderMeter ??= ActivateMeter(_cachedRenderId);
                    if (_cachedRenderMeter is not null)
                    {
                        (spkL, spkR) = SampleMeter(_cachedRenderMeter, stereo: true);
                    }
                }

                if (_cachedCaptureId is not null)
                {
                    _cachedCaptureMeter ??= ActivateMeter(_cachedCaptureId);
                    if (_cachedCaptureMeter is not null)
                    {
                        (mic, _) = SampleMeter(_cachedCaptureMeter, stereo: false);
                    }
                }
            }
            catch
            {
                ReleaseCachedMetersUnsafe();
                _cachedRenderId = null;
                _cachedCaptureId = null;
                _lastEndpointProbeUtc = DateTime.MinValue;
            }

            return new PeakMeterSnapshot(spkL, spkR, mic);
        }
    }

    public LiveProbeReport RunNonDestructiveProbe()
    {
        lock (_sync)
        {
            var connection = InspectConnection();
            var renderFx = connection.RenderEndpoint is not null
                ? ReadRegistryFxSnapshot("Render", connection.RenderEndpoint.Id)
                : new Dictionary<string, string>();
            var captureFx = connection.CaptureEndpoint is not null
                ? ReadRegistryFxSnapshot("Capture", connection.CaptureEndpoint.Id)
                : new Dictionary<string, string>();

            bool? surroundState = connection.RenderEndpoint is not null && TryQueryVirtualSurround(connection.RenderEndpoint.Id, out bool s)
                ? s
                : null;

            bool renderVerified = false;
            bool captureVerified = false;
            string verifyNote = "Endpoints unavailable";

            if (connection.RenderEndpoint is not null)
            {
                // Non-destructive round-trip test on EQ Band 10: read -> toggle -> readback -> restore exact value
                var testKey = XearPropertyKeys.EqBand(9);
                uint original = ReadFxPropertyInternal(connection.RenderEndpoint.Id, FlowRender, testKey) ?? 0u;
                uint probeValue = original == 0u ? 1u : 0u;

                var writeRes = WriteFxPropertyInternal(connection.RenderEndpoint.Id, testKey, probeValue);
                uint? readBack = ReadFxPropertyInternal(connection.RenderEndpoint.Id, FlowRender, testKey);
                WriteFxPropertyInternal(connection.RenderEndpoint.Id, testKey, original);

                renderVerified = writeRes.Success && readBack == probeValue;
            }

            if (connection.CaptureEndpoint is not null)
            {
                // Non-destructive round-trip test on Magic Voice Mode: read -> toggle -> readback -> restore exact value
                var testKey = XearPropertyKeys.MagicVoiceMode;
                uint original = ReadFxPropertyInternal(connection.CaptureEndpoint.Id, FlowCapture, testKey) ?? 0u;
                uint probeValue = original == 0u ? 1u : 0u;

                var writeRes = WriteFxPropertyInternal(connection.CaptureEndpoint.Id, testKey, probeValue);
                uint? readBack = ReadFxPropertyInternal(connection.CaptureEndpoint.Id, FlowCapture, testKey);
                WriteFxPropertyInternal(connection.CaptureEndpoint.Id, testKey, original);

                captureVerified = writeRes.Success && readBack == probeValue;
            }

            bool writeVerified = renderVerified && (connection.CaptureEndpoint is null || captureVerified);
            verifyNote = $"IPolicyConfigVista RenderWrite={renderVerified}, CaptureWrite={captureVerified}";

            string summary = $"Render={connection.RenderConnected}, Capture={connection.CaptureConnected}, " +
                             $"Mask=0x{connection.Capabilities.RawMask:X8}, 7.1={surroundState?.ToString() ?? "n/a"}, {verifyNote}";

            return new LiveProbeReport(connection, renderFx, captureFx, surroundState, writeVerified, summary);
        }
    }

    private AudioEndpointInfo? FindViperEndpoint(int flow)
    {
        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return null;
        }

        try
        {
            int hr = enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out var collection);
            if (hr != 0 || collection is null)
            {
                return null;
            }

            try
            {
                collection.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var device) != 0 || device is null)
                    {
                        continue;
                    }

                    try
                    {
                        if (device.GetId(out string endpointId) != 0 || string.IsNullOrWhiteSpace(endpointId))
                        {
                            continue;
                        }

                        string friendlyName = ReadDeviceStringProperty(device, CoreAudioGuids.DeviceFriendlyName) ?? string.Empty;
                        string instanceId = ReadDeviceStringProperty(device, CoreAudioGuids.DeviceInstanceId) ?? string.Empty;

                        bool matchesHardware = instanceId.Contains(XearPropertyKeys.UsbHardwareIdFragment, StringComparison.OrdinalIgnoreCase);
                        bool matchesName = friendlyName.Contains("Viper", StringComparison.OrdinalIgnoreCase) &&
                                           friendlyName.Contains("V380", StringComparison.OrdinalIgnoreCase);

                        if (!matchesHardware && !matchesName)
                        {
                            continue;
                        }

                        uint featureMask = ReadFxPropertyInternal(endpointId, flow, XearPropertyKeys.FeatureMaskPrimary) ?? 0u;
                        return new AudioEndpointInfo(endpointId, friendlyName, true, featureMask);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }

        return null;
    }

    private static HardwareOperationResult WriteFxPropertyInternal(string endpointId, AudioPropertyKey key, uint value)
    {
        var policy = CreatePolicyConfig();
        if (policy is null)
        {
            return new HardwareOperationResult(false, "Unable to create IPolicyConfigVista COM object.");
        }

        try
        {
            var nativeKey = new NativePropertyKey(key.FormatId, key.PropertyId);
            var variant = NativePropVariant.FromUInt32(value);
            int hr = policy.SetPropertyValue(endpointId, 1, ref nativeKey, ref variant);
            return hr >= 0
                ? new HardwareOperationResult(true, "OK")
                : new HardwareOperationResult(false, $"HRESULT 0x{hr:X8}");
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, ex.Message);
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
    }

    private static HardwareOperationResult WriteFxPropertiesBatchInternal(string endpointId, IReadOnlyList<XearPropertyWrite> writes)
    {
        if (writes.Count == 0)
        {
            return new HardwareOperationResult(true, "OK");
        }

        var policy = CreatePolicyConfig();
        if (policy is null)
        {
            return new HardwareOperationResult(false, "Unable to create IPolicyConfigVista COM object.");
        }

        try
        {
            List<string>? errors = null;
            for (int i = 0; i < writes.Count; i++)
            {
                var item = writes[i];
                var nativeKey = new NativePropertyKey(item.Key.FormatId, item.Key.PropertyId);
                var variant = NativePropVariant.FromUInt32(item.Value);
                int hr = policy.SetPropertyValue(endpointId, 1, ref nativeKey, ref variant);
                if (hr < 0)
                {
                    errors ??= [];
                    if (errors.Count < 3)
                    {
                        errors.Add($"{item.Key.ToRegistryValueName()} (0x{hr:X8})");
                    }
                }
            }

            return errors is null
                ? new HardwareOperationResult(true, "OK")
                : new HardwareOperationResult(false, string.Join("; ", errors));
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, ex.Message);
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
    }

    private static uint? ReadFxPropertyInternal(string endpointId, int flow, AudioPropertyKey key)
    {
        var policy = CreatePolicyConfig();
        if (policy is not null)
        {
            try
            {
                var nativeKey = new NativePropertyKey(key.FormatId, key.PropertyId);
                int hr = policy.GetPropertyValue(endpointId, 1, ref nativeKey, out var variant);
                if (hr >= 0)
                {
                    try
                    {
                        if (variant.Vt == NativePropVariant.VtUi4 || variant.Vt == NativePropVariant.VtI4)
                        {
                            return variant.UIntValue;
                        }
                    }
                    finally
                    {
                        NativeOle32.PropVariantClear(ref variant);
                    }
                }
            }
            catch
            {
                // Fall back to direct read-only Registry inspection below.
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
        }

        return ReadFxPropertyFromRegistry(flow == FlowRender ? "Render" : "Capture", endpointId, key);
    }

    private static uint? ReadFxPropertyFromRegistry(string flowName, string endpointId, AudioPropertyKey key)
    {
        string? guidSegment = ExtractEndpointGuid(endpointId);
        if (guidSegment is null)
        {
            return null;
        }

        string subKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\{flowName}\{guidSegment}\FxProperties";
        using var regKey = Registry.LocalMachine.OpenSubKey(subKey, writable: false);
        if (regKey is null)
        {
            return null;
        }

        object? raw = regKey.GetValue(key.ToRegistryValueName());
        return raw switch
        {
            int i => unchecked((uint)i),
            uint u => u,
            long l => unchecked((uint)l),
            _ => null
        };
    }

    private static Dictionary<string, string> ReadRegistryFxSnapshot(string flowName, string endpointId)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? guidSegment = ExtractEndpointGuid(endpointId);
        if (guidSegment is null)
        {
            return result;
        }

        string subKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\{flowName}\{guidSegment}\FxProperties";
        using var regKey = Registry.LocalMachine.OpenSubKey(subKey, writable: false);
        if (regKey is null)
        {
            return result;
        }

        foreach (string name in regKey.GetValueNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            object? val = regKey.GetValue(name);
            result[name] = val switch
            {
                string[] arr => string.Join(", ", arr),
                int i => $"{unchecked((uint)i)} (0x{unchecked((uint)i):X8})",
                _ => val?.ToString() ?? string.Empty
            };
        }

        return result;
    }

    private HardwareOperationResult SetVirtualSurroundInternal(string renderEndpointId, bool enabled)
    {
        if (!TryLocateVirtualSurroundNode(renderEndpointId, out string? adapterDeviceId, out uint nodeId))
        {
            return new HardwareOperationResult(false, "Xear Surround Headphone topology node not found.");
        }

        uint value = enabled ? 1u : 0u;
        if (adapterDeviceId is not null && InvokeKsNodeProperty(adapterDeviceId, nodeId, KsPropertyTypeSetTopology, ref value))
        {
            return new HardwareOperationResult(true, "7.1 Virtual Surround updated via adapter topology.");
        }

        if (InvokeKsNodeProperty(renderEndpointId, nodeId, KsPropertyTypeSetTopology, ref value))
        {
            return new HardwareOperationResult(true, "7.1 Virtual Surround updated via endpoint.");
        }

        return new HardwareOperationResult(false, "IKsControl::KsProperty SET rejected by driver.");
    }

    private bool TryQueryVirtualSurround(string renderEndpointId, out bool enabled)
    {
        enabled = false;
        if (!TryLocateVirtualSurroundNode(renderEndpointId, out string? adapterDeviceId, out uint nodeId))
        {
            return false;
        }

        uint value = 0;
        if (adapterDeviceId is not null && InvokeKsNodeProperty(adapterDeviceId, nodeId, KsPropertyTypeGetTopology, ref value))
        {
            enabled = value != 0;
            return true;
        }

        if (InvokeKsNodeProperty(renderEndpointId, nodeId, KsPropertyTypeGetTopology, ref value))
        {
            enabled = value != 0;
            return true;
        }

        return false;
    }

    private static bool InvokeKsNodeProperty(string deviceId, uint nodeId, uint flags, ref uint data)
    {
        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return false;
        }

        try
        {
            if (enumerator.GetDevice(deviceId, out var device) != 0 || device is null)
            {
                return false;
            }

            try
            {
                Guid ksIid = CoreAudioGuids.IidKsControl;
                if (device.Activate(ref ksIid, ClsCtxAll, IntPtr.Zero, out object rawKs) != 0 || rawKs is not IKsControlCom ksControl)
                {
                    return false;
                }

                try
                {
                    var prop = new KsNodeProperty
                    {
                        Set = XearPropertyKeys.KsPropSetIdAudio,
                        Id = XearPropertyKeys.KsPropertyVirtualSurroundId,
                        Flags = flags,
                        NodeId = nodeId,
                        Reserved = 0
                    };

                    int hr = ksControl.KsProperty(
                        ref prop,
                        (uint)Marshal.SizeOf<KsNodeProperty>(),
                        ref data,
                        sizeof(uint),
                        out _);

                    return hr >= 0;
                }
                finally
                {
                    Marshal.ReleaseComObject(ksControl);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private static bool TryLocateVirtualSurroundNode(string renderEndpointId, out string? adapterDeviceId, out uint nodeId)
    {
        adapterDeviceId = null;
        nodeId = 0;

        var adapterTopo = OpenAdapterTopology(renderEndpointId, out adapterDeviceId);
        if (adapterTopo is null)
        {
            return false;
        }

        try
        {
            adapterTopo.GetSubunitCount(out uint subunitCount);
            for (uint i = 0; i < subunitCount; i++)
            {
                if (adapterTopo.GetSubunit(i, out object rawSubunit) != 0 || rawSubunit is null)
                {
                    continue;
                }

                try
                {
                    if (rawSubunit is ITopologyPartCom part &&
                        part.GetSubType(out Guid subType) == 0 &&
                        part.GetLocalId(out uint localId) == 0)
                    {
                        part.GetName(out string name);
                        bool matchesDevSpecificName =
                            subType == XearPropertyKeys.KsNodeTypeDevSpecific &&
                            !string.IsNullOrWhiteSpace(name) &&
                            name.Contains("Xear Surround", StringComparison.OrdinalIgnoreCase);

                        if (matchesDevSpecificName || subType == XearPropertyKeys.XearSurroundHeadphoneNodeSubtype)
                        {
                            nodeId = localId & 0xFFFFu;
                            return true;
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(rawSubunit);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(adapterTopo);
        }

        return false;
    }

    private static bool TryFindSidetoneSubunit(
        string renderEndpointId,
        out ISubunitMuteCom? muteControl,
        out ISubunitVolumeCom? volumeControl)
    {
        muteControl = null;
        volumeControl = null;

        var adapterTopo = OpenAdapterTopology(renderEndpointId, out _);
        if (adapterTopo is null)
        {
            return false;
        }

        try
        {
            // Language-independent graph traversal on CM6533 GlobalTopo:
            // Mic Connector -> Sidetone Volume (KSNODETYPE_VOLUME) -> Sidetone Mute (KSNODETYPE_MUTE) -> SUM (KSNODETYPE_SUM)
            adapterTopo.GetSubunitCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (adapterTopo.GetSubunit(i, out object raw) != 0 || raw is null)
                {
                    continue;
                }

                try
                {
                    if (raw is not ITopologyPartCom sumPart ||
                        sumPart.GetSubType(out Guid sumType) != 0 ||
                        sumType != XearPropertyKeys.KsNodeTypeSum)
                    {
                        continue;
                    }

                    if (sumPart.EnumPartsIncoming(out var sumInputs) != 0 || sumInputs is null)
                    {
                        continue;
                    }

                    try
                    {
                        sumInputs.GetCount(out uint inCount);
                        for (uint j = 0; j < inCount; j++)
                        {
                            if (sumInputs.GetPart(j, out var inPart) != 0 || inPart is null)
                            {
                                continue;
                            }

                            try
                            {
                                if (inPart.GetSubType(out Guid inType) != 0 || inType != XearPropertyKeys.KsNodeTypeMute)
                                {
                                    continue;
                                }

                                Guid muteIid = CoreAudioGuids.IidAudioMute;
                                if (inPart.Activate(ClsCtxAll, ref muteIid, out object mObj) == 0 && mObj is ISubunitMuteCom m)
                                {
                                    muteControl = m;
                                }

                                if (inPart.EnumPartsIncoming(out var muteInputs) == 0 && muteInputs is not null)
                                {
                                    try
                                    {
                                        muteInputs.GetCount(out uint mCount);
                                        for (uint k = 0; k < mCount; k++)
                                        {
                                            if (muteInputs.GetPart(k, out var volPart) != 0 || volPart is null)
                                            {
                                                continue;
                                            }

                                            try
                                            {
                                                if (volPart.GetSubType(out Guid vType) == 0 && vType == XearPropertyKeys.KsNodeTypeVolume)
                                                {
                                                    Guid volIid = CoreAudioGuids.IidAudioVolumeLevel;
                                                    if (volPart.Activate(ClsCtxAll, ref volIid, out object vObj) == 0 && vObj is ISubunitVolumeCom v)
                                                    {
                                                        volumeControl = v;
                                                        break;
                                                    }
                                                }
                                            }
                                            finally
                                            {
                                                Marshal.ReleaseComObject(volPart);
                                            }
                                        }
                                    }
                                    finally
                                    {
                                        Marshal.ReleaseComObject(muteInputs);
                                    }
                                }

                                if (muteControl is not null || volumeControl is not null)
                                {
                                    return true;
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(inPart);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(sumInputs);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(raw);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(adapterTopo);
        }

        return muteControl is not null || volumeControl is not null;
    }

    private static HardwareOperationResult ApplySidetoneSubunits(
        ISubunitMuteCom? muteSub,
        ISubunitVolumeCom? volSub,
        bool enabled,
        int volumePercent)
    {
        Guid ctx = AppVolumeEventContext;
        try
        {
            if (muteSub is not null)
            {
                int muteHr = muteSub.SetMute(!enabled, ref ctx);
                if (muteHr < 0)
                {
                    return new HardwareOperationResult(false, $"Sidetone SetMute HRESULT 0x{muteHr:X8}");
                }
            }

            if (volSub is not null)
            {
                int rangeHr = volSub.GetLevelRange(0, out float minDb, out float maxDb, out _);
                if (rangeHr < 0)
                {
                    return new HardwareOperationResult(false, $"Sidetone GetLevelRange HRESULT 0x{rangeHr:X8}");
                }

                float ratio = Math.Clamp(volumePercent, 0, 100) / 100f;
                float targetDb = minDb + (maxDb - minDb) * ratio;
                int volHr = volSub.SetLevelUniform(targetDb, ref ctx);
                if (volHr < 0)
                {
                    return new HardwareOperationResult(false, $"Sidetone SetLevelUniform HRESULT 0x{volHr:X8}");
                }
            }

            return new HardwareOperationResult(true, "Sidetone updated.");
        }
        finally
        {
            if (muteSub is not null) Marshal.ReleaseComObject(muteSub);
            if (volSub is not null) Marshal.ReleaseComObject(volSub);
        }
    }

    private static ITopologyCom? OpenAdapterTopology(string endpointId, out string? adapterDeviceId)
    {
        adapterDeviceId = null;
        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return null;
        }

        try
        {
            if (enumerator.GetDevice(endpointId, out var device) != 0 || device is null)
            {
                return null;
            }

            try
            {
                Guid topoIid = CoreAudioGuids.IidDeviceTopology;
                if (device.Activate(ref topoIid, ClsCtxAll, IntPtr.Zero, out object rawTopo) != 0 || rawTopo is not ITopologyCom epTopo)
                {
                    return null;
                }

                try
                {
                    if (epTopo.GetConnector(0, out var conn) != 0 || conn is null)
                    {
                        return null;
                    }

                    try
                    {
                        if (conn.GetConnectedTo(out var remoteConn) != 0 || remoteConn is null)
                        {
                            return null;
                        }

                        try
                        {
                            if (remoteConn is not ITopologyPartCom remotePart || remotePart.GetTopologyObject(out var adapterTopo) != 0 || adapterTopo is null)
                            {
                                return null;
                            }

                            adapterTopo.GetDeviceId(out adapterDeviceId);
                            return adapterTopo;
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(remoteConn);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(conn);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(epTopo);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private static HardwareOperationResult SetSpeakerVolumeInternal(string endpointId, int leftPercent, int rightPercent, bool muted)
    {
        return WithEndpointVolume(endpointId, vol =>
        {
            Guid ctx = AppVolumeEventContext;
            float left = Math.Clamp(leftPercent, 0, 100) / 100f;
            float right = Math.Clamp(rightPercent, 0, 100) / 100f;

            int muteHr = vol.SetMute(muted, ref ctx);
            if (muteHr < 0)
            {
                return new HardwareOperationResult(false, $"SetMute HRESULT 0x{muteHr:X8}");
            }

            if (vol.GetChannelCount(out uint chCount) >= 0 && chCount >= 2)
            {
                if (Math.Abs(left - right) < 0.005f)
                {
                    // Set every channel explicitly so re-linking after unlinking resets Core Audio's relative balance ratio
                    for (uint ch = 0; ch < chCount; ch++)
                    {
                        int chHr = vol.SetChannelVolumeLevelScalar(ch, left, ref ctx);
                        if (chHr < 0)
                        {
                            return new HardwareOperationResult(false, $"SetChannelVolumeLevelScalar({ch}) HRESULT 0x{chHr:X8}");
                        }
                    }

                    return new HardwareOperationResult(true, "OK");
                }

                float center = (left + right) / 2f;
                for (uint ch = 0; ch < chCount; ch++)
                {
                    // Stereo (0=L, 1=R) and 7.1 (0=FL, 1=FR, 2=FC, 3=LFE, 4=BL, 5=BR, 6=SL, 7=SR)
                    float target = ch switch
                    {
                        0 or 4 or 6 => left,
                        1 or 5 or 7 => right,
                        _ => center
                    };
                    int chHr = vol.SetChannelVolumeLevelScalar(ch, target, ref ctx);
                    if (chHr < 0)
                    {
                        return new HardwareOperationResult(false, $"SetChannelVolumeLevelScalar({ch}) HRESULT 0x{chHr:X8}");
                    }
                }

                return new HardwareOperationResult(true, "OK");
            }

            int masterHr = vol.SetMasterVolumeLevelScalar((left + right) / 2f, ref ctx);
            return masterHr >= 0
                ? new HardwareOperationResult(true, "OK")
                : new HardwareOperationResult(false, $"SetMasterVolumeLevelScalar HRESULT 0x{masterHr:X8}");
        });
    }

    private static HardwareOperationResult SetMicrophoneVolumeInternal(string endpointId, int percent, bool muted)
    {
        return WithEndpointVolume(endpointId, vol =>
        {
            Guid ctx = AppVolumeEventContext;
            int muteHr = vol.SetMute(muted, ref ctx);
            if (muteHr < 0)
            {
                return new HardwareOperationResult(false, $"Mic SetMute HRESULT 0x{muteHr:X8}");
            }

            int volHr = vol.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref ctx);
            return volHr >= 0
                ? new HardwareOperationResult(true, "OK")
                : new HardwareOperationResult(false, $"Mic SetMasterVolumeLevelScalar HRESULT 0x{volHr:X8}");
        });
    }

    private static HardwareOperationResult WithEndpointVolume(string endpointId, Func<IEndpointVolumeCom, HardwareOperationResult> action)
    {
        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return new HardwareOperationResult(false, "Unable to create Core Audio device enumerator.");
        }

        try
        {
            if (enumerator.GetDevice(endpointId, out var device) != 0 || device is null)
            {
                return new HardwareOperationResult(false, "Audio endpoint could not be opened.");
            }

            try
            {
                Guid volIid = CoreAudioGuids.IidEndpointVolume;
                if (device.Activate(ref volIid, ClsCtxAll, IntPtr.Zero, out object rawVol) != 0 || rawVol is not IEndpointVolumeCom vol)
                {
                    return new HardwareOperationResult(false, "IAudioEndpointVolume activation failed.");
                }

                try
                {
                    return action(vol);
                }
                finally
                {
                    Marshal.ReleaseComObject(vol);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, ex.Message);
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private static IMeterInfoCom? ActivateMeter(string endpointId)
    {
        var enumerator = CreateDeviceEnumerator();
        if (enumerator is null)
        {
            return null;
        }

        try
        {
            if (enumerator.GetDevice(endpointId, out var device) < 0 || device is null)
            {
                return null;
            }

            try
            {
                Guid meterIid = CoreAudioGuids.IidMeterInformation;
                if (device.Activate(ref meterIid, ClsCtxAll, IntPtr.Zero, out object rawMeter) >= 0 && rawMeter is IMeterInfoCom meter)
                {
                    return meter;
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }

        return null;
    }

    private static (float Left, float Right) SampleMeter(IMeterInfoCom meter, bool stereo)
    {
        if (stereo && meter.GetMeteringChannelCount(out uint count) >= 0 && count >= 2)
        {
            int chCount = (int)Math.Min(count, 16u);
            float[] peaks = new float[chCount];
            if (meter.GetChannelsPeakValues(chCount, peaks) >= 0)
            {
                float l = Math.Clamp(peaks[0], 0f, 1f);
                float r = Math.Clamp(peaks[1], 0f, 1f);
                if (l > 0f || r > 0f)
                {
                    return (l, r);
                }
            }
        }

        if (meter.GetPeakValue(out float peak) >= 0)
        {
            float clamped = Math.Clamp(peak, 0f, 1f);
            return (clamped, clamped);
        }

        return (0f, 0f);
    }

    private static string? ReadDeviceStringProperty(IAudioDevice device, NativePropertyKey key)
    {
        if (device.OpenPropertyStore(StgmRead, out var store) != 0 || store is null)
        {
            return null;
        }

        try
        {
            var localKey = key;
            if (store.GetValue(ref localKey, out var variant) != 0)
            {
                return null;
            }

            try
            {
                return variant.Vt == NativePropVariant.VtLpWstr && variant.PointerValue != IntPtr.Zero
                    ? Marshal.PtrToStringUni(variant.PointerValue)
                    : null;
            }
            finally
            {
                NativeOle32.PropVariantClear(ref variant);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static IAudioDeviceEnumerator? CreateDeviceEnumerator()
    {
        Type? type = Type.GetTypeFromCLSID(CoreAudioGuids.ClsidDeviceEnumerator);
        return type is null ? null : Activator.CreateInstance(type) as IAudioDeviceEnumerator;
    }

    private static IPolicyConfigVistaCom? CreatePolicyConfig()
    {
        Type? type = Type.GetTypeFromCLSID(CoreAudioGuids.ClsidPolicyConfigVista);
        return type is null ? null : Activator.CreateInstance(type) as IPolicyConfigVistaCom;
    }

    public IReadOnlyList<string> InspectRenderTopologyDiagnostics()
    {
        lock (_sync)
        {
            var lines = new List<string>();
            var render = FindViperEndpoint(FlowRender);
            if (render is null)
            {
                lines.Add("Render endpoint not found.");
                return lines;
            }

            var topo = OpenAdapterTopology(render.Id, out string? adapterId);
            lines.Add($"AdapterId={adapterId ?? "null"}, TopoOpened={topo is not null}");
            if (topo is null)
            {
                return lines;
            }

            try
            {
                topo.GetSubunitCount(out uint count);
                lines.Add($"SubunitCount={count}");
                for (uint i = 0; i < count; i++)
                {
                    if (topo.GetSubunit(i, out object raw) != 0 || raw is null)
                    {
                        continue;
                    }

                    try
                    {
                        if (raw is ITopologyPartCom part)
                        {
                            part.GetName(out string name);
                            part.GetLocalId(out uint lid);
                            part.GetSubType(out Guid subType);
                            string incoming = DescribeLinkedParts(part, incoming: true);
                            string outgoing = DescribeLinkedParts(part, incoming: false);
                            lines.Add($"  Sub[{i}] lid=0x{lid:X8} (node={lid & 0xFFFF}) subType={subType} name='{name}' in=[{incoming}] out=[{outgoing}]");
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(raw);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(topo);
            }

            return lines;
        }
    }

    private static string DescribeLinkedParts(ITopologyPartCom part, bool incoming)
    {
        int hr = incoming ? part.EnumPartsIncoming(out var list) : part.EnumPartsOutgoing(out list);
        if (hr != 0 || list is null) return "";
        try
        {
            list.GetCount(out uint c);
            var items = new List<string>();
            for (uint k = 0; k < c; k++)
            {
                if (list.GetPart(k, out var p) == 0 && p is not null)
                {
                    try
                    {
                        p.GetName(out string n);
                        p.GetLocalId(out uint id);
                        p.GetSubType(out Guid st);
                        items.Add($"{n}(0x{id:X})");
                    }
                    finally { Marshal.ReleaseComObject(p); }
                }
            }
            return string.Join(",", items);
        }
        finally { Marshal.ReleaseComObject(list); }
    }

    public static string? ExtractEndpointGuid(string endpointId)
    {
        if (string.IsNullOrWhiteSpace(endpointId))
        {
            return null;
        }

        int dotIndex = endpointId.LastIndexOf('.');
        return dotIndex >= 0 && dotIndex + 1 < endpointId.Length
            ? endpointId[(dotIndex + 1)..]
            : endpointId;
    }

    public void Dispose()
    {
        _micMonitor.Dispose();
        MonitoringHandles handles;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _monitoring = false;
            handles = DetachMonitoringUnsafe();
            ReleaseCachedMetersUnsafe();
        }

        ReleaseMonitoringHandles(handles);
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class EndpointVolumeCallback(AudioFlowKind flow, Action<ExternalAudioStateChange> onExternalChange)
        : IEndpointVolumeCallbackCom
    {
        public int OnNotify(IntPtr pNotify)
        {
            if (pNotify == IntPtr.Zero)
            {
                return 0;
            }

            try
            {
                Guid ctx = Marshal.PtrToStructure<Guid>(pNotify);
                if (ctx == AppVolumeEventContext)
                {
                    return 0;
                }

                bool muted = Marshal.ReadInt32(pNotify, 16) != 0;
                float master = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(pNotify, 20));
                int channelCount = Math.Clamp(Marshal.ReadInt32(pNotify, 24), 0, 16);

                Span<float> channels = stackalloc float[channelCount];
                for (int i = 0; i < channelCount; i++)
                {
                    channels[i] = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(pNotify, 28 + (i * 4)));
                }

                var change = ParseVolumeNotification(flow, muted, master, channels);
                onExternalChange(change);
            }
            catch
            {
                // Never propagate managed exceptions across a Core Audio COM callback boundary.
            }

            return 0;
        }
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class EndpointNotificationClient(Action onEndpointsChanged) : IMMNotificationClientCom
    {
        public int OnDeviceStateChanged(string? deviceId, uint newState)
        {
            try { onEndpointsChanged(); } catch { }
            return 0;
        }

        public int OnDeviceAdded(string? deviceId)
        {
            try { onEndpointsChanged(); } catch { }
            return 0;
        }

        public int OnDeviceRemoved(string? deviceId)
        {
            try { onEndpointsChanged(); } catch { }
            return 0;
        }

        public int OnDefaultDeviceChanged(int dataFlow, int role, string? defaultDeviceId) => 0;

        public int OnPropertyValueChanged(string? deviceId, NativePropertyKey key) => 0;
    }
}
