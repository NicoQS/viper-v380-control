using ViperV380.Core.Models;

namespace ViperV380.Core.Protocols;

[Flags]
public enum HardwareButtonAction
{
    None = 0,
    Surround71Toggle = 0x04,
    MicMuteToggle = 0x40,
    EncToggle = 0x80
}

public readonly record struct HardwareStatusFlags(
    bool VoiceClarity,
    bool Surround71,
    bool Enc,
    bool MagicVoice,
    bool MicUnmuted)
{
    public static HardwareStatusFlags FromProfile(HeadsetProfile profile) => new(
        VoiceClarity: profile.XearRender.VoiceClarityEnabled,
        Surround71: profile.Speaker.VirtualSurround71,
        Enc: profile.Microphone.EncEnabled,
        MagicVoice: profile.Microphone.MagicVoiceEnabled,
        MicUnmuted: !profile.Microphone.Muted);
}

public static class ViperHidProtocol
{
    public const ushort VendorId = 0x260D;
    public const ushort ProductId = 0x2002;
    public const ushort UsagePage = 0x000C;
    public const ushort Usage = 0x0001;
    public const int ReportLength = 16;
    public const byte OutputReportId = 0xFF;
    public const byte InputReportId = 0x01;
    public const int MaxHardwareColorChannel = 176; // 0xB0 firmware ceiling

    public static byte ScaleColorChannel(byte channel, int brightness)
    {
        int clampedBrightness = Math.Clamp(brightness, 0, 10);
        int scaled = (((channel * MaxHardwareColorChannel) / 255) * clampedBrightness) / 10;
        return (byte)Math.Clamp(scaled, 0, MaxHardwareColorChannel);
    }

    public static byte MapSpeedToInterval(int speed)
    {
        int clamped = Math.Clamp(speed, 0, 10);
        // Verified firmware interval: 0x32 (50, slowest) down to 0x0A (10, fastest)
        return (byte)(0x32 - (clamped * 4));
    }

    public static byte MapHardwareMode(LightingSettings lighting)
    {
        if (!lighting.Enabled)
        {
            return 0x01; // Off sends Constant mode with (0, 0, 0)
        }

        // Verified firmware mode IDs (Breathing=2 and Streaming=3 are swapped vs UI index)
        return lighting.Mode switch
        {
            LightingMode.Constant => 0x01,
            LightingMode.Breathing => 0x02,
            LightingMode.Streaming => 0x03,
            LightingMode.Neon => 0x04,
            LightingMode.Rhythm => 0x05,
            _ => 0x01
        };
    }

    public static byte[][] BuildLightingSequence(LightingSettings lighting, HardwareStatusFlags status)
    {
        byte hwMode = MapHardwareMode(lighting);
        byte interval = MapSpeedToInterval(lighting.Speed);

        byte r = lighting.Enabled ? ScaleColorChannel(lighting.Red, lighting.Brightness) : (byte)0;
        byte g = lighting.Enabled ? ScaleColorChannel(lighting.Green, lighting.Brightness) : (byte)0;
        byte b = lighting.Enabled ? ScaleColorChannel(lighting.Blue, lighting.Brightness) : (byte)0;

        byte[] p1StopAndStatus = new byte[ReportLength];
        p1StopAndStatus[0] = OutputReportId;
        p1StopAndStatus[1] = 0x02;
        p1StopAndStatus[2] = status.VoiceClarity ? (byte)1 : (byte)0;
        p1StopAndStatus[3] = status.Surround71 ? (byte)1 : (byte)0;
        p1StopAndStatus[4] = status.Enc ? (byte)1 : (byte)0;
        p1StopAndStatus[5] = status.MagicVoice ? (byte)1 : (byte)0;
        p1StopAndStatus[6] = status.MicUnmuted ? (byte)1 : (byte)0;

        byte[] p2Config = new byte[ReportLength];
        p2Config[0] = OutputReportId;
        p2Config[1] = 0x03;
        p2Config[2] = hwMode;
        p2Config[3] = 0x01; // sizeL = 1 color slot
        p2Config[4] = 0x00; // sizeM = 0
        p2Config[5] = interval;
        p2Config[6] = 0x00; // intervalM = 0

        // Hardware expects G, B, R order at offsets 4, 5, 6 (NOT R, G, B)
        byte[] p3Color = new byte[ReportLength];
        p3Color[0] = OutputReportId;
        p3Color[1] = 0x04;
        p3Color[2] = 0x00; // indexL
        p3Color[3] = 0x00; // indexM
        p3Color[4] = g;
        p3Color[5] = b;
        p3Color[6] = r;

        byte[] p4Commit = new byte[ReportLength];
        p4Commit[0] = OutputReportId;
        p4Commit[1] = 0x01;

        return [p1StopAndStatus, p2Config, p3Color, p4Commit];
    }

    public static HardwareButtonAction ParseInputReport(ReadOnlySpan<byte> report)
    {
        if (report.Length < 2 || report[0] != InputReportId)
        {
            return HardwareButtonAction.None;
        }

        byte mask = report[1];
        HardwareButtonAction action = HardwareButtonAction.None;

        if ((mask & 0x40) != 0)
        {
            action |= HardwareButtonAction.MicMuteToggle;
        }

        if ((mask & 0x04) != 0)
        {
            action |= HardwareButtonAction.Surround71Toggle;
        }

        if ((mask & 0x80) != 0)
        {
            action |= HardwareButtonAction.EncToggle;
        }

        return action;
    }
}
