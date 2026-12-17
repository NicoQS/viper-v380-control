using ViperV380.Core.Models;

namespace ViperV380.Core.Protocols;

public readonly record struct XearPropertyWrite(AudioPropertyKey Key, uint Value);

public sealed record XearFeatureCapabilities(
    uint RawMask,
    bool Equalizer,
    bool SurroundMax,
    bool Enc,
    bool MagicVoice,
    bool MicEcho,
    bool VoiceClarity,
    bool DynamicBass,
    bool SmartVolume,
    bool AudioBrilliant,
    bool EnvironmentReverb,
    bool KeyShifting,
    bool VocalFading);

public sealed record EqualizerPreset(string Name, string Description, int[] BandsDb);

public sealed record VoiceEffectPreset(
    string Name,
    string Subtitle,
    string LatamProfileNote,
    bool MagicEnabled,
    MagicVoiceMode MagicMode,
    bool EchoEnabled,
    int EchoLevelDb,
    bool EncEnabled,
    int EncStrengthDb,
    int MicVolume);

public static class VoiceEffectPresets
{
    // Calibrated to Riot Games LATAM vocal design using all native C-Media Capture APO controls:
    // Xear Magic Voice (4 base modes) + Microphone Echo (-12..+12 dB) + Xear ENC (8..20 dB) + Mic Gain (%).
    public static readonly IReadOnlyList<VoiceEffectPreset> All =
    [
        new(
            Name: "Voz Natural",
            Subtitle: "Sin modulación • ENC 14 dB",
            LatamProfileNote: "Voz natural limpia para partidas competitivas y llamadas normales.",
            MagicEnabled: false, MagicMode: MagicVoiceMode.Monster,
            EchoEnabled: false, EchoLevelDb: -6,
            EncEnabled: true, EncStrengthDb: 14, MicVolume: 85),
        new(
            Name: "Mordekaiser",
            Subtitle: "Monstruo • Eco +7 dB • ENC 10 dB",
            LatamProfileNote: "LATAM: voz grave de ultratumba con reverberación metálica densa (Reino de la Muerte / armadura). Habla pausado y grave.",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Monster,
            EchoEnabled: true, EchoLevelDb: 7,
            EncEnabled: true, EncStrengthDb: 10, MicVolume: 90),
        new(
            Name: "Aatrox",
            Subtitle: "Monstruo • Eco +9 dB • ENC 8 dB",
            LatamProfileNote: "LATAM: grito furioso con alta ganancia/compresión y cola amplia de catacumba. ENC bajo conserva el cuerpo gutural.",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Monster,
            EchoEnabled: true, EchoLevelDb: 9,
            EncEnabled: true, EncStrengthDb: 8, MicVolume: 96),
        new(
            Name: "Cho'Gath",
            Subtitle: "Monstruo • Eco +12 dB • ENC 8 dB",
            LatamProfileNote: "LATAM: subgrave colosal del Vacío con reverberación cavernosa al máximo (+12 dB).",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Monster,
            EchoEnabled: true, EchoLevelDb: 12,
            EncEnabled: true, EncStrengthDb: 8, MicVolume: 94),
        new(
            Name: "Darius",
            Subtitle: "Masculina • Eco -8 dB • ENC 14 dB",
            LatamProfileNote: "LATAM: barítono noxiano pesado y directo, con presencia grave y eco mínimo casi seco.",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Male,
            EchoEnabled: true, EchoLevelDb: -8,
            EncEnabled: true, EncStrengthDb: 14, MicVolume: 92),
        new(
            Name: "Jhin",
            Subtitle: "Masculina • Eco +3 dB • ENC 16 dB",
            LatamProfileNote: "LATAM: dicción teatral muy limpia y articulada con reverb controlada de sala de ópera (+3 dB).",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Male,
            EchoEnabled: true, EchoLevelDb: 3,
            EncEnabled: true, EncStrengthDb: 16, MicVolume: 86),
        new(
            Name: "Teemo",
            Subtitle: "Caricatura • Seca • ENC 16 dB",
            LatamProfileNote: "LATAM: registro agudo Yordle con micrófono cercano y sin eco para mantener la voz juguetona y nítida.",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Cartoon,
            EchoEnabled: false, EchoLevelDb: -12,
            EncEnabled: true, EncStrengthDb: 16, MicVolume: 84),
        new(
            Name: "Lulu",
            Subtitle: "Caricatura • Eco +2 dB • ENC 14 dB",
            LatamProfileNote: "LATAM: voz aguda y excéntrica de hada con eco etéreo suave (+2 dB) del Claro.",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Cartoon,
            EchoEnabled: true, EchoLevelDb: 2,
            EncEnabled: true, EncStrengthDb: 14, MicVolume: 84),
        new(
            Name: "Jinx",
            Subtitle: "Femenina • Seca • ENC 12 dB",
            LatamProfileNote: "LATAM: timbre agudo, explosivo y seco con alta ganancia para cambios rápidos de volumen.",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Female,
            EchoEnabled: false, EchoLevelDb: -12,
            EncEnabled: true, EncStrengthDb: 12, MicVolume: 92),
        new(
            Name: "Ahri",
            Subtitle: "Femenina • Eco +1 dB • ENC 16 dB",
            LatamProfileNote: "LATAM: voz suave, limpia e íntima con un toque mínimo de eco místico (+1 dB).",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Female,
            EchoEnabled: true, EchoLevelDb: 1,
            EncEnabled: true, EncStrengthDb: 16, MicVolume: 82),
        new(
            Name: "Anunciadora de la Grieta",
            Subtitle: "Femenina • Eco +8 dB • ENC 18 dB",
            LatamProfileNote: "LATAM: estilo altavoz de estadio ('¡Asesinato séxtuple!') con banda cerrada (ENC 18 dB) y reverb épica (+8 dB).",
            MagicEnabled: true, MagicMode: MagicVoiceMode.Female,
            EchoEnabled: true, EchoLevelDb: 8,
            EncEnabled: true, EncStrengthDb: 18, MicVolume: 88),
        new(
            Name: "Eco de Estadio (Tu Voz)",
            Subtitle: "Sin cambio de tono • Eco +8 dB",
            LatamProfileNote: "Tu voz natural proyectada con reverberación amplia de arena (+8 dB).",
            MagicEnabled: false, MagicMode: MagicVoiceMode.Monster,
            EchoEnabled: true, EchoLevelDb: 8,
            EncEnabled: true, EncStrengthDb: 16, MicVolume: 86)
    ];
}

public static class EqualizerPresets
{
    public static readonly IReadOnlyList<EqualizerPreset> All =
    [
        new("Plano", "Respuesta neutra sin modificaciones", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        new("CS2 Competitivo", "Recorta explosiones y realza pasos, recargas y voces (HRTF estéreo)", [-6, -5, -3, -1, 1, 3, 6, 7, 5, 2]),
        new("Música y Uso Diario", "Curva equilibrada y cálida para los drivers de 53 mm del V380", [3, 2, 1, 0, -1, 0, 2, 3, 4, 3]),
        new("Pasos FPS", "Realce agresivo en medios-agudos para pasos direccionales", [-4, -2, 0, 1, 2, 4, 6, 7, 5, 3]),
        new("Claridad Competitiva", "Graves controlados, voces limpias y escena precisa", [-3, -1, 0, 2, 3, 4, 4, 5, 3, 2]),
        new("Graves Profundos", "Subgraves con cuerpo sin ensuciar las voces", [7, 6, 4, 2, 0, 0, 1, 2, 2, 1]),
        new("Cine 7.1", "Rango dinámico amplio para películas y juegos inmersivos", [5, 4, 2, 0, -1, 1, 3, 4, 4, 3]),
        new("Estudio Referencia", "Corrección sutil de respuesta plana para monitoreo", [1, 0, -1, 0, 1, 1, 0, 1, 2, 1]),
        new("Vocal / Podcast", "Voces al frente reduciendo retumbe y sibilancias", [-4, -3, -1, 2, 4, 5, 4, 2, -1, -2]),
        new("Rock / Metal", "Batería contundente, guitarras definidas y platillos nítidos", [4, 3, 1, -1, -2, 0, 3, 4, 5, 4]),
        new("Electrónica / EDM", "Extensión en subgraves y sintetizadores brillantes", [6, 5, 3, 0, -2, 0, 2, 4, 5, 4]),
        new("Modo Noche", "Graves y agudos suaves para sesiones a bajo volumen", [-3, -2, 0, 2, 3, 3, 2, 1, -1, -2])
    ];
}

public static class XearDspCodec
{
    public static uint EncodeSignedInt32(int value, int min, int max)
    {
        int clamped = Math.Clamp(value, min, max);
        return unchecked((uint)clamped);
    }

    public static int DecodeSignedInt32(uint raw) => unchecked((int)raw);

    public static uint EncodeDynamicBassCutoff(int hz)
    {
        int clamped = Math.Clamp(hz, 100, 400);
        int step = (int)Math.Round(clamped / 50.0);
        return (uint)Math.Clamp(step, 2, 8);
    }

    public static int DecodeDynamicBassCutoff(uint raw) => (int)Math.Clamp(raw, 2u, 8u) * 50;

    public static XearFeatureCapabilities DecodeFeatureMask(uint mask) => new(
        RawMask: mask,
        Equalizer: (mask & (1u << 2)) != 0,
        SurroundMax: (mask & (1u << 7)) != 0,
        Enc: (mask & (1u << 12)) != 0,
        MagicVoice: (mask & (1u << 17)) != 0,
        MicEcho: (mask & ((1u << 15) | (1u << 17))) != 0,
        VoiceClarity: (mask & (1u << 18)) != 0,
        DynamicBass: (mask & (1u << 19)) != 0,
        SmartVolume: (mask & (1u << 20)) != 0,
        AudioBrilliant: (mask & (1u << 21)) != 0,
        EnvironmentReverb: (mask & (1u << 1)) != 0,
        KeyShifting: (mask & (1u << 13)) != 0,
        VocalFading: (mask & (1u << 14)) != 0);

    public static IReadOnlyList<XearPropertyWrite> BuildRenderPropertyBatch(HeadsetProfile profile)
    {
        profile.Normalize();
        var writes = new List<XearPropertyWrite>(32)
        {
            // Ensure Windows APO processing is active
            new(XearPropertyKeys.DisableSysFx, 0u),

            // 10-Band Equalizer
            new(XearPropertyKeys.EqEnable, profile.Equalizer.Enabled ? 1u : 0u)
        };

        for (int i = 0; i < EqualizerSettings.BandCount; i++)
        {
            writes.Add(new(
                XearPropertyKeys.EqBand(i),
                EncodeSignedInt32(profile.Equalizer.BandsDb[i], EqualizerSettings.MinDb, EqualizerSettings.MaxDb)));
        }

        // Xear Audio Brilliant (Unlocked)
        writes.Add(new(XearPropertyKeys.AudioBrilliantEnable, profile.XearRender.AudioBrilliantEnabled ? 1u : 0u));
        writes.Add(new(XearPropertyKeys.AudioBrilliantLevel, (uint)Math.Clamp(profile.XearRender.AudioBrilliantLevel, 0, 6)));

        // Xear Voice Clarity
        writes.Add(new(XearPropertyKeys.VoiceClarityEnable, profile.XearRender.VoiceClarityEnabled ? 1u : 0u));
        writes.Add(new(XearPropertyKeys.VoiceClarityLevel, (uint)Math.Clamp(profile.XearRender.VoiceClarityLevel, 0, 6)));
        writes.Add(new(XearPropertyKeys.VoiceClarityNoiseSuppression, (uint)Math.Clamp(profile.XearRender.VoiceClarityNoiseSuppressionDb, 0, 20)));

        // Xear Dynamic Bass (Unlocked)
        writes.Add(new(XearPropertyKeys.DynamicBassEnable, profile.XearRender.DynamicBassEnabled ? 1u : 0u));
        writes.Add(new(XearPropertyKeys.DynamicBassMode, (uint)Math.Clamp((int)profile.XearRender.DynamicBassMode, 0, 1)));
        writes.Add(new(XearPropertyKeys.DynamicBassLevel, (uint)Math.Clamp(profile.XearRender.DynamicBassLevel, 0, 10)));
        writes.Add(new(XearPropertyKeys.DynamicBassCutoff, EncodeDynamicBassCutoff(profile.XearRender.DynamicBassCutoffHz)));

        // Xear Smart Volume (Unlocked)
        writes.Add(new(XearPropertyKeys.SmartVolumeEnable, profile.XearRender.SmartVolumeEnabled ? 1u : 0u));
        writes.Add(new(XearPropertyKeys.SmartVolumeLevel, (uint)Math.Clamp(profile.XearRender.SmartVolumeLevel, 0, 100)));
        writes.Add(new(XearPropertyKeys.SmartVolumeMode, (uint)profile.XearRender.SmartVolumeMode));

        // Xear Surround Max (Unlocked)
        writes.Add(new(XearPropertyKeys.SurroundUseHeadphone, 1u));
        writes.Add(new(XearPropertyKeys.SurroundRoomSize, (uint)profile.XearRender.SurroundMaxRoomSize));
        writes.Add(new(XearPropertyKeys.SurroundMode, (uint)profile.XearRender.SurroundMaxMode));
        writes.Add(new(XearPropertyKeys.SurroundMaxEnable, profile.XearRender.SurroundMaxEnabled ? 1u : 0u));

        return writes;
    }

    public static IReadOnlyList<XearPropertyWrite> BuildCapturePropertyBatch(HeadsetProfile profile)
    {
        profile.Normalize();
        return
        [
            new(XearPropertyKeys.DisableSysFx, 0u),

            // Xear Magic Voice (Fixed!)
            new(XearPropertyKeys.MagicVoiceMode, (uint)Math.Clamp((int)profile.Microphone.MagicVoiceMode, 0, 3)),
            new(XearPropertyKeys.MagicVoiceEnable, profile.Microphone.MagicVoiceEnabled ? 1u : 0u),

            // Xear ENC + Unlocked Noise Cancellation Strength (8..20 dB) & Self-Calibration
            new(XearPropertyKeys.EncStrength, (uint)Math.Clamp(profile.Microphone.EncStrengthDb, 8, 20)),
            new(XearPropertyKeys.EncSelfCalib, profile.Microphone.EncSelfCalibration ? 1u : 0u),
            new(XearPropertyKeys.EncEnable, profile.Microphone.EncEnabled ? 1u : 0u),

            // Unlocked Microphone Echo (-12..+12 dB)
            new(XearPropertyKeys.MicEchoLevel, EncodeSignedInt32(profile.Microphone.MicEchoLevelDb, -12, 12)),
            new(XearPropertyKeys.MicEchoEnable, profile.Microphone.MicEchoEnabled ? 1u : 0u)
        ];
    }
}
