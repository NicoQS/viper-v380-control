using ViperV380.Core.Models;
using ViperV380.Core.Protocols;
using Xunit;

namespace ViperV380.Tests;

public sealed class XearProtocolTests
{
    [Theory]
    [InlineData(-20, 0xFFFFFFECu)]
    [InlineData(-12, 0xFFFFFFF4u)]
    [InlineData(0, 0u)]
    [InlineData(20, 20u)]
    [InlineData(-50, 0xFFFFFFECu)] // Clamped to -20
    [InlineData(50, 20u)]          // Clamped to +20
    public void EncodeSignedInt32_ClampsAndPreservesTwosComplement(int input, uint expected)
    {
        uint encoded = XearDspCodec.EncodeSignedInt32(input, -20, 20);
        Assert.Equal(expected, encoded);
        Assert.Equal(Math.Clamp(input, -20, 20), XearDspCodec.DecodeSignedInt32(encoded));
    }

    [Theory]
    [InlineData(100, 2u)]
    [InlineData(250, 5u)]
    [InlineData(400, 8u)]
    [InlineData(50, 2u)]
    [InlineData(999, 8u)]
    public void EncodeDynamicBassCutoff_MapsHzToStepUnits(int hz, uint expected)
    {
        Assert.Equal(expected, XearDspCodec.EncodeDynamicBassCutoff(hz));
    }

    [Fact]
    public void DecodeFeatureMask_ViperV380DefaultMask_DetectsAllNineActiveEngines()
    {
        XearFeatureCapabilities caps = XearDspCodec.DecodeFeatureMask(0x003E1084u);

        Assert.True(caps.Equalizer);
        Assert.True(caps.SurroundMax);
        Assert.True(caps.Enc);
        Assert.True(caps.MagicVoice);
        Assert.True(caps.MicEcho);
        Assert.True(caps.VoiceClarity);
        Assert.True(caps.DynamicBass);
        Assert.True(caps.SmartVolume);
        Assert.True(caps.AudioBrilliant);

        Assert.False(caps.EnvironmentReverb);
        Assert.False(caps.KeyShifting);
    }

    [Fact]
    public void BuildRenderAndCaptureBatches_EmitVerifiedPropertyKeysAndValues()
    {
        var profile = HeadsetProfile.CreateDefault("Gaming");
        profile.Equalizer.Enabled = true;
        profile.Equalizer.BandsDb[0] = -6;
        profile.Equalizer.BandsDb[9] = 8;
        profile.XearRender.AudioBrilliantEnabled = true;
        profile.XearRender.AudioBrilliantLevel = 4;
        profile.XearRender.DynamicBassEnabled = true;
        profile.XearRender.DynamicBassMode = DynamicBassMode.Speaker;
        profile.XearRender.DynamicBassLevel = 7;
        profile.XearRender.DynamicBassCutoffHz = 200;
        profile.XearRender.SmartVolumeEnabled = true;
        profile.XearRender.SmartVolumeLevel = 65;
        profile.XearRender.SmartVolumeMode = SmartVolumeMode.Speech;
        profile.XearRender.SurroundMaxEnabled = true;
        profile.XearRender.SurroundMaxRoomSize = SurroundRoomSize.Large;
        profile.XearRender.SurroundMaxMode = SurroundMaxMode.Movie;
        profile.XearRender.VoiceClarityEnabled = true;
        profile.XearRender.VoiceClarityLevel = 5;
        profile.XearRender.VoiceClarityNoiseSuppressionDb = 14;

        profile.Microphone.MagicVoiceEnabled = true;
        profile.Microphone.MagicVoiceMode = MagicVoiceMode.Female;
        profile.Microphone.EncEnabled = true;
        profile.Microphone.EncStrengthDb = 18;
        profile.Microphone.EncSelfCalibration = true;
        profile.Microphone.MicEchoEnabled = true;
        profile.Microphone.MicEchoLevelDb = -3;

        var renderBatch = XearDspCodec.BuildRenderPropertyBatch(profile).ToDictionary(x => x.Key, x => x.Value);
        var captureBatch = XearDspCodec.BuildCapturePropertyBatch(profile).ToDictionary(x => x.Key, x => x.Value);

        Assert.Equal(0u, renderBatch[XearPropertyKeys.DisableSysFx]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.EqEnable]);
        Assert.Equal(unchecked((uint)-6), renderBatch[XearPropertyKeys.EqBand(0)]);
        Assert.Equal(8u, renderBatch[XearPropertyKeys.EqBand(9)]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.AudioBrilliantEnable]);
        Assert.Equal(4u, renderBatch[XearPropertyKeys.AudioBrilliantLevel]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.DynamicBassEnable]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.DynamicBassMode]);
        Assert.Equal(7u, renderBatch[XearPropertyKeys.DynamicBassLevel]);
        Assert.Equal(4u, renderBatch[XearPropertyKeys.DynamicBassCutoff]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.SmartVolumeEnable]);
        Assert.Equal(65u, renderBatch[XearPropertyKeys.SmartVolumeLevel]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.SmartVolumeMode]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.SurroundMaxEnable]);
        Assert.Equal(2u, renderBatch[XearPropertyKeys.SurroundRoomSize]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.SurroundMode]);
        Assert.Equal(1u, renderBatch[XearPropertyKeys.VoiceClarityEnable]);
        Assert.Equal(5u, renderBatch[XearPropertyKeys.VoiceClarityLevel]);
        Assert.Equal(14u, renderBatch[XearPropertyKeys.VoiceClarityNoiseSuppression]);

        Assert.Equal(0u, captureBatch[XearPropertyKeys.DisableSysFx]);
        Assert.Equal(1u, captureBatch[XearPropertyKeys.MagicVoiceEnable]);
        Assert.Equal(3u, captureBatch[XearPropertyKeys.MagicVoiceMode]);
        Assert.Equal(1u, captureBatch[XearPropertyKeys.EncEnable]);
        Assert.Equal(18u, captureBatch[XearPropertyKeys.EncStrength]);
        Assert.Equal(1u, captureBatch[XearPropertyKeys.EncSelfCalib]);
        Assert.Equal(1u, captureBatch[XearPropertyKeys.MicEchoEnable]);
        Assert.Equal(unchecked((uint)-3), captureBatch[XearPropertyKeys.MicEchoLevel]);
    }

    [Fact]
    public void EqualizerPresets_AllHaveTenClampedBands()
    {
        Assert.True(EqualizerPresets.All.Count >= 8);
        foreach (var preset in EqualizerPresets.All)
        {
            Assert.Equal(10, preset.BandsDb.Length);
            Assert.All(preset.BandsDb, db => Assert.InRange(db, -20, 20));
        }
    }
}
