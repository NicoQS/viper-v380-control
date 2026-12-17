using ViperV380.Core.Diagnostics;
using ViperV380.Core.Models;
using ViperV380.Core.Protocols;

namespace ViperV380.Core.Abstractions;

public sealed record AudioEndpointInfo(
    string Id,
    string FriendlyName,
    bool IsActive,
    uint FeatureMask);

public sealed record HeadsetConnectionSnapshot(
    bool RenderConnected,
    bool CaptureConnected,
    bool HidConnected,
    AudioEndpointInfo? RenderEndpoint,
    AudioEndpointInfo? CaptureEndpoint,
    string? HidDevicePath,
    XearFeatureCapabilities Capabilities,
    CaptureApoPlan? CaptureVoipPlan,
    bool HasSidetoneControl);

public readonly record struct PeakMeterSnapshot(float SpeakerLeft, float SpeakerRight, float Microphone);

public enum AudioFlowKind
{
    Render,
    Capture
}

public sealed record ExternalAudioStateChange(
    AudioFlowKind Flow,
    int MasterVolumePercent,
    int LeftVolumePercent,
    int RightVolumePercent,
    bool Muted);

public sealed record HardwareOperationResult(bool Success, string Message);

public sealed record LiveProbeReport(
    HeadsetConnectionSnapshot Connection,
    IReadOnlyDictionary<string, string> RenderFxSnapshot,
    IReadOnlyDictionary<string, string> CaptureFxSnapshot,
    bool? Surround71CurrentState,
    bool WriteReadbackVerified,
    string Summary);

public interface IConfigStore
{
    string ConfigFilePath { get; }
    AppConfig Load();
    void Save(AppConfig config);
    string ExportProfileJson(HeadsetProfile profile);
    HeadsetProfile ImportProfileJson(string json);
}

public interface IAudioDspPort : IDisposable
{
    event Action<ExternalAudioStateChange>? ExternalVolumeChanged;
    event Action? EndpointsChanged;
    event Action<bool>? MicMonitorStateChanged;

    bool IsMicMonitorActive { get; }
    HardwareOperationResult SetMicMonitorEnabled(bool enabled);

    void StartMonitoring();
    void StopMonitoring();
    void InvalidateEndpointCache();

    HeadsetConnectionSnapshot InspectConnection();
    HardwareOperationResult ApplyProfile(HeadsetProfile profile);
    HardwareOperationResult SetSpeakerVolume(int leftPercent, int rightPercent, bool muted);
    HardwareOperationResult SetMicrophoneVolume(int percent, bool muted);
    HardwareOperationResult SetSidetone(bool enabled, int volumePercent);
    HardwareOperationResult SetVirtualSurround71(bool enabled);
    bool? GetVirtualSurround71();
    HardwareOperationResult SetRenderProperty(AudioPropertyKey key, uint value);
    HardwareOperationResult SetRenderProperties(IReadOnlyList<XearPropertyWrite> writes);
    HardwareOperationResult SetCaptureProperty(AudioPropertyKey key, uint value);
    HardwareOperationResult SetCaptureProperties(IReadOnlyList<XearPropertyWrite> writes);
    uint? ReadRenderProperty(AudioPropertyKey key);
    uint? ReadCaptureProperty(AudioPropertyKey key);
    PeakMeterSnapshot ReadPeakMeters();
    LiveProbeReport RunNonDestructiveProbe();
}

public interface IHidLightingPort : IDisposable
{
    bool IsConnected { get; }
    string? DevicePath { get; }
    event Action<HardwareButtonAction>? ButtonPressed;
    event Action<bool>? ConnectionChanged;
    event Action<string>? DiagnosticMessage;

    bool TryConnect();
    void StartListening();
    void StopListening();
    HardwareOperationResult ApplyLighting(LightingSettings lighting, HardwareStatusFlags status);
}

public interface ISystemIntegrationPort
{
    bool IsStartupEnabled();
    HardwareOperationResult SetStartupEnabled(bool enabled, string executablePath);
    bool HasLegacyPatriotAutostart();
    HardwareOperationResult DisableLegacyPatriotAutostart();
    CaptureApoPlan InspectCaptureVoipModes(string? captureEndpointId);
    bool HasCaptureApoBackup();
    HardwareOperationResult LaunchElevatedCaptureApoRepair(string executablePath, bool restore);
    HardwareOperationResult ExecuteCaptureApoRepairElevated(bool restore, string? explicitEndpointId = null);
    HardwareOperationResult LaunchElevatedAudioServiceRestart(string executablePath);
    HardwareOperationResult ExecuteAudioServiceRestartElevated();
}
