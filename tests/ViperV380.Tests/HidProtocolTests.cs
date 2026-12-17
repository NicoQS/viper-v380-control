using ViperV380.Core.Models;
using ViperV380.Core.Protocols;
using Xunit;

namespace ViperV380.Tests;

public sealed class HidProtocolTests
{
    [Fact]
    public void BuildLightingSequence_ConstantRed_UsesHardwareGbrOrderAndBrightnessScaling()
    {
        var lighting = new LightingSettings
        {
            Enabled = true,
            Mode = LightingMode.Constant,
            Red = 255,
            Green = 128,
            Blue = 64,
            Brightness = 10,
            Speed = 5
        };
        var flags = new HardwareStatusFlags(
            VoiceClarity: true,
            Surround71: false,
            Enc: true,
            MagicVoice: true,
            MicUnmuted: true);

        byte[][] packets = ViperHidProtocol.BuildLightingSequence(lighting, flags);

        Assert.Equal(4, packets.Length);
        Assert.All(packets, p => Assert.Equal(16, p.Length));

        // Packet 1: Stop + Status Indicators
        Assert.Equal(new byte[] { 0xFF, 0x02, 1, 0, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, packets[0]);

        // Packet 2: Config (Constant => hw_mode 0x01, size=1, speed 5 => 50 - 20 = 30 = 0x1E)
        Assert.Equal(new byte[] { 0xFF, 0x03, 0x01, 0x01, 0x00, 0x1E, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, packets[1]);

        // Packet 3: Color Array in G, B, R order scaled by (((c * 176) / 255) * brightness) / 10
        byte expectedR = (byte)((((255 * 176) / 255) * 10) / 10); // 176 (0xB0)
        byte expectedG = (byte)((((128 * 176) / 255) * 10) / 10); // 88  (0x58)
        byte expectedB = (byte)((((64 * 176) / 255) * 10) / 10);  // 44  (0x2C)
        Assert.Equal(new byte[] { 0xFF, 0x04, 0x00, 0x00, expectedG, expectedB, expectedR, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, packets[2]);

        // Packet 4: Commit
        Assert.Equal(new byte[] { 0xFF, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, packets[3]);
    }

    [Theory]
    [InlineData(LightingMode.Constant, 0x01)]
    [InlineData(LightingMode.Breathing, 0x02)]
    [InlineData(LightingMode.Streaming, 0x03)]
    [InlineData(LightingMode.Neon, 0x04)]
    [InlineData(LightingMode.Rhythm, 0x05)]
    public void MapHardwareMode_RespectsFirmwareModeSwap(LightingMode mode, byte expectedHwMode)
    {
        var lighting = new LightingSettings { Enabled = true, Mode = mode };
        Assert.Equal(expectedHwMode, ViperHidProtocol.MapHardwareMode(lighting));
    }

    [Fact]
    public void BuildLightingSequence_WhenDisabled_SendsConstantZeroRgb()
    {
        var lighting = new LightingSettings
        {
            Enabled = false,
            Mode = LightingMode.Neon,
            Red = 255,
            Green = 255,
            Blue = 255,
            Brightness = 10,
            Speed = 10
        };

        byte[][] packets = ViperHidProtocol.BuildLightingSequence(lighting, default);

        Assert.Equal(0x01, packets[1][2]); // hw_mode = Constant
        Assert.Equal(0, packets[2][4]);    // G' = 0
        Assert.Equal(0, packets[2][5]);    // B' = 0
        Assert.Equal(0, packets[2][6]);    // R' = 0
    }

    [Theory]
    [InlineData(0, 0x32)]   // Slowest: 50
    [InlineData(10, 0x0A)]  // Fastest: 10
    [InlineData(-5, 0x32)]  // Clamped low
    [InlineData(99, 0x0A)]  // Clamped high
    public void MapSpeedToInterval_ClampsAndInvertsRange(int speed, byte expectedInterval)
    {
        Assert.Equal(expectedInterval, ViperHidProtocol.MapSpeedToInterval(speed));
    }

    [Theory]
    [InlineData(0x01, 0x40, HardwareButtonAction.MicMuteToggle)]
    [InlineData(0x01, 0x04, HardwareButtonAction.Surround71Toggle)]
    [InlineData(0x01, 0x80, HardwareButtonAction.EncToggle)]
    [InlineData(0x01, 0x00, HardwareButtonAction.None)]
    [InlineData(0x02, 0x40, HardwareButtonAction.None)]
    public void ParseInputReport_DecodesInlineHardwareButtons(byte reportId, byte buttonMask, HardwareButtonAction expected)
    {
        byte[] report = new byte[16];
        report[0] = reportId;
        report[1] = buttonMask;

        Assert.Equal(expected, ViperHidProtocol.ParseInputReport(report));
    }
}
