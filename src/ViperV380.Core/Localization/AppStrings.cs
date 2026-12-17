using ViperV380.Core.Models;
using ViperV380.Core.Protocols;

namespace ViperV380.Core.Localization;

public static class AppStrings
{
    private static volatile string _activeLanguage = "es";

    public static string ActiveLanguage
    {
        get => _activeLanguage;
        set => _activeLanguage = NormalizeLanguage(value);
    }

    public static bool IsEnglish => string.Equals(_activeLanguage, "en", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeLanguage(string? language)
    {
        if (!string.IsNullOrWhiteSpace(language) &&
            language.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        return "es";
    }

    public static string T(string key) => Get(_activeLanguage, key);

    public static string Get(string language, string key)
    {
        var table = NormalizeLanguage(language) == "en" ? En : Es;
        if (table.TryGetValue(key, out string? value))
        {
            return value;
        }

        return Es.TryGetValue(key, out string? fallback) ? fallback : key;
    }

    public static IReadOnlyCollection<string> AllSpanishKeys => Es.Keys;
    public static IReadOnlyCollection<string> AllEnglishKeys => En.Keys;

    public static string FormatMagicMode(string language, MagicVoiceMode mode)
    {
        bool en = NormalizeLanguage(language) == "en";
        return mode switch
        {
            MagicVoiceMode.Monster => en ? "Monster" : "Monstruo",
            MagicVoiceMode.Cartoon => en ? "Cartoon" : "Caricatura",
            MagicVoiceMode.Male => en ? "Male" : "Masculina",
            MagicVoiceMode.Female => en ? "Female" : "Femenina",
            _ => en ? "Monster" : "Monstruo"
        };
    }

    public static string FormatEqPresetName(string language, string canonicalName)
    {
        if (NormalizeLanguage(language) != "en")
        {
            return canonicalName;
        }

        return canonicalName switch
        {
            "Plano" => "Flat",
            "CS2 Competitivo" => "CS2 Competitive",
            "Música y Uso Diario" => "Music & Daily Use",
            "Pasos FPS" => "FPS Footsteps",
            "Claridad Competitiva" => "Competitive Clarity",
            "Graves Profundos" => "Deep Bass",
            "Cine 7.1" => "Cinema 7.1",
            "Estudio Referencia" => "Studio Reference",
            "Vocal / Podcast" => "Vocal / Podcast",
            "Rock / Metal" => "Rock / Metal",
            "Electrónica / EDM" => "Electronic / EDM",
            "Modo Noche" => "Night Mode",
            "Personalizado" => "Custom",
            _ => canonicalName
        };
    }

    public static (string Name, string Subtitle, string Note) FormatVoicePreset(string language, VoiceEffectPreset preset)
    {
        if (NormalizeLanguage(language) != "en")
        {
            return (preset.Name, preset.Subtitle, preset.LatamProfileNote);
        }

        return preset.Name switch
        {
            "Voz Natural" => (
                "Natural Voice",
                "No modulation • ENC 14 dB",
                "Clean natural voice for competitive matches and everyday calls."),
            "Mordekaiser" => (
                "Mordekaiser",
                "Monster • Echo +7 dB • ENC 10 dB",
                "Deep underworld timbre with dense metallic reverb (Death Realm armor). Speak slowly and low."),
            "Aatrox" => (
                "Aatrox",
                "Monster • Echo +9 dB • ENC 8 dB",
                "Furious Darkin projection with high gain and wide cavern tail. Lower ENC keeps guttural weight."),
            "Cho'Gath" => (
                "Cho'Gath",
                "Monster • Echo +12 dB • ENC 8 dB",
                "Colossal Void sub-bass rumble with maximum cavernous reverb (+12 dB)."),
            "Darius" => (
                "Darius",
                "Male • Echo -8 dB • ENC 14 dB",
                "Heavy, direct Noxian baritone with strong chest weight and almost dry acoustics."),
            "Jhin" => (
                "Jhin",
                "Male • Echo +3 dB • ENC 16 dB",
                "Clean theatrical diction with controlled opera-hall reverb (+3 dB)."),
            "Teemo" => (
                "Teemo",
                "Cartoon • Dry • ENC 16 dB",
                "High-pitched Yordle register with close dry mic presence for playful clarity."),
            "Lulu" => (
                "Lulu",
                "Cartoon • Echo +2 dB • ENC 14 dB",
                "Bright eccentric Fae pitch with light ethereal Glade reverb (+2 dB)."),
            "Jinx" => (
                "Jinx",
                "Female • Dry • ENC 12 dB",
                "Bright, punchy, dry tone with high mic gain for rapid dynamic shifts."),
            "Ahri" => (
                "Ahri",
                "Female • Echo +1 dB • ENC 16 dB",
                "Smooth, clean, intimate tone with a subtle mystical echo touch (+1 dB)."),
            "Anunciadora de la Grieta" => (
                "Rift Announcer",
                "Female • Echo +8 dB • ENC 18 dB",
                "Arena PA announcer style ('Pentakill!') with tight noise gating (ENC 18 dB) and epic reverb (+8 dB)."),
            "Eco de Estadio (Tu Voz)" => (
                "Arena Echo (Your Voice)",
                "No pitch shift • Echo +8 dB",
                "Your natural voice projected with wide stadium reverberation (+8 dB)."),
            _ => (preset.Name, preset.Subtitle, preset.LatamProfileNote)
        };
    }

    private static readonly Dictionary<string, string> Es = new(StringComparer.Ordinal)
    {
        ["AppSubtitle"] = "Consola Nativa Xear DSP e Iluminación HID",
        ["BadgeAudioOk"] = "AUDIO OK",
        ["BadgeAudioMuted"] = "AUDIO MUDO",
        ["BadgeAudioOff"] = "AUDIO OFF",
        ["BadgeMicOk"] = "MIC OK",
        ["BadgeMicMuted"] = "MIC MUDO",
        ["BadgeMicOff"] = "MIC OFF",
        ["BadgeHidOk"] = "LED HID OK",
        ["BadgeHidOff"] = "LED OFF",
        ["BadgeVoipOk"] = "APO VoIP OK",
        ["BadgeVoipFix"] = "REPARAR VoIP",

        ["BtnNewProfile"] = "+ Nuevo",
        ["BtnRenameProfile"] = "Renombrar",
        ["BtnDeleteProfile"] = "Eliminar",
        ["BtnResetProfile"] = "Restablecer",

        ["NavSections"] = "SECCIONES",
        ["NavAudio"] = "Audio y EQ 7.1",
        ["NavMic"] = "Micrófono y Voz",
        ["NavLolVoices"] = "Voces de LOL",
        ["NavRgb"] = "Iluminación RGB",
        ["NavSystem"] = "Sistema y Diagnóstico",
        ["QuickActions"] = "ACCIONES RÁPIDAS",
        ["BtnReapplyProfile"] = "Reaplicar perfil",
        ["BtnHideToTray"] = "Ocultar en bandeja",

        ["MasterOutputTitle"] = "Salida Maestra y Medidor Estéreo",
        ["ToggleLinkLR"] = "Vincular L/R",
        ["ToggleMuteAudio"] = "Silenciar audio",
        ["MasterOutputDesc"] = "Controla el volumen real de Windows de tus Viper V380 (el mismo de la barra de tareas), balance L/R y señal en vivo.",
        ["LabelMaster"] = "Maestro",
        ["LabelLeft"] = "Izquierdo",
        ["LabelRight"] = "Derecho",

        ["Surround71Title"] = "Sonido Envolvente 7.1",
        ["Surround71Desc"] = "Virtualización de 8 canales por hardware C-Media. Para CS2 se recomienda dejarlo desactivado y usar el HRTF estéreo del juego.",
        ["ToggleSurround71"] = "Activar Surround 7.1",

        ["EqTitle"] = "Ecualizador Gráfico de 10 Bandas",
        ["ToggleActive"] = "Activo",
        ["LabelPreset"] = "Preajuste:",
        ["BtnEqFlat"] = "Plano (0 dB)",

        ["XearSuiteTitle"] = "Suite Xear Pro DSP",
        ["BadgeUnlockedSuite"] = "MOTORES OCULTOS DEL DRIVER DESBLOQUEADOS (0x003E1084)",
        ["BadgeUnlocked"] = "DESBLOQUEADO",
        ["BadgeUnlockedStrength"] = "FUERZA DESBLOQUEADA",

        ["DynBassDesc"] = "Extensión psicoacústica de subgraves para los drivers de 53 mm.",
        ["LabelBassLevel"] = "Nivel graves",
        ["LabelCutoff"] = "Frec. corte",
        ["LabelOutputMode"] = "Modo salida",
        ["RadioHeadphones"] = "Auriculares",
        ["RadioSpeakers"] = "Altavoces",

        ["SurrMaxDesc"] = "Expande el escenario estéreo con acústica virtual de sala (ideal para cine y juegos single-player).",
        ["LabelRoomSize"] = "Tamaño sala",
        ["RadioRoomSmall"] = "Pequeña",
        ["RadioRoomMed"] = "Mediana",
        ["RadioRoomLarge"] = "Grande",
        ["LabelContent"] = "Contenido",
        ["RadioMusicGaming"] = "Música / Juegos",
        ["RadioMovie"] = "Cine",

        ["AudioBrilliantDesc"] = "Restaura nitidez en altas frecuencias, transitorios de pasos y detalle en audio comprimido.",
        ["LabelDetailLevel"] = "Nivel detalle",

        ["SmartVolDesc"] = "Normalizador dinámico en tiempo real para nivelar explosiones fuertes y diálogos bajos.",
        ["LabelLevel"] = "Nivel",
        ["LabelReference"] = "Referencia",
        ["RadioMusic"] = "Música",
        ["RadioSpeech"] = "Voz",

        ["VoiceClarityDesc"] = "Mejora la inteligibilidad de las voces entrantes (Discord / chat de equipo) y reduce siseo de fondo.",
        ["LabelIntensity"] = "Intensidad",
        ["LabelReduction"] = "Reducción",

        ["VoipBannerTitle"] = "Bypass de APO en Discord / VoIP detectado",
        ["VoipBannerDesc"] = "El driver de fábrica solo registra modo DEFAULT en captura. Repara el APO VoIP, reinicia Audio de Windows y en Discord elige Subsistema de audio Estándar (o Legacy) sin Omitir procesamiento del sistema.",
        ["BtnRepairVoip"] = "Reparar APO VoIP (Admin)",
        ["BtnRestartAudioShort"] = "Reiniciar Audio (Admin)",

        ["MicCardTitle"] = "Entrada de Micrófono y Retorno en Vivo",
        ["ToggleMuteMic"] = "Silenciar micrófono",
        ["LabelGain"] = "Ganancia",
        ["LabelLiveLevel"] = "Nivel en vivo",
        ["ToggleListenMic"] = "Escuchar este micrófono (prueba en vivo con Magic Voice / Eco / ENC)",
        ["ListenMicHint"] = "Reproduce tu micrófono procesado por tus auriculares para probar exactamente cómo te escuchan en Discord. Se apaga automáticamente al cerrar la app.",
        ["ToggleSidetoneAvailable"] = "Retorno por hardware (voz cruda, sin latencia)",
        ["ToggleSidetoneUnavailable"] = "Retorno por hardware (no expuesto por el driver)",

        ["MagicVoiceTitle"] = "Xear Magic Voice (Modulador de Voz)",
        ["ToggleMagicVoice"] = "Activar modulador",
        ["MagicVoiceDesc"] = "Motores nativos del chip C-Media CM6533 (sin consumo extra de CPU):",
        ["LolBannerTitle"] = "Preajustes calibrados estilo doblaje latino (LATAM)",
        ["LolBannerDesc"] = "Encuentra todos los campeones agrupados en la pestaña Voces de LOL (0% CPU/GPU).",
        ["BtnOpenLolVoices"] = "Abrir Voces de LOL →",

        ["EncDesc"] = "Cancelación de ruido ambiental (teclado, ventiladores) con control fino de 8 a 20 dB.",
        ["ToggleEncSelfCalib"] = "Autocalibración adaptativa de ambiente",

        ["MicEchoTitle"] = "Eco de Micrófono",
        ["MicEchoDesc"] = "Reverberación / eco vocal en tiempo real integrado en el APO de captura.",
        ["LabelDepth"] = "Profundidad",

        ["LolTitle"] = "Voces de LOL (Doblaje Latino — Motor Nativo Xear)",
        ["LolBadge"] = "0% CPU / 0% GPU • SIN INSTALACIONES",
        ["BtnResetNaturalVoice"] = "Volver a Voz Natural",
        ["ToggleLolListenMic"] = "Escucharme en vivo",
        ["LolDesc"] = "Cada campeón calibra los 4 controles reales del APO de captura del Viper V380 (Magic Voice, Eco de Micrófono en dB, ENC en dB y Ganancia) según el perfil vocal LATAM. Activa 'Escucharme en vivo' para probar tu voz al instante.",
        ["LolActiveProfilePrefix"] = "Perfil activo:",
        ["LolCustomProfileTitle"] = "Perfil activo: Ajuste personalizado",
        ["LolCustomProfileNote"] = "Combinación personalizada activa en el APO de captura del Viper V380.",
        ["LolFineTuneTitle"] = "Ajuste Fino en Vivo",
        ["LolEchoLabel"] = "Eco de Micrófono",
        ["LolEncLabel"] = "Compresión / ENC",
        ["LolGainLabel"] = "Ganancia de Micrófono",
        ["Off"] = "Apagado",
        ["On"] = "ACTIVO",
        ["MutedShort"] = "MUDO",

        ["RgbTitle"] = "Iluminación RGB Nativa por USB HID",
        ["ToggleLedPower"] = "Encender LEDs",
        ["LabelAnimationMode"] = "Modo de animación",
        ["RadioLedConstant"] = "Fijo",
        ["RadioLedStreaming"] = "Flujo",
        ["RadioLedBreathing"] = "Respiración",
        ["RadioLedNeon"] = "Neón",
        ["RadioLedRhythm"] = "Ritmo",
        ["LabelRed"] = "Rojo",
        ["LabelGreen"] = "Verde",
        ["LabelBlue"] = "Azul",
        ["LabelBrightness"] = "Brillo",
        ["LabelSpeed"] = "Velocidad",
        ["LabelQuickColors"] = "Colores rápidos",
        ["LedOffText"] = "APAGADO",

        ["SystemStartupTitle"] = "Inicio, Idioma y Comportamiento",
        ["LabelLanguage"] = "Idioma de la interfaz",
        ["ToggleStartWithWindows"] = "Iniciar silenciosamente en la bandeja con Windows",
        ["ToggleMinimizeToTray"] = "Ocultar en la bandeja al cerrar la ventana",
        ["ToggleAutoApply"] = "Reaplicar perfil automáticamente al reconectar USB",
        ["ToggleSyncButtons"] = "Sincronizar botones físicos del cable (Mic / 7.1 / ENC)",
        ["LegacyDetected"] = "Detectado: Startup\\Patriot Viper V380.lnk (abre la ventana vieja al iniciar sesión).",
        ["LegacyClean"] = "Limpio: El inicio automático antiguo de Patriot Viper V380 está desactivado.",
        ["BtnDisableLegacy"] = "Desactivar ventana emergente vieja de Patriot",

        ["SystemVoipTitle"] = "APO VoIP (Discord / Zoom / OBS) y Audio",
        ["SystemVoipDesc"] = "Registra los modos COMMUNICATIONS, SPEECH y MEDIA en el APO de captura con copia de seguridad automática. En Discord usa Subsistema de audio Estándar o Legacy y desactiva Omitir procesamiento del sistema.",
        ["VoipConnectMic"] = "Conecta el micrófono Viper V380 para inspeccionar los modos del APO de captura.",
        ["BtnRestartAudioFull"] = "Reiniciar Audio de Windows (Admin)",
        ["BtnRestoreBackup"] = "Restaurar respaldo",

        ["DiagTitle"] = "Diagnóstico de Hardware y Registro de Actividad",
        ["BtnOpenConfigFolder"] = "Abrir carpeta de config",
        ["BtnRefreshHardware"] = "Actualizar hardware",
        ["BtnRunProbe"] = "Ejecutar prueba en vivo",

        ["Disconnected"] = "Desconectado",
        ["TelemetryRender"] = "Salida ",
        ["TelemetryCapture"] = "Captura",
        ["TelemetryHid"] = "LED HID",
        ["TelemetryMask"] = "Máscara",
        ["TelemetryFile"] = "Archivo",

        ["DialogCancel"] = "Cancelar",
        ["DialogSave"] = "Guardar",
        ["DialogNewProfileTitle"] = "Nuevo perfil",
        ["DialogNewProfilePrompt"] = "Ingresa un nombre para el nuevo perfil (copiado del actual):",
        ["DialogRenameTitle"] = "Renombrar perfil",
        ["DialogRenamePrompt"] = "Ingresa el nuevo nombre del perfil:",
        ["DialogRenameDupMsg"] = "Ya existe un perfil con ese nombre.",
        ["DialogRenameDupTitle"] = "No se pudo renombrar",
        ["DialogDeleteMinMsg"] = "Debe permanecer al menos un perfil.",
        ["DialogDeleteMinTitle"] = "No se puede eliminar",
        ["DialogDeleteConfirmTitle"] = "Confirmar eliminación",
        ["DialogResetConfirmTitle"] = "Restablecer perfil",
        ["DialogStartupTitle"] = "Inicio con Windows",
        ["DialogLegacyTitle"] = "Limpieza de inicio antiguo",
        ["DialogRepairTitle"] = "Reparación de APO VoIP",
        ["DialogRestoreTitle"] = "Restaurar respaldo APO",
        ["DialogRestartAudioTitle"] = "Reinicio de Audio de Windows",
        ["DialogProbeTitle"] = "Prueba de hardware en vivo (no destructiva)",
        ["DialogMicMonitorTitle"] = "Escuchar micrófono",

        ["TrayOpen"] = "Abrir Viper V380 Control",
        ["TrayProfilePrefix"] = "Perfil:",
        ["TrayMuteAudio"] = "Silenciar audio",
        ["TrayMuteMic"] = "Silenciar micrófono",
        ["TrayListenMic"] = "Escuchar micrófono (prueba)",
        ["TraySurround71"] = "Sonido Envolvente 7.1",
        ["TrayEq"] = "Ecualizador (10 bandas)",
        ["TrayEnc"] = "Cancelación de ruido ENC",
        ["TrayMagicVoice"] = "Voz Mágica",
        ["TrayRgb"] = "Iluminación RGB",
        ["TrayReapply"] = "Reaplicar perfil activo",
        ["TrayExit"] = "Salir",
        ["TrayDisconnected"] = "Viper V380 • Desconectado",
        ["TrayBothMuted"] = "(Audio y Mic mudos)",
        ["TrayMicMuted"] = "(Mic mudo)",
        ["TrayAudioMuted"] = "(Audio mudo)",

        ["SysStartupOpenErr"] = "No se pudo abrir la clave de inicio de Windows en el registro.",
        ["SysStartupEmptyPath"] = "La ruta del ejecutable está vacía.",
        ["SysStartupEnabled"] = "Inicio silencioso en bandeja habilitado al iniciar Windows.",
        ["SysStartupRemoved"] = "Entrada de inicio con Windows eliminada.",
        ["SysLegacyAlreadyOff"] = "El acceso directo antiguo de Patriot Viper V380 ya está desactivado.",
        ["SysNoActiveCapture"] = "No se encontró el micrófono Viper V380 activo.",
        ["SysUacLaunchErr"] = "No se pudo iniciar el asistente con permisos de Administrador.",
        ["SysUacCanceled"] = "Elevación UAC cancelada por el usuario.",
        ["SysRepairTimeout"] = "Tiempo de espera agotado en el asistente de reparación del APO.",
        ["SysRestoreDone"] = "Modos originales del APO de captura restaurados. Pulsa 'Reiniciar Audio de Windows' o reconecta el auricular.",
        ["SysRepairDone"] = "Modos VoIP del APO de captura (COMMUNICATIONS/SPEECH/MEDIA) habilitados. Pulsa 'Reiniciar Audio de Windows' o reconecta el auricular para que Discord/Zoom/OBS apliquen Magic Voice y ENC.",
        ["SysRestartTimeout"] = "Tiempo de espera agotado al reiniciar Audio de Windows.",
        ["SysRestartDone"] = "Servicios AudioEndpointBuilder y Audiosrv reiniciados correctamente. Cierra y vuelve a abrir Discord para aplicar los cambios.",
        ["SysAdminRequiredAudio"] = "Se requieren permisos de Administrador para reiniciar Audio de Windows."
    };

    private static readonly Dictionary<string, string> En = new(StringComparer.Ordinal)
    {
        ["AppSubtitle"] = "Native Xear DSP & USB HID Control Console",
        ["BadgeAudioOk"] = "AUDIO OK",
        ["BadgeAudioMuted"] = "AUDIO MUTED",
        ["BadgeAudioOff"] = "AUDIO OFF",
        ["BadgeMicOk"] = "MIC OK",
        ["BadgeMicMuted"] = "MIC MUTED",
        ["BadgeMicOff"] = "MIC OFF",
        ["BadgeHidOk"] = "HID LED OK",
        ["BadgeHidOff"] = "LED OFF",
        ["BadgeVoipOk"] = "VoIP APO OK",
        ["BadgeVoipFix"] = "REPAIR VoIP",

        ["BtnNewProfile"] = "+ New",
        ["BtnRenameProfile"] = "Rename",
        ["BtnDeleteProfile"] = "Delete",
        ["BtnResetProfile"] = "Reset",

        ["NavSections"] = "SECTIONS",
        ["NavAudio"] = "Audio & 7.1 EQ",
        ["NavMic"] = "Microphone & Voice",
        ["NavLolVoices"] = "LoL Voices",
        ["NavRgb"] = "RGB Lighting",
        ["NavSystem"] = "System & Diagnostics",
        ["QuickActions"] = "QUICK ACTIONS",
        ["BtnReapplyProfile"] = "Reapply profile",
        ["BtnHideToTray"] = "Hide to tray",

        ["MasterOutputTitle"] = "Master Output & Stereo Meter",
        ["ToggleLinkLR"] = "Link L/R",
        ["ToggleMuteAudio"] = "Mute audio",
        ["MasterOutputDesc"] = "Controls real Windows volume for your Viper V380 (same as the taskbar mixer), L/R balance, and live signal meter.",
        ["LabelMaster"] = "Master",
        ["LabelLeft"] = "Left",
        ["LabelRight"] = "Right",

        ["Surround71Title"] = "7.1 Virtual Surround",
        ["Surround71Desc"] = "C-Media 8-channel hardware virtualization. For CS2, keep it OFF so Source 2 native stereo HRTF stays accurate.",
        ["ToggleSurround71"] = "Enable 7.1 Surround",

        ["EqTitle"] = "10-Band Graphic Equalizer",
        ["ToggleActive"] = "Active",
        ["LabelPreset"] = "Preset:",
        ["BtnEqFlat"] = "Flat (0 dB)",

        ["XearSuiteTitle"] = "Xear Pro DSP Suite",
        ["BadgeUnlockedSuite"] = "HIDDEN DRIVER ENGINES UNLOCKED (0x003E1084)",
        ["BadgeUnlocked"] = "UNLOCKED",
        ["BadgeUnlockedStrength"] = "STRENGTH UNLOCKED",

        ["DynBassDesc"] = "Psychoacoustic sub-bass extension tuned for the 53 mm drivers.",
        ["LabelBassLevel"] = "Bass level",
        ["LabelCutoff"] = "Cut-off freq",
        ["LabelOutputMode"] = "Output mode",
        ["RadioHeadphones"] = "Headphones",
        ["RadioSpeakers"] = "Speakers",

        ["SurrMaxDesc"] = "Expands the stereo soundstage with virtual room acoustics (great for movies and single-player games).",
        ["LabelRoomSize"] = "Room size",
        ["RadioRoomSmall"] = "Small",
        ["RadioRoomMed"] = "Medium",
        ["RadioRoomLarge"] = "Large",
        ["LabelContent"] = "Content",
        ["RadioMusicGaming"] = "Music / Gaming",
        ["RadioMovie"] = "Movie",

        ["AudioBrilliantDesc"] = "Restores high-frequency crispness, footstep transients, and detail in compressed audio.",
        ["LabelDetailLevel"] = "Detail level",

        ["SmartVolDesc"] = "Real-time dynamic normalizer to balance loud explosions and quiet dialogue.",
        ["LabelLevel"] = "Level",
        ["LabelReference"] = "Reference",
        ["RadioMusic"] = "Music",
        ["RadioSpeech"] = "Speech",

        ["VoiceClarityDesc"] = "Boosts incoming voice intelligibility (Discord / team chat) and suppresses background hiss.",
        ["LabelIntensity"] = "Intensity",
        ["LabelReduction"] = "Reduction",

        ["VoipBannerTitle"] = "Discord / VoIP APO bypass detected",
        ["VoipBannerDesc"] = "The stock driver only registers DEFAULT capture mode. Repair the VoIP APO, restart Windows Audio, and in Discord select Standard (or Legacy) audio subsystem with Bypass System Processing OFF.",
        ["BtnRepairVoip"] = "Repair VoIP APO (Admin)",
        ["BtnRestartAudioShort"] = "Restart Audio (Admin)",

        ["MicCardTitle"] = "Microphone Input & Live Monitoring",
        ["ToggleMuteMic"] = "Mute microphone",
        ["LabelGain"] = "Gain",
        ["LabelLiveLevel"] = "Live level",
        ["ToggleListenMic"] = "Listen to this microphone (live test with Magic Voice / Echo / ENC)",
        ["ListenMicHint"] = "Routes your processed microphone back to your headphones so you hear exactly how you sound in Discord. Turns off automatically on exit.",
        ["ToggleSidetoneAvailable"] = "Hardware sidetone (raw voice, zero latency)",
        ["ToggleSidetoneUnavailable"] = "Hardware sidetone (not exposed by driver)",

        ["MagicVoiceTitle"] = "Xear Magic Voice (Voice Changer)",
        ["ToggleMagicVoice"] = "Enable voice changer",
        ["MagicVoiceDesc"] = "Native C-Media CM6533 engines (zero extra CPU usage):",
        ["LolBannerTitle"] = "Calibrated champion voice presets (LoL)",
        ["LolBannerDesc"] = "Find all champion presets grouped in the LoL Voices tab (0% CPU/GPU).",
        ["BtnOpenLolVoices"] = "Open LoL Voices →",

        ["EncDesc"] = "Environmental noise cancellation (keyboard, fans) with fine 8 to 20 dB control.",
        ["ToggleEncSelfCalib"] = "Adaptive environment self-calibration",

        ["MicEchoTitle"] = "Microphone Echo",
        ["MicEchoDesc"] = "Real-time vocal reverberation / echo built into the Capture APO.",
        ["LabelDepth"] = "Depth",

        ["LolTitle"] = "LoL Voices (Native Xear DSP Engine)",
        ["LolBadge"] = "0% CPU / 0% GPU • NO EXTRA INSTALLS",
        ["BtnResetNaturalVoice"] = "Back to Natural Voice",
        ["ToggleLolListenMic"] = "Listen to myself live",
        ["LolDesc"] = "Each champion calibrates all 4 native Viper V380 Capture APO controls (Magic Voice, Microphone Echo in dB, ENC in dB, and Mic Gain). Toggle 'Listen to myself live' to test your voice immediately.",
        ["LolActiveProfilePrefix"] = "Active preset:",
        ["LolCustomProfileTitle"] = "Active preset: Custom tuning",
        ["LolCustomProfileNote"] = "Custom combination active on the Viper V380 Capture APO.",
        ["LolFineTuneTitle"] = "Live Fine-Tuning",
        ["LolEchoLabel"] = "Microphone Echo",
        ["LolEncLabel"] = "Noise Gate / ENC",
        ["LolGainLabel"] = "Microphone Gain",
        ["Off"] = "Off",
        ["On"] = "LIVE",
        ["MutedShort"] = "MUTED",

        ["RgbTitle"] = "Native USB HID RGB Lighting",
        ["ToggleLedPower"] = "LED Power",
        ["LabelAnimationMode"] = "Animation mode",
        ["RadioLedConstant"] = "Constant",
        ["RadioLedStreaming"] = "Streaming",
        ["RadioLedBreathing"] = "Breathing",
        ["RadioLedNeon"] = "Neon",
        ["RadioLedRhythm"] = "Rhythm",
        ["LabelRed"] = "Red",
        ["LabelGreen"] = "Green",
        ["LabelBlue"] = "Blue",
        ["LabelBrightness"] = "Brightness",
        ["LabelSpeed"] = "Speed",
        ["LabelQuickColors"] = "Quick colors",
        ["LedOffText"] = "OFF",

        ["SystemStartupTitle"] = "Startup, Language & Behavior",
        ["LabelLanguage"] = "Interface language",
        ["ToggleStartWithWindows"] = "Start silently in system tray with Windows",
        ["ToggleMinimizeToTray"] = "Hide to tray when closing the window",
        ["ToggleAutoApply"] = "Automatically reapply profile on USB reconnect",
        ["ToggleSyncButtons"] = "Sync physical inline buttons (Mic / 7.1 / ENC)",
        ["LegacyDetected"] = "Detected: Startup\\Patriot Viper V380.lnk (opens the legacy window on login).",
        ["LegacyClean"] = "Clean: Legacy Patriot Viper V380 autostart is disabled.",
        ["BtnDisableLegacy"] = "Disable legacy Patriot startup popup",

        ["SystemVoipTitle"] = "VoIP APO (Discord / Zoom / OBS) & Audio",
        ["SystemVoipDesc"] = "Registers COMMUNICATIONS, SPEECH, and MEDIA streaming modes on the Capture APO with automatic backup. In Discord use Standard or Legacy audio subsystem and turn off Bypass System Processing.",
        ["VoipConnectMic"] = "Connect the Viper V380 microphone to inspect Capture APO modes.",
        ["BtnRestartAudioFull"] = "Restart Windows Audio (Admin)",
        ["BtnRestoreBackup"] = "Restore backup",

        ["DiagTitle"] = "Hardware Diagnostics & Activity Log",
        ["BtnOpenConfigFolder"] = "Open config folder",
        ["BtnRefreshHardware"] = "Refresh hardware",
        ["BtnRunProbe"] = "Run live probe",

        ["Disconnected"] = "Disconnected",
        ["TelemetryRender"] = "Render ",
        ["TelemetryCapture"] = "Capture",
        ["TelemetryHid"] = "HID LED",
        ["TelemetryMask"] = "Mask   ",
        ["TelemetryFile"] = "Config ",

        ["DialogCancel"] = "Cancel",
        ["DialogSave"] = "Save",
        ["DialogNewProfileTitle"] = "New profile",
        ["DialogNewProfilePrompt"] = "Enter a name for the new profile (cloned from current):",
        ["DialogRenameTitle"] = "Rename profile",
        ["DialogRenamePrompt"] = "Enter the new profile name:",
        ["DialogRenameDupMsg"] = "A profile with that name already exists.",
        ["DialogRenameDupTitle"] = "Could not rename",
        ["DialogDeleteMinMsg"] = "At least one profile must remain.",
        ["DialogDeleteMinTitle"] = "Cannot delete",
        ["DialogDeleteConfirmTitle"] = "Confirm deletion",
        ["DialogResetConfirmTitle"] = "Reset profile",
        ["DialogStartupTitle"] = "Windows Startup",
        ["DialogLegacyTitle"] = "Legacy autostart cleanup",
        ["DialogRepairTitle"] = "VoIP APO Repair",
        ["DialogRestoreTitle"] = "Restore APO backup",
        ["DialogRestartAudioTitle"] = "Restart Windows Audio",
        ["DialogProbeTitle"] = "Live Hardware Probe (non-destructive)",
        ["DialogMicMonitorTitle"] = "Listen to microphone",

        ["TrayOpen"] = "Open Viper V380 Control",
        ["TrayProfilePrefix"] = "Profile:",
        ["TrayMuteAudio"] = "Mute audio",
        ["TrayMuteMic"] = "Mute microphone",
        ["TrayListenMic"] = "Listen to microphone (test)",
        ["TraySurround71"] = "7.1 Virtual Surround",
        ["TrayEq"] = "Equalizer (10-band)",
        ["TrayEnc"] = "ENC Noise Cancellation",
        ["TrayMagicVoice"] = "Magic Voice",
        ["TrayRgb"] = "RGB Lighting",
        ["TrayReapply"] = "Reapply active profile",
        ["TrayExit"] = "Exit",
        ["TrayDisconnected"] = "Viper V380 • Disconnected",
        ["TrayBothMuted"] = "(Audio & Mic muted)",
        ["TrayMicMuted"] = "(Mic muted)",
        ["TrayAudioMuted"] = "(Audio muted)",

        ["SysStartupOpenErr"] = "Unable to open the Windows Run registry key.",
        ["SysStartupEmptyPath"] = "Executable path is empty.",
        ["SysStartupEnabled"] = "Silent tray startup enabled for Windows login.",
        ["SysStartupRemoved"] = "Windows startup entry removed.",
        ["SysLegacyAlreadyOff"] = "Legacy Patriot Viper V380 startup shortcut is already disabled.",
        ["SysNoActiveCapture"] = "No active Viper V380 microphone endpoint found.",
        ["SysUacLaunchErr"] = "Failed to launch elevated Administrator helper.",
        ["SysUacCanceled"] = "UAC elevation was canceled by user.",
        ["SysRepairTimeout"] = "Elevated Capture APO repair helper timed out.",
        ["SysRestoreDone"] = "Original Capture APO processing modes restored. Click 'Restart Windows Audio' or replug the headset.",
        ["SysRepairDone"] = "Capture APO VoIP modes (COMMUNICATIONS/SPEECH/MEDIA) enabled. Click 'Restart Windows Audio' or replug the headset so Discord/Zoom/OBS apply Magic Voice and ENC.",
        ["SysRestartTimeout"] = "Timed out while restarting Windows Audio services.",
        ["SysRestartDone"] = "AudioEndpointBuilder and Audiosrv restarted successfully. Close and reopen Discord to apply changes.",
        ["SysAdminRequiredAudio"] = "Administrator privileges are required to restart Windows Audio."
    };
}
