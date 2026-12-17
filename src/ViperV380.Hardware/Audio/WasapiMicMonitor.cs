using System.Runtime.InteropServices;
using ViperV380.Core.Abstractions;
using ViperV380.Core.Localization;

namespace ViperV380.Hardware.Audio;

/// <summary>
/// Native zero-dependency WASAPI Shared-Mode Capture -> Render live microphone monitor.
/// Captures post-APO audio (Magic Voice, Microphone Echo, Xear ENC, Mic Gain/Mute) and routes it
/// directly to the Viper V380 render endpoint so users hear exactly how they sound in Discord/VoIP.
/// </summary>
internal sealed class WasapiMicMonitor : IDisposable
{
    private const uint ClsCtxAll = 23;
    private const int AudClntShareModeShared = 0;
    private const uint AudClntStreamFlagsAutoConvertPcm = 0x80000000u;
    private const uint AudClntStreamFlagsSrcDefaultQuality = 0x08000000u;
    private const uint AudClntBufferFlagsSilent = 0x00000002u;
    private const long CaptureBufferDurationHns = 400_000; // 40 ms
    private const long RenderBufferDurationHns = 600_000;  // 60 ms

    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private Thread? _pumpThread;
    private volatile bool _isActive;
    private volatile bool _disposed;

    public bool IsActive => _isActive;
    public event Action<bool>? StateChanged;

    public HardwareOperationResult Start(string captureEndpointId, string renderEndpointId)
    {
        CancellationTokenSource? oldCts;
        Thread? oldThread;

        lock (_lock)
        {
            if (_disposed)
            {
                return new HardwareOperationResult(false, "Audio monitor is disposed.");
            }

            if (_isActive)
            {
                return new HardwareOperationResult(true, "OK");
            }

            oldCts = _cts;
            oldThread = _pumpThread;
            _cts = null;
            _pumpThread = null;
        }

        StopThreadSafe(oldCts, oldThread);

        var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource<HardwareOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() => PumpLoop(captureEndpointId, renderEndpointId, cts.Token, started))
        {
            IsBackground = true,
            Name = "ViperV380-WasapiMicMonitor",
            Priority = ThreadPriority.AboveNormal
        };
        thread.SetApartmentState(ApartmentState.MTA);

        lock (_lock)
        {
            if (_disposed)
            {
                cts.Dispose();
                return new HardwareOperationResult(false, "Audio monitor is disposed.");
            }

            _cts = cts;
            _pumpThread = thread;
        }

        thread.Start();

        if (!started.Task.Wait(TimeSpan.FromSeconds(3)))
        {
            Stop();
            return new HardwareOperationResult(false, AppStrings.IsEnglish
                ? "Timed out starting live microphone monitor."
                : "Tiempo de espera agotado al iniciar la escucha del micrófono.");
        }

        var result = started.Task.Result;
        if (!result.Success)
        {
            Stop();
        }

        return result;
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Thread? thread;
        bool wasActive;

        lock (_lock)
        {
            wasActive = _isActive;
            _isActive = false;
            cts = _cts;
            thread = _pumpThread;
            _cts = null;
            _pumpThread = null;
        }

        StopThreadSafe(cts, thread);

        if (wasActive)
        {
            NotifyStateChangedAsync(false);
        }
    }

    private void PumpLoop(
        string captureEndpointId,
        string renderEndpointId,
        CancellationToken ct,
        TaskCompletionSource<HardwareOperationResult> started)
    {
        IAudioDeviceEnumerator? enumerator = null;
        IAudioDevice? capDevice = null;
        IAudioDevice? renDevice = null;
        IAudioClientCom? capClient = null;
        IAudioClientCom? renClient = null;
        IAudioCaptureClientCom? capService = null;
        IAudioRenderClientCom? renService = null;
        bool capStarted = false;
        bool renStarted = false;
        bool unexpectedExit = false;

        try
        {
            if (ct.IsCancellationRequested || _disposed)
            {
                started.TrySetResult(new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? "Live microphone monitor startup was cancelled."
                    : "Se canceló el inicio de la escucha del micrófono."));
                return;
            }

            Type? enumType = Type.GetTypeFromCLSID(CoreAudioGuids.ClsidDeviceEnumerator);
            enumerator = enumType is null ? null : Activator.CreateInstance(enumType) as IAudioDeviceEnumerator;
            if (enumerator is null)
            {
                started.TrySetResult(new HardwareOperationResult(false, "Unable to create Core Audio device enumerator."));
                return;
            }

            if (enumerator.GetDevice(captureEndpointId, out capDevice) < 0 || capDevice is null)
            {
                started.TrySetResult(new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? "Viper V380 microphone endpoint is unavailable."
                    : "El micrófono Viper V380 no está disponible."));
                return;
            }

            if (enumerator.GetDevice(renderEndpointId, out renDevice) < 0 || renDevice is null)
            {
                started.TrySetResult(new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? "Viper V380 speaker endpoint is unavailable."
                    : "La salida de audio Viper V380 no está disponible."));
                return;
            }

            Guid iidAudioClient = CoreAudioGuids.IidAudioClient;
            if (capDevice.Activate(ref iidAudioClient, ClsCtxAll, IntPtr.Zero, out object rawCap) < 0 || rawCap is not IAudioClientCom cc)
            {
                started.TrySetResult(new HardwareOperationResult(false, "IAudioClient activation failed on capture endpoint."));
                return;
            }
            capClient = cc;

            if (renDevice.Activate(ref iidAudioClient, ClsCtxAll, IntPtr.Zero, out object rawRen) < 0 || rawRen is not IAudioClientCom rc)
            {
                started.TrySetResult(new HardwareOperationResult(false, "IAudioClient activation failed on render endpoint."));
                return;
            }
            renClient = rc;

            var format = WaveFormatEx.CreateStereo48kFloat();
            const uint flags = AudClntStreamFlagsAutoConvertPcm | AudClntStreamFlagsSrcDefaultQuality;

            int capHr = capClient.Initialize(AudClntShareModeShared, flags, CaptureBufferDurationHns, 0, ref format, IntPtr.Zero);
            if (capHr < 0)
            {
                started.TrySetResult(new HardwareOperationResult(false, $"Capture WASAPI Initialize failed (0x{capHr:X8})."));
                return;
            }

            int renHr = renClient.Initialize(AudClntShareModeShared, flags, RenderBufferDurationHns, 0, ref format, IntPtr.Zero);
            if (renHr < 0)
            {
                started.TrySetResult(new HardwareOperationResult(false, $"Render WASAPI Initialize failed (0x{renHr:X8})."));
                return;
            }

            Guid iidCap = CoreAudioGuids.IidAudioCaptureClient;
            if (capClient.GetService(ref iidCap, out object rawCapSvc) < 0 || rawCapSvc is not IAudioCaptureClientCom cs)
            {
                started.TrySetResult(new HardwareOperationResult(false, "IAudioCaptureClient service unavailable."));
                return;
            }
            capService = cs;

            Guid iidRen = CoreAudioGuids.IidAudioRenderClient;
            if (renClient.GetService(ref iidRen, out object rawRenSvc) < 0 || rawRenSvc is not IAudioRenderClientCom rs)
            {
                started.TrySetResult(new HardwareOperationResult(false, "IAudioRenderClient service unavailable."));
                return;
            }
            renService = rs;

            if (renClient.GetBufferSize(out uint renderBufferFrames) < 0 || renderBufferFrames == 0)
            {
                started.TrySetResult(new HardwareOperationResult(false, "Render WASAPI buffer size unavailable."));
                return;
            }

            int startCapHr = capClient.Start();
            if (startCapHr < 0)
            {
                started.TrySetResult(new HardwareOperationResult(false, $"Capture WASAPI Start failed (0x{startCapHr:X8})."));
                return;
            }
            capStarted = true;

            int startRenHr = renClient.Start();
            if (startRenHr < 0)
            {
                started.TrySetResult(new HardwareOperationResult(false, $"Render WASAPI Start failed (0x{startRenHr:X8})."));
                return;
            }
            renStarted = true;

            lock (_lock)
            {
                if (_disposed || ct.IsCancellationRequested || !ReferenceEquals(_pumpThread, Thread.CurrentThread))
                {
                    started.TrySetResult(new HardwareOperationResult(false, AppStrings.IsEnglish
                        ? "Live microphone monitor startup was cancelled."
                        : "Se canceló el inicio de la escucha del micrófono."));
                    return;
                }

                _isActive = true;
            }

            started.TrySetResult(new HardwareOperationResult(true, "OK"));

            byte[] staging = new byte[Math.Max(renderBufferFrames, 1920u) * format.BlockAlign];

            while (!ct.IsCancellationRequested)
            {
                if (ct.WaitHandle.WaitOne(8))
                {
                    break;
                }

                while (!ct.IsCancellationRequested)
                {
                    int nextHr = capService.GetNextPacketSize(out uint packetFrames);
                    if (nextHr < 0)
                    {
                        unexpectedExit = true;
                        goto ExitLoop;
                    }

                    if (packetFrames == 0)
                    {
                        break;
                    }

                    int getHr = capService.GetBuffer(out IntPtr srcData, out uint numFrames, out uint bufFlags, out _, out _);
                    if (getHr < 0)
                    {
                        unexpectedExit = true;
                        goto ExitLoop;
                    }

                    try
                    {
                        if (numFrames > 0)
                        {
                            int padHr = renClient.GetCurrentPadding(out uint padding);
                            if (padHr < 0)
                            {
                                unexpectedExit = true;
                                goto ExitLoop;
                            }

                            uint available = renderBufferFrames > padding ? renderBufferFrames - padding : 0;
                            if (available >= numFrames)
                            {
                                int renGetHr = renService.GetBuffer(numFrames, out IntPtr dstData);
                                if (renGetHr < 0)
                                {
                                    unexpectedExit = true;
                                    goto ExitLoop;
                                }

                                bool isSilent = (bufFlags & AudClntBufferFlagsSilent) != 0 || srcData == IntPtr.Zero || dstData == IntPtr.Zero;
                                if (isSilent)
                                {
                                    renService.ReleaseBuffer(numFrames, AudClntBufferFlagsSilent);
                                }
                                else
                                {
                                    int byteCount = checked((int)(numFrames * format.BlockAlign));
                                    if (staging.Length < byteCount)
                                    {
                                        staging = new byte[byteCount];
                                    }

                                    Marshal.Copy(srcData, staging, 0, byteCount);
                                    Marshal.Copy(staging, 0, dstData, byteCount);
                                    renService.ReleaseBuffer(numFrames, 0);
                                }
                            }
                        }
                    }
                    finally
                    {
                        capService.ReleaseBuffer(numFrames);
                    }
                }
            }

        ExitLoop:;
        }
        catch (Exception ex)
        {
            if (!started.Task.IsCompleted)
            {
                started.TrySetResult(new HardwareOperationResult(false, ex.Message));
            }
            else if (!ct.IsCancellationRequested)
            {
                unexpectedExit = true;
            }
        }
        finally
        {
            if (capStarted && capClient is not null) { try { capClient.Stop(); } catch { } }
            if (renStarted && renClient is not null) { try { renClient.Stop(); } catch { } }

            ReleaseComSafe(capService);
            ReleaseComSafe(renService);
            ReleaseComSafe(capClient);
            ReleaseComSafe(renClient);
            ReleaseComSafe(capDevice);
            ReleaseComSafe(renDevice);
            ReleaseComSafe(enumerator);

            bool shouldNotify = false;
            lock (_lock)
            {
                if (ReferenceEquals(_pumpThread, Thread.CurrentThread))
                {
                    if (_isActive)
                    {
                        _isActive = false;
                        shouldNotify = unexpectedExit && !ct.IsCancellationRequested;
                    }

                    _pumpThread = null;
                    _cts = null;
                }
            }

            if (shouldNotify)
            {
                NotifyStateChangedAsync(false);
            }
        }
    }

    private void NotifyStateChangedAsync(bool active)
    {
        if (_disposed)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (!_disposed)
            {
                StateChanged?.Invoke(active);
            }
        });
    }

    private static void StopThreadSafe(CancellationTokenSource? cts, Thread? thread)
    {
        if (cts is null && thread is null)
        {
            return;
        }

        try
        {
            cts?.Cancel();
        }
        catch
        {
        }

        if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
        {
            thread.Join(TimeSpan.FromMilliseconds(500));
        }

        try
        {
            cts?.Dispose();
        }
        catch
        {
        }
    }

    private static void ReleaseComSafe(object? comObj)
    {
        if (comObj is null)
        {
            return;
        }

        try
        {
            Marshal.ReleaseComObject(comObj);
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }
}
