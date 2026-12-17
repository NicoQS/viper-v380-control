using System.Runtime.InteropServices;

namespace ViperV380.Hardware.Audio;

internal static class CoreAudioGuids
{
    public static readonly Guid ClsidDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    public static readonly Guid ClsidPolicyConfigVista = new("294935CE-F637-4E7C-A41B-AB255460B862");
    public static readonly Guid IidEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    public static readonly Guid IidMeterInformation = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");
    public static readonly Guid IidDeviceTopology = new("2A07407E-6497-4A18-9787-32F79BD0D98F");
    public static readonly Guid IidKsControl = new("28F54685-06FD-11D2-B27A-00A0C9223196");
    public static readonly Guid IidAudioVolumeLevel = new("7FB7B48F-531D-44A2-BCB3-5AD5A134B3DC");
    public static readonly Guid IidAudioMute = new("DF45AEEA-B74A-4B6B-AFAD-2366B6AA012E");
    public static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    public static readonly Guid IidAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    public static readonly Guid IidAudioRenderClient = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");

    public static readonly NativePropertyKey DeviceFriendlyName =
        new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    public static readonly NativePropertyKey DeviceInstanceId =
        new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 256);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativePropertyKey(Guid fmtid, uint pid)
{
    public Guid FmtId = fmtid;
    public uint Pid = pid;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct NativePropVariant
{
    [FieldOffset(0)] public ushort Vt;
    [FieldOffset(2)] public ushort Reserved1;
    [FieldOffset(4)] public ushort Reserved2;
    [FieldOffset(6)] public ushort Reserved3;
    [FieldOffset(8)] public uint UIntValue;
    [FieldOffset(8)] public int IntValue;
    [FieldOffset(8)] public IntPtr PointerValue;

    public const ushort VtEmpty = 0;
    public const ushort VtI4 = 3;
    public const ushort VtUi4 = 19;
    public const ushort VtLpWstr = 31;

    public static NativePropVariant FromUInt32(uint value) => new()
    {
        Vt = VtUi4,
        UIntValue = value
    };
}

[StructLayout(LayoutKind.Sequential)]
internal struct KsNodeProperty
{
    public Guid Set;
    public uint Id;
    public uint Flags;
    public uint NodeId;
    public uint Reserved;
}

internal static class NativeOle32
{
    [DllImport("ole32.dll")]
    public static extern int PropVariantClear(ref NativePropVariant pvar);
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IAudioDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IAudioDevice endpoint);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IAudioDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClientCom client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClientCom client);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClientCom
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string? deviceId, uint newState);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string? deviceId);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string? deviceId);
    [PreserveSig] int OnDefaultDeviceChanged(int dataFlow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string? deviceId, NativePropertyKey key);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IAudioDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioDevice
{
    [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(uint accessMode, out IAudioPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out uint state);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out NativePropertyKey key);
    [PreserveSig] int GetValue(ref NativePropertyKey key, out NativePropVariant value);
    [PreserveSig] int SetValue(ref NativePropertyKey key, ref NativePropVariant value);
    [PreserveSig] int Commit();
}

[ComImport, Guid("568B9108-44BF-40B4-9006-86AFE5B5A620"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfigVistaCom
{
    [PreserveSig] int Reserved0(IntPtr a, IntPtr b);
    [PreserveSig] int Reserved1(IntPtr a, int b, IntPtr c);
    [PreserveSig] int Reserved2(IntPtr a, IntPtr b, IntPtr c);
    [PreserveSig] int Reserved3(IntPtr a, IntPtr b, IntPtr c);
    [PreserveSig] int Reserved4(IntPtr a, IntPtr b);
    [PreserveSig] int Reserved5(IntPtr a, IntPtr b);
    [PreserveSig] int Reserved6(IntPtr a, IntPtr b);
    [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int fxStore, ref NativePropertyKey key, out NativePropVariant value);
    [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int fxStore, ref NativePropertyKey key, ref NativePropVariant value);
    [PreserveSig] int Reserved9(IntPtr a, int b);
    [PreserveSig] int Reserved10(IntPtr a, int b);
}

[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEndpointVolumeCallbackCom
{
    [PreserveSig] int OnNotify(IntPtr pNotify);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEndpointVolumeCom
{
    [PreserveSig] int RegisterControlChangeNotify(IEndpointVolumeCallbackCom callback);
    [PreserveSig] int UnregisterControlChangeNotify(IEndpointVolumeCallbackCom callback);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int Reserved3(float db, ref Guid ctx);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
    [PreserveSig] int Reserved5(out float db);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int Reserved7(uint ch, float db, ref Guid ctx);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
    [PreserveSig] int Reserved9(uint ch, out float db);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMeterInfoCom
{
    [PreserveSig] int GetPeakValue(out float peak);
    [PreserveSig] int GetMeteringChannelCount(out uint count);
    [PreserveSig] int GetChannelsPeakValues(int count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] values);
}

[ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IKsControlCom
{
    [PreserveSig] int KsProperty(ref KsNodeProperty property, uint propertyLength, ref uint data, uint dataLength, out uint bytesReturned);
}

[ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITopologyCom
{
    [PreserveSig] int GetConnectorCount(out uint count);
    [PreserveSig] int GetConnector(uint index, out IConnectorCom connector);
    [PreserveSig] int GetSubunitCount(out uint count);
    [PreserveSig] int GetSubunit(uint index, [MarshalAs(UnmanagedType.IUnknown)] out object subunit);
    [PreserveSig] int GetPartById(uint id, out ITopologyPartCom part);
    [PreserveSig] int GetDeviceId([MarshalAs(UnmanagedType.LPWStr)] out string deviceId);
    [PreserveSig] int Reserved6(IntPtr a, IntPtr b, IntPtr c);
}

[ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IConnectorCom
{
    [PreserveSig] int GetType(out int type);
    [PreserveSig] int GetDataFlow(out int flow);
    [PreserveSig] int Reserved2(IntPtr other);
    [PreserveSig] int Reserved3();
    [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
    [PreserveSig] int GetConnectedTo(out IConnectorCom other);
    [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITopologyPartCom
{
    [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int GetLocalId(out uint id);
    [PreserveSig] int GetGlobalId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetPartType(out int partType);
    [PreserveSig] int GetSubType(out Guid subType);
    [PreserveSig] int GetControlInterfaceCount(out uint count);
    [PreserveSig] int Reserved6(uint index, out IntPtr iface);
    [PreserveSig] int EnumPartsIncoming(out IPartsListCom parts);
    [PreserveSig] int EnumPartsOutgoing(out IPartsListCom parts);
    [PreserveSig] int GetTopologyObject(out ITopologyCom topology);
    [PreserveSig] int Activate(uint clsCtx, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int Reserved11(IntPtr cb);
    [PreserveSig] int Reserved12(IntPtr cb);
}

[ComImport, Guid("6DAA848C-5EB0-45CC-AEA5-998A2CDA1FFB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPartsListCom
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetPart(uint index, out ITopologyPartCom part);
}

[ComImport, Guid("DF45AEEA-B74A-4B6B-AFAD-2366B6AA012E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISubunitMuteCom
{
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormatEx
{
    public ushort FormatTag;
    public ushort Channels;
    public uint SamplesPerSec;
    public uint AvgBytesPerSec;
    public ushort BlockAlign;
    public ushort BitsPerSample;
    public ushort CbSize;

    public static WaveFormatEx CreateStereo48kFloat() => new()
    {
        FormatTag = 3, // WAVE_FORMAT_IEEE_FLOAT
        Channels = 2,
        SamplesPerSec = 48_000,
        BitsPerSample = 32,
        BlockAlign = 8,
        AvgBytesPerSec = 48_000 * 8,
        CbSize = 0
    };
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClientCom
{
    [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, ref WaveFormatEx format, IntPtr audioSessionGuid);
    [PreserveSig] int GetBufferSize(out uint numBufferFrames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint numPaddingFrames);
    [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormatEx format, out IntPtr closestMatch);
    [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
    [PreserveSig] int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr eventHandle);
    [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClientCom
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint numFramesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint numFramesRead);
    [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioRenderClientCom
{
    [PreserveSig] int GetBuffer(uint numFramesRequested, out IntPtr data);
    [PreserveSig] int ReleaseBuffer(uint numFramesWritten, uint flags);
}

[ComImport, Guid("7FB7B48F-531D-44A2-BCB3-5AD5A134B3DC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISubunitVolumeCom
{
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int GetLevelRange(uint channel, out float minDb, out float maxDb, out float stepping);
    [PreserveSig] int GetLevel(uint channel, out float levelDb);
    [PreserveSig] int SetLevel(uint channel, float levelDb, ref Guid ctx);
    [PreserveSig] int SetLevelUniform(float levelDb, ref Guid ctx);
    [PreserveSig] int SetLevelAllChannels([MarshalAs(UnmanagedType.LPArray)] float[] levelsDb, uint count, ref Guid ctx);
}
