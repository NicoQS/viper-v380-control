using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ViperV380.Core.Abstractions;
using ViperV380.Core.Localization;
using ViperV380.Core.Models;
using ViperV380.Core.Protocols;

namespace ViperV380.Hardware.Hid;

public sealed class ViperHidController : IHidLightingPort
{
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x00000001 | 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;

    private readonly object _writeLock = new();
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private volatile string? _devicePath;
    private volatile bool _isConnected;
    private volatile bool _disposed;

    public bool IsConnected => _isConnected;
    public string? DevicePath => _devicePath;

    public event Action<HardwareButtonAction>? ButtonPressed;
    public event Action<bool>? ConnectionChanged;
    public event Action<string>? DiagnosticMessage;

    public bool TryConnect()
    {
        bool connected = TryConnectInternal(out bool changed);
        if (changed)
        {
            ConnectionChanged?.Invoke(connected);
        }

        return connected;
    }

    private bool TryConnectInternal(out bool changed)
    {
        string? path = FindViperHidDevicePath();
        bool connected = !string.IsNullOrWhiteSpace(path);

        lock (_writeLock)
        {
            changed = connected != _isConnected || !string.Equals(_devicePath, path, StringComparison.OrdinalIgnoreCase);
            _devicePath = path;
            _isConnected = connected;
        }

        return connected;
    }

    public void StartListening()
    {
        if (_disposed || _listenTask is not null)
        {
            return;
        }

        _listenCts = new CancellationTokenSource();
        _listenTask = Task.Run(() => ListenLoopAsync(_listenCts.Token));
    }

    public void StopListening()
    {
        if (_listenCts is null)
        {
            return;
        }

        try
        {
            _listenCts.Cancel();
            _listenTask?.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // Expected on cancellation.
        }
        finally
        {
            _listenCts.Dispose();
            _listenCts = null;
            _listenTask = null;
        }
    }

    public HardwareOperationResult ApplyLighting(LightingSettings lighting, HardwareStatusFlags status)
    {
        bool notifyConnectionChange = false;
        bool nextConnectedState = false;
        HardwareOperationResult result;

        string? path;
        lock (_writeLock)
        {
            path = _devicePath;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            bool found = TryConnectInternal(out bool changed);
            if (changed)
            {
                ConnectionChanged?.Invoke(found);
            }

            if (!found)
            {
                return new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? "Patriot Viper V380 HID interface (MI_03) not detected."
                    : "Interfaz HID del Patriot Viper V380 (MI_03) no detectada.");
            }
        }

        lock (_writeLock)
        {
            path = _devicePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                return new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? "Patriot Viper V380 HID interface (MI_03) not detected."
                    : "Interfaz HID del Patriot Viper V380 (MI_03) no detectada.");
            }

            using SafeFileHandle handle = CreateFileW(
                path,
                GenericWrite,
                FileShareReadWrite,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                if (_isConnected || _devicePath is not null)
                {
                    _isConnected = false;
                    _devicePath = null;
                    notifyConnectionChange = true;
                    nextConnectedState = false;
                }

                result = new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? $"Failed to open HID output handle (Win32 error {err})."
                    : $"No se pudo abrir la interfaz HID para escritura (error Win32 {err}).");
            }
            else
            {
                byte[][] sequence = ViperHidProtocol.BuildLightingSequence(lighting, status);
                result = new HardwareOperationResult(true, AppStrings.IsEnglish
                    ? "RGB LED sequence sent."
                    : "Secuencia LED RGB enviada.");
                for (int i = 0; i < sequence.Length; i++)
                {
                    byte[] packet = sequence[i];
                    if (!WriteFile(handle, packet, (uint)packet.Length, out uint written, IntPtr.Zero) || written != packet.Length)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (_isConnected || _devicePath is not null)
                        {
                            _isConnected = false;
                            _devicePath = null;
                            notifyConnectionChange = true;
                            nextConnectedState = false;
                        }

                        result = new HardwareOperationResult(false, AppStrings.IsEnglish
                            ? $"HID packet #{i + 1} write failed (Win32 error {err}, written {written})."
                            : $"Falló el envío del paquete HID #{i + 1} (error Win32 {err}, bytes {written}).");
                        break;
                    }
                }
            }
        }

        if (notifyConnectionChange)
        {
            ConnectionChanged?.Invoke(nextConnectedState);
        }

        return result;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        byte[] buffer = new byte[ViperHidProtocol.ReportLength];

        while (!ct.IsCancellationRequested)
        {
            if (!TryConnect() || string.IsNullOrWhiteSpace(_devicePath))
            {
                try
                {
                    await Task.Delay(1500, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            string? readPath;
            lock (_writeLock)
            {
                readPath = _devicePath;
            }

            if (string.IsNullOrWhiteSpace(readPath))
            {
                continue;
            }

            SafeFileHandle? readHandle = null;
            try
            {
                readHandle = CreateFileW(
                    readPath,
                    GenericRead,
                    FileShareReadWrite,
                    IntPtr.Zero,
                    OpenExisting,
                    FileFlagOverlapped,
                    IntPtr.Zero);

                if (readHandle.IsInvalid)
                {
                    readHandle.Dispose();
                    await Task.Delay(1500, ct).ConfigureAwait(false);
                    continue;
                }

                await using var stream = new FileStream(readHandle, FileAccess.Read, ViperHidProtocol.ReportLength, isAsync: true);
                while (!ct.IsCancellationRequested)
                {
                    int bytesRead = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                    if (bytesRead <= 0)
                    {
                        break;
                    }

                    HardwareButtonAction action = ViperHidProtocol.ParseInputReport(buffer.AsSpan(0, bytesRead));
                    if (action != HardwareButtonAction.None)
                    {
                        ButtonPressed?.Invoke(action);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                bool shouldNotify;
                lock (_writeLock)
                {
                    shouldNotify = _isConnected;
                    _isConnected = false;
                    _devicePath = null;
                }

                if (!ct.IsCancellationRequested)
                {
                    DiagnosticMessage?.Invoke(AppStrings.IsEnglish
                        ? $"HID read interrupted ({ex.GetType().Name}: {ex.Message}). Retrying connection..."
                        : $"Lectura HID interrumpida ({ex.GetType().Name}: {ex.Message}). Reintentando conexión...");
                }

                if (shouldNotify)
                {
                    ConnectionChanged?.Invoke(false);
                }

                try
                {
                    await Task.Delay(1500, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            finally
            {
                readHandle?.Dispose();
            }
        }
    }

    public static string? FindViperHidDevicePath()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr deviceInfoSet = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            var ifaceData = new SpDeviceInterfaceData
            {
                CbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
            };

            for (uint index = 0; SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref ifaceData); index++)
            {
                SetupDiGetDeviceInterfaceDetailW(deviceInfoSet, ref ifaceData, IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
                if (requiredSize == 0)
                {
                    continue;
                }

                IntPtr detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    // cbSize is 8 on 64-bit Windows, 6 on 32-bit Windows for Unicode SP_DEVICE_INTERFACE_DETAIL_DATA_W
                    Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(deviceInfoSet, ref ifaceData, detailBuffer, requiredSize, out _, IntPtr.Zero))
                    {
                        continue;
                    }

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    if (MatchesViperLedInterface(path))
                    {
                        return path;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return null;
    }

    private static bool MatchesViperLedInterface(string path)
    {
        using SafeFileHandle probe = CreateFileW(
            path,
            0, // Query-only open: no read/write access required to inspect VID/PID & UsagePage
            FileShareReadWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (probe.IsInvalid)
        {
            return false;
        }

        var attrs = new HiddAttributes { Size = (uint)Marshal.SizeOf<HiddAttributes>() };
        if (!HidD_GetAttributes(probe, ref attrs))
        {
            return false;
        }

        if (attrs.VendorId != ViperHidProtocol.VendorId || attrs.ProductId != ViperHidProtocol.ProductId)
        {
            return false;
        }

        if (!HidD_GetPreparsedData(probe, out IntPtr preparsed) || preparsed == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (HidP_GetCaps(preparsed, out HidpCaps caps) != HidpStatusSuccess)
            {
                return false;
            }

            return caps.UsagePage == ViperHidProtocol.UsagePage &&
                   caps.Usage == ViperHidProtocol.Usage &&
                   caps.OutputReportByteLength >= ViperHidProtocol.ReportLength;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopListening();
    }

    private const int HidpStatusSuccess = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint CbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HiddAttributes
    {
        public uint Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HiddAttributes attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidpCaps capabilities);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(
        SafeFileHandle hFile,
        byte[] buffer,
        uint numBytesToWrite,
        out uint numBytesWritten,
        IntPtr overlapped);
}
