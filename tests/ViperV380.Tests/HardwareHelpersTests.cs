using ViperV380.Core.Abstractions;
using ViperV380.Hardware.Audio;
using Xunit;

namespace ViperV380.Tests;

public sealed class HardwareHelpersTests
{
    [Theory]
    [InlineData("{0.0.0.00000000}.{11111111-2222-3333-4444-555555555555}", "{11111111-2222-3333-4444-555555555555}")]
    [InlineData("{0.0.1.00000000}.{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}")]
    [InlineData("{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}")]
    [InlineData("", null)]
    public void ExtractEndpointGuid_ParsesMmDeviceIds(string input, string? expected)
    {
        Assert.Equal(expected, ViperAudioDspAdapter.ExtractEndpointGuid(input));
    }

    [Fact]
    public void ParseVolumeNotification_LinkedStereo_NormalizesToMaster()
    {
        var change = ViperAudioDspAdapter.ParseVolumeNotification(
            AudioFlowKind.Render,
            muted: false,
            masterScalar: 0.72f,
            [0.72f, 0.72f]);

        Assert.Equal(AudioFlowKind.Render, change.Flow);
        Assert.Equal(72, change.MasterVolumePercent);
        Assert.Equal(72, change.LeftVolumePercent);
        Assert.Equal(72, change.RightVolumePercent);
        Assert.False(change.Muted);
    }

    [Fact]
    public void ParseVolumeNotification_UnbalancedStereo_PreservesLeftRightAndAveragesMaster()
    {
        var change = ViperAudioDspAdapter.ParseVolumeNotification(
            AudioFlowKind.Render,
            muted: true,
            masterScalar: 0.80f,
            [0.40f, 0.80f]);

        Assert.Equal(60, change.MasterVolumePercent);
        Assert.Equal(40, change.LeftVolumePercent);
        Assert.Equal(80, change.RightVolumePercent);
        Assert.True(change.Muted);
    }

    [Fact]
    public void ParseVolumeNotification_CaptureAndOutOfBoundsValues_ClampsSafely()
    {
        var change = ViperAudioDspAdapter.ParseVolumeNotification(
            AudioFlowKind.Capture,
            muted: true,
            masterScalar: 1.5f,
            [-0.2f]);

        Assert.Equal(AudioFlowKind.Capture, change.Flow);
        Assert.Equal(100, change.MasterVolumePercent);
        Assert.Equal(100, change.LeftVolumePercent);
        Assert.Equal(100, change.RightVolumePercent);
        Assert.True(change.Muted);
    }

    [Fact]
    public void ParseVolumeNotification_NonFiniteFloats_DoNotThrowAndClampToZero()
    {
        var change = ViperAudioDspAdapter.ParseVolumeNotification(
            AudioFlowKind.Render,
            muted: false,
            masterScalar: float.NaN,
            [float.PositiveInfinity, float.NegativeInfinity]);

        Assert.Equal(0, change.MasterVolumePercent);
        Assert.Equal(0, change.LeftVolumePercent);
        Assert.Equal(0, change.RightVolumePercent);
    }
}
