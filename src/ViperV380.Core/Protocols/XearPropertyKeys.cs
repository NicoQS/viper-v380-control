namespace ViperV380.Core.Protocols;

public readonly record struct AudioPropertyKey(Guid FormatId, uint PropertyId)
{
    public string ToRegistryValueName() => $"{{{FormatId.ToString().ToLowerInvariant()}}},{PropertyId}";
}

public static class XearPropertyKeys
{
    // Hardware / Driver identifiers
    public const string UsbHardwareIdFragment = "VID_260D&PID_2002";
    public const uint DefaultViperV380FeatureMask = 0x003E1084u;

    // Kernel Streaming 7.1 Virtual Surround & Hardware Sidetone topology node subtypes
    public static readonly Guid KsPropSetIdAudio = new("45FFAAA0-6E1B-11D0-BCF2-444553540000");
    public const uint KsPropertyVirtualSurroundId = 0x1Cu;
    public static readonly Guid KsNodeTypeDevSpecific = new("941C7AC0-C559-11D0-8A2B-00A0C9255AC1");
    public static readonly Guid KsNodeTypeSum = new("DA441A60-C556-11D0-8A2B-00A0C9255AC1");
    public static readonly Guid KsNodeTypeVolume = new("3A5ACC00-C557-11D0-8A2B-00A0C9255AC1");
    public static readonly Guid KsNodeTypeMute = new("02B223C0-C557-11D0-8A2B-00A0C9255AC1");
    public static readonly Guid XearSurroundHeadphoneNodeSubtype = new("C7600B33-1AA6-4383-918D-30D848BBAD3E");

    // Windows Endpoint & APO system property keys
    public static readonly AudioPropertyKey DisableSysFx = new(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 5);
    public static readonly AudioPropertyKey SfxProcessingModesSupportedForStreaming = new(new Guid("D3993A3F-99C2-4402-B5EC-A92A0367664B"), 5);
    public static readonly AudioPropertyKey MfxProcessingModesSupportedForStreaming = new(new Guid("D3993A3F-99C2-4402-B5EC-A92A0367664B"), 6);

    // Feature mask (populated by VIPER380.sys)
    private static readonly Guid FeatureMaskGuid = new("2C6E2B76-562D-4584-B829-19A5BCC0D5B9");
    public static readonly AudioPropertyKey FeatureMaskPrimary = new(FeatureMaskGuid, 0);
    public static readonly AudioPropertyKey FeatureMaskSecondary = new(FeatureMaskGuid, 1);

    // 10-Band Equalizer (Render GFX, bit 2)
    private static readonly Guid EqGuid = new("BD341FFB-9FD1-4ED4-8159-7999D546EA8A");
    public static readonly AudioPropertyKey EqEnable = new(EqGuid, 0);
    public static AudioPropertyKey EqBand(int bandIndex)
    {
        if (bandIndex is < 0 or >= 10)
        {
            throw new ArgumentOutOfRangeException(nameof(bandIndex), "EQ band index must be between 0 and 9.");
        }
        return new AudioPropertyKey(EqGuid, (uint)(bandIndex + 1));
    }

    // Xear Audio Brilliant (b21), Voice Clarity (b18), Dynamic Bass (b19), Smart Volume (b20)
    private static readonly Guid XearEnhancementsGuid = new("5E96E4D9-FF2C-4D84-9BD6-FE10CF815009");
    public static readonly AudioPropertyKey AudioBrilliantEnable = new(XearEnhancementsGuid, 0);
    public static readonly AudioPropertyKey AudioBrilliantLevel = new(XearEnhancementsGuid, 1);
    public static readonly AudioPropertyKey VoiceClarityEnable = new(XearEnhancementsGuid, 2);
    public static readonly AudioPropertyKey VoiceClarityLevel = new(XearEnhancementsGuid, 3);
    public static readonly AudioPropertyKey VoiceClarityNoiseSuppression = new(XearEnhancementsGuid, 4);
    public static readonly AudioPropertyKey DynamicBassEnable = new(XearEnhancementsGuid, 5);
    public static readonly AudioPropertyKey DynamicBassMode = new(XearEnhancementsGuid, 6);
    public static readonly AudioPropertyKey DynamicBassLevel = new(XearEnhancementsGuid, 7);
    public static readonly AudioPropertyKey DynamicBassCutoff = new(XearEnhancementsGuid, 8);
    public static readonly AudioPropertyKey SmartVolumeEnable = new(XearEnhancementsGuid, 9);
    public static readonly AudioPropertyKey SmartVolumeLevel = new(XearEnhancementsGuid, 10);
    public static readonly AudioPropertyKey SmartVolumeMode = new(XearEnhancementsGuid, 11);

    // Xear Surround Max (Render LFX, bit 7)
    private static readonly Guid SurroundGuid = new("C020CDBF-756F-4B6D-9031-BE6E20CF1C9F");
    public static readonly AudioPropertyKey SurroundEnable = new(SurroundGuid, 0);
    public static readonly AudioPropertyKey SurroundUseHeadphone = new(SurroundGuid, 1);
    public static readonly AudioPropertyKey SurroundRoomSize = new(SurroundGuid, 2);
    public static readonly AudioPropertyKey SurroundMode = new(SurroundGuid, 5);
    public static readonly AudioPropertyKey SurroundMaxEnable = new(SurroundGuid, 8);
    public static readonly AudioPropertyKey ChannelCopyLfxEnable = new(new Guid("31AF2432-4E37-47C5-9785-9D9529E07129"), 0);

    // Capture SFX: Xear Magic Voice (bit 17) & Microphone Echo (bit 15|17)
    private static readonly Guid MicEffectsGuid = new("3BC6329A-2397-4FF3-92F5-2CD9894BB889");
    public static readonly AudioPropertyKey MicEchoEnable = new(MicEffectsGuid, 0);
    public static readonly AudioPropertyKey MicEchoLevel = new(MicEffectsGuid, 1);
    public static readonly AudioPropertyKey MagicVoiceEnable = new(MicEffectsGuid, 2);
    public static readonly AudioPropertyKey MagicVoiceMode = new(MicEffectsGuid, 3);

    // Capture SFX: Xear ENC (bit 12)
    private static readonly Guid EncGuid = new("A9334B7E-12FD-4918-B565-461073332B91");
    public static readonly AudioPropertyKey EncEnable = new(EncGuid, 1);
    public static readonly AudioPropertyKey EncSelfCalib = new(EncGuid, 2);
    public static readonly AudioPropertyKey EncStrength = new(EncGuid, 25);
}
