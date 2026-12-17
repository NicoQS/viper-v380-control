using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ViperV380.Core.Models;
using ViperV380.Core.Protocols;
using ViperV380.Core.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;

namespace ViperV380.App;

public partial class MainWindow : Window
{
    private readonly HeadsetCoordinator _coordinator;
    private readonly Action _exitCallback;
    private readonly DispatcherTimer _meterTimer;
    private readonly Slider[] _eqSliders = new Slider[EqualizerSettings.BandCount];
    private readonly TextBlock[] _eqLabels = new TextBlock[EqualizerSettings.BandCount];
    private readonly List<(VoiceEffectPreset Preset, Button Button)> _lolVoiceButtons = [];
    private bool _syncingUi;
    private bool _forceClose;
    private bool _isClosing;

    private static readonly (string Name, byte R, byte G, byte B)[] QuickSwatches =
    [
        ("Carmesí Viper", 229, 25, 55),
        ("Ámbar CS2", 255, 176, 0),
        ("Rojo Puro", 255, 0, 0),
        ("Naranja Neón", 255, 95, 0),
        ("Esmeralda", 0, 220, 90),
        ("Cian Neón", 0, 210, 255),
        ("Azul Cobalto", 30, 90, 255),
        ("Violeta Eléctrico", 155, 45, 255),
        ("Magenta", 255, 0, 150),
        ("Blanco Ártico", 255, 255, 255)
    ];

    public MainWindow(HeadsetCoordinator coordinator, Action exitCallback)
    {
        InitializeComponent();
        _coordinator = coordinator;
        _exitCallback = exitCallback;

        BuildDynamicControls();

        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _meterTimer.Tick += (_, _) => UpdatePeakMeters();

        _coordinator.StateChanged += OnCoordinatorStateChanged;
        _coordinator.ActivityLogged += OnActivityLogged;

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                SyncUiFromState();
                _meterTimer.Start();
            }
            else
            {
                _meterTimer.Stop();
            }
        };

        SyncUiFromState();
    }

    public void ForceClose()
    {
        if (_isClosing)
        {
            return;
        }

        _forceClose = true;
        _meterTimer.Stop();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose && _coordinator.Config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            _meterTimer.Stop();
            Hide();
            return;
        }

        _isClosing = true;
        _meterTimer.Stop();
        _coordinator.StateChanged -= OnCoordinatorStateChanged;
        _coordinator.ActivityLogged -= OnActivityLogged;
        base.OnClosing(e);

        if (!_forceClose)
        {
            _exitCallback();
        }
    }

    private void BuildDynamicControls()
    {
        // Preajustes de EQ
        EqPresetCombo.Items.Clear();
        foreach (var preset in EqualizerPresets.All)
        {
            EqPresetCombo.Items.Add(preset.Name);
        }
        EqPresetCombo.Items.Add("Personalizado");

        // 10 faders verticales del EQ
        EqBandsHost.Children.Clear();
        for (int i = 0; i < EqualizerSettings.BandCount; i++)
        {
            int bandIndex = i;
            var col = new Grid { Margin = new Thickness(4, 0, 4, 0) };
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var valLabel = new TextBlock
            {
                Text = "0 dB",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };

            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Minimum = EqualizerSettings.MinDb,
                Maximum = EqualizerSettings.MaxDb,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            slider.ValueChanged += (_, args) =>
            {
                if (_syncingUi) return;
                int db = (int)Math.Round(args.NewValue);
                _eqLabels[bandIndex].Text = FormatDb(db);
                _coordinator.UpdateEqualizerBand(bandIndex, db);
                UpdateEqCurveVisual(_coordinator.ActiveProfile.Equalizer.BandsDb);
                _syncingUi = true;
                EqPresetCombo.SelectedItem = "Personalizado";
                _syncingUi = false;
            };

            var freqLabel = new TextBlock
            {
                Text = EqualizerSettings.BandLabels[i],
                FontSize = 10.5,
                Foreground = (Brush)System.Windows.Application.Current.Resources["TextSecondaryBrush"],
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };

            Grid.SetRow(valLabel, 0);
            Grid.SetRow(slider, 1);
            Grid.SetRow(freqLabel, 2);
            col.Children.Add(valLabel);
            col.Children.Add(slider);
            col.Children.Add(freqLabel);

            _eqLabels[i] = valLabel;
            _eqSliders[i] = slider;
            EqBandsHost.Children.Add(col);
        }

        // Preajustes calibrados LATAM en la pestaña Voces de LOL
        LolVoicePresetsHost.Children.Clear();
        _lolVoiceButtons.Clear();
        foreach (var preset in VoiceEffectPresets.All)
        {
            var captured = preset;
            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
            stack.Children.Add(new TextBlock { Text = captured.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(new TextBlock
            {
                Text = captured.Subtitle,
                FontSize = 10,
                Foreground = (Brush)System.Windows.Application.Current.Resources["TextSecondaryBrush"],
                Margin = new Thickness(0, 2, 0, 0)
            });

            var btn = new Button
            {
                Content = stack,
                Style = (Style)System.Windows.Application.Current.Resources["ModernButton"],
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(12, 8, 12, 8),
                MinWidth = 186,
                ToolTip = captured.LatamProfileNote,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left
            };
            btn.Click += (_, _) => _coordinator.ApplyVoicePreset(captured);

            _lolVoiceButtons.Add((captured, btn));
            LolVoicePresetsHost.Children.Add(btn);
        }

        // Colores rápidos RGB
        ColorSwatchesHost.Children.Clear();
        foreach (var swatch in QuickSwatches)
        {
            var captured = swatch;
            var btn = new Button
            {
                Width = 34,
                Height = 26,
                Margin = new Thickness(0, 0, 7, 7),
                ToolTip = $"{captured.Name} (#{captured.R:X2}{captured.G:X2}{captured.B:X2})",
                Background = new SolidColorBrush(Color.FromRgb(captured.R, captured.G, captured.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) =>
            {
                _coordinator.UpdateLighting(l =>
                {
                    l.Enabled = true;
                    l.Red = captured.R;
                    l.Green = captured.G;
                    l.Blue = captured.B;
                });
            };
            ColorSwatchesHost.Children.Add(btn);
        }
    }

    private void OnCoordinatorStateChanged() => Dispatcher.BeginInvoke(SyncUiFromState);

    private void OnActivityLogged(string entry) => Dispatcher.BeginInvoke(() =>
    {
        ActivityLogBox.AppendText(entry + Environment.NewLine);
        ActivityLogBox.ScrollToEnd();
    });

    private void SyncUiFromState()
    {
        _syncingUi = true;
        try
        {
            var cfg = _coordinator.Config;
            var p = _coordinator.ActiveProfile;
            var conn = _coordinator.Connection;

            // Indicadores de conexión en cabecera
            SetBadge(BadgeAudio, BadgeAudioText, conn.RenderConnected ? "AUDIO OK" : "AUDIO OFF", conn.RenderConnected);
            SetBadge(BadgeMic, BadgeMicText, conn.CaptureConnected ? "MIC OK" : "MIC OFF", conn.CaptureConnected);
            SetBadge(BadgeHid, BadgeHidText, conn.HidConnected ? "LED HID OK" : "LED OFF", conn.HidConnected);

            bool voipReady = conn.CaptureVoipPlan?.IsVoipReady == true;
            BadgeVoipBtn.Content = voipReady ? "APO VoIP OK" : "REPARAR VoIP";
            BadgeVoipBtn.Background = new SolidColorBrush(voipReady ? Color.FromRgb(22, 101, 52) : Color.FromRgb(180, 83, 9));
            BadgeVoipBtn.BorderBrush = new SolidColorBrush(voipReady ? Color.FromRgb(34, 197, 94) : Color.FromRgb(245, 158, 11));
            VoipWarningBanner.Visibility = conn.CaptureConnected && !voipReady ? Visibility.Visible : Visibility.Collapsed;

            // Botones rápidos de perfil (Default / CS2) + selector desplegable
            RebuildQuickProfilePills(cfg, p.Name);
            ProfileCombo.ItemsSource = cfg.Profiles.Select(x => x.Name).ToList();
            ProfileCombo.SelectedItem = p.Name;

            // Salida maestra y 7.1
            LinkChannelsCheck.IsChecked = p.Speaker.LinkChannels;
            SpeakerMuteCheck.IsChecked = p.Speaker.Muted;
            MasterVolSlider.Value = p.Speaker.MasterVolume;
            MasterVolLabel.Text = $"{p.Speaker.MasterVolume}%";
            LeftVolSlider.Value = p.Speaker.LeftVolume;
            LeftVolLabel.Text = $"{p.Speaker.LeftVolume}%";
            RightVolSlider.Value = p.Speaker.RightVolume;
            RightVolLabel.Text = $"{p.Speaker.RightVolume}%";
            SplitChannelsGrid.Visibility = p.Speaker.LinkChannels ? Visibility.Collapsed : Visibility.Visible;
            Surround71Check.IsChecked = p.Speaker.VirtualSurround71;

            // Ecualizador
            EqEnableCheck.IsChecked = p.Equalizer.Enabled;
            EqPresetCombo.SelectedItem = EqPresetCombo.Items.Contains(p.Equalizer.PresetName)
                ? p.Equalizer.PresetName
                : "Personalizado";
            for (int i = 0; i < EqualizerSettings.BandCount; i++)
            {
                _eqSliders[i].Value = p.Equalizer.BandsDb[i];
                _eqLabels[i].Text = FormatDb(p.Equalizer.BandsDb[i]);
            }
            UpdateEqCurveVisual(p.Equalizer.BandsDb);

            // Suite Xear Pro DSP
            DynBassCheck.IsChecked = p.XearRender.DynamicBassEnabled;
            DynBassHeadphoneRadio.IsChecked = p.XearRender.DynamicBassMode == DynamicBassMode.Headphone;
            DynBassSpeakerRadio.IsChecked = p.XearRender.DynamicBassMode == DynamicBassMode.Speaker;
            DynBassLevelSlider.Value = p.XearRender.DynamicBassLevel;
            DynBassLevelLabel.Text = $"{p.XearRender.DynamicBassLevel} / 10";
            DynBassCutoffSlider.Value = p.XearRender.DynamicBassCutoffHz;
            DynBassCutoffLabel.Text = $"{p.XearRender.DynamicBassCutoffHz} Hz";

            SurrMaxCheck.IsChecked = p.XearRender.SurroundMaxEnabled;
            SurrRoomSmallRadio.IsChecked = p.XearRender.SurroundMaxRoomSize == SurroundRoomSize.Small;
            SurrRoomMedRadio.IsChecked = p.XearRender.SurroundMaxRoomSize == SurroundRoomSize.Medium;
            SurrRoomLargeRadio.IsChecked = p.XearRender.SurroundMaxRoomSize == SurroundRoomSize.Large;
            SurrModeMusicRadio.IsChecked = p.XearRender.SurroundMaxMode == SurroundMaxMode.MusicGaming;
            SurrModeMovieRadio.IsChecked = p.XearRender.SurroundMaxMode == SurroundMaxMode.Movie;

            AudioBrilliantCheck.IsChecked = p.XearRender.AudioBrilliantEnabled;
            AudioBrilliantSlider.Value = p.XearRender.AudioBrilliantLevel;
            AudioBrilliantLabel.Text = $"{p.XearRender.AudioBrilliantLevel} / 6";

            SmartVolCheck.IsChecked = p.XearRender.SmartVolumeEnabled;
            SmartVolLevelSlider.Value = p.XearRender.SmartVolumeLevel;
            SmartVolLevelLabel.Text = $"{p.XearRender.SmartVolumeLevel}%";
            SmartVolMusicRadio.IsChecked = p.XearRender.SmartVolumeMode == SmartVolumeMode.Music;
            SmartVolSpeechRadio.IsChecked = p.XearRender.SmartVolumeMode == SmartVolumeMode.Speech;

            VoiceClarityCheck.IsChecked = p.XearRender.VoiceClarityEnabled;
            VoiceClarityLevelSlider.Value = p.XearRender.VoiceClarityLevel;
            VoiceClarityLevelLabel.Text = $"{p.XearRender.VoiceClarityLevel} / 6";
            VoiceClarityNoiseSlider.Value = p.XearRender.VoiceClarityNoiseSuppressionDb;
            VoiceClarityNoiseLabel.Text = $"{p.XearRender.VoiceClarityNoiseSuppressionDb} dB";

            // Micrófono y Voz
            MicMuteCheck.IsChecked = p.Microphone.Muted;
            MicVolSlider.Value = p.Microphone.Volume;
            MicVolLabel.Text = $"{p.Microphone.Volume}%";
            SidetoneRow.IsEnabled = conn.HasSidetoneControl;
            SidetoneCheck.IsChecked = p.Microphone.SidetoneEnabled;
            SidetoneCheck.Content = conn.HasSidetoneControl
                ? "Retorno por hardware (sin latencia)"
                : "Retorno por hardware (no expuesto por el driver)";
            SidetoneSlider.Value = p.Microphone.SidetoneVolume;
            SidetoneLabel.Text = $"{p.Microphone.SidetoneVolume}%";

            MagicVoiceCheck.IsChecked = p.Microphone.MagicVoiceEnabled;
            MagicMonsterRadio.IsChecked = p.Microphone.MagicVoiceMode == MagicVoiceMode.Monster;
            MagicCartoonRadio.IsChecked = p.Microphone.MagicVoiceMode == MagicVoiceMode.Cartoon;
            MagicMaleRadio.IsChecked = p.Microphone.MagicVoiceMode == MagicVoiceMode.Male;
            MagicFemaleRadio.IsChecked = p.Microphone.MagicVoiceMode == MagicVoiceMode.Female;

            EncEnableCheck.IsChecked = p.Microphone.EncEnabled;
            EncStrengthSlider.Value = p.Microphone.EncStrengthDb;
            EncStrengthLabel.Text = $"{p.Microphone.EncStrengthDb} dB";
            EncSelfCalibCheck.IsChecked = p.Microphone.EncSelfCalibration;

            MicEchoCheck.IsChecked = p.Microphone.MicEchoEnabled;
            MicEchoSlider.Value = p.Microphone.MicEchoLevelDb;
            MicEchoLabel.Text = FormatDb(p.Microphone.MicEchoLevelDb);

            // Pestaña Voces de LOL
            SyncLolVoicesUi(p.Microphone);

            // Iluminación RGB
            LedPowerCheck.IsChecked = p.Lighting.Enabled;
            LedConstantRadio.IsChecked = p.Lighting.Mode == LightingMode.Constant;
            LedStreamingRadio.IsChecked = p.Lighting.Mode == LightingMode.Streaming;
            LedBreathingRadio.IsChecked = p.Lighting.Mode == LightingMode.Breathing;
            LedNeonRadio.IsChecked = p.Lighting.Mode == LightingMode.Neon;
            LedRhythmRadio.IsChecked = p.Lighting.Mode == LightingMode.Rhythm;

            LedRedSlider.Value = p.Lighting.Red;
            LedRedLabel.Text = p.Lighting.Red.ToString();
            LedGreenSlider.Value = p.Lighting.Green;
            LedGreenLabel.Text = p.Lighting.Green.ToString();
            LedBlueSlider.Value = p.Lighting.Blue;
            LedBlueLabel.Text = p.Lighting.Blue.ToString();
            LedBrightnessSlider.Value = p.Lighting.Brightness;
            LedBrightnessLabel.Text = $"{p.Lighting.Brightness} / 10";
            LedSpeedSlider.Value = p.Lighting.Speed;
            LedSpeedLabel.Text = $"{p.Lighting.Speed} / 10";

            UpdateLightingPreviewVisuals(p);

            // Sistema y Diagnóstico
            StartWithWindowsCheck.IsChecked = _coordinator.IsStartupEnabled();
            MinimizeToTrayCheck.IsChecked = cfg.MinimizeToTrayOnClose;
            AutoApplyConnectCheck.IsChecked = cfg.AutoApplyOnConnect;
            SyncButtonsCheck.IsChecked = cfg.SyncHardwareButtons;

            bool legacyExists = _coordinator.HasLegacyPatriotAutostart();
            LegacyAutostartStatus.Text = legacyExists
                ? "Detectado: Startup\\Patriot Viper V380.lnk (abre la ventana vieja al iniciar sesión)."
                : "Limpio: El inicio automático antiguo de Patriot Viper V380 está desactivado.";
            DisableLegacyBtn.IsEnabled = legacyExists;

            if (conn.CaptureVoipPlan is not null)
            {
                VoipRepairStatusText.Text = conn.CaptureVoipPlan.IsVoipReady
                    ? $"Correcto: {conn.CaptureVoipPlan.CurrentModes.Count} modos activos (COMMUNICATIONS habilitado). Si acabas de reparar, pulsa 'Reiniciar Audio de Windows'."
                    : $"Requiere reparación: {conn.CaptureVoipPlan.CurrentModes.Count} activo(s), faltan {conn.CaptureVoipPlan.MissingModes.Count} modos VoIP (COMMUNICATIONS/SPEECH/MEDIA).";
            }
            else
            {
                VoipRepairStatusText.Text = "Conecta el micrófono Viper V380 para inspeccionar los modos del APO de captura.";
            }

            RestoreCaptureApoBtn.IsEnabled = _coordinator.HasCaptureApoBackup();

            var caps = conn.Capabilities;
            TelemetryText.Text =
                $"Salida  : {(conn.RenderConnected ? $"{conn.RenderEndpoint!.FriendlyName} ({conn.RenderEndpoint.Id})" : "Desconectado")}\n" +
                $"Captura : {(conn.CaptureConnected ? $"{conn.CaptureEndpoint!.FriendlyName} ({conn.CaptureEndpoint.Id})" : "Desconectado")}\n" +
                $"LED HID : {(conn.HidConnected ? conn.HidDevicePath : "Desconectado")}\n" +
                $"Máscara : 0x{caps.RawMask:X8} [EQ={B(caps.Equalizer)} SurrMax={B(caps.SurroundMax)} ENC={B(caps.Enc)} Magic={B(caps.MagicVoice)} Eco={B(caps.MicEcho)} VC={B(caps.VoiceClarity)} DynBass={B(caps.DynamicBass)} SmartVol={B(caps.SmartVolume)} Brilliant={B(caps.AudioBrilliant)}]\n" +
                $"Archivo : {_coordinator.ConfigFilePath}";

            if (string.IsNullOrEmpty(ActivityLogBox.Text))
            {
                ActivityLogBox.Text = string.Join(Environment.NewLine, _coordinator.GetActivityLog()) + Environment.NewLine;
                ActivityLogBox.ScrollToEnd();
            }
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void RebuildQuickProfilePills(AppConfig cfg, string activeName)
    {
        QuickProfilePillsHost.Children.Clear();
        foreach (var profile in cfg.Profiles.Take(3))
        {
            string target = profile.Name;
            bool isActive = string.Equals(target, activeName, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Content = target,
                Style = (Style)System.Windows.Application.Current.Resources[isActive ? "AccentButton" : "ModernButton"],
                Margin = new Thickness(0, 0, 5, 0),
                Padding = new Thickness(11, 5, 11, 5)
            };
            btn.Click += (_, _) => _coordinator.SwitchProfile(target);
            QuickProfilePillsHost.Children.Add(btn);
        }
    }

    private void SyncLolVoicesUi(MicrophoneSettings mic)
    {
        LolEchoCheck.IsChecked = mic.MicEchoEnabled;
        LolEchoSlider.Value = mic.MicEchoLevelDb;
        LolEchoLabel.Text = FormatDb(mic.MicEchoLevelDb);
        LolEncCheck.IsChecked = mic.EncEnabled;
        LolEncSlider.Value = mic.EncStrengthDb;
        LolEncLabel.Text = $"{mic.EncStrengthDb} dB";
        LolMicVolSlider.Value = mic.Volume;
        LolMicVolLabel.Text = $"{mic.Volume}%";

        var accent = (Brush)System.Windows.Application.Current.Resources["AccentBrush"];
        var accentBg = (Brush)System.Windows.Application.Current.Resources["AccentMutedBrush"];
        var normalBorder = (Brush)System.Windows.Application.Current.Resources["BorderStrongBrush"];
        var normalBg = (Brush)System.Windows.Application.Current.Resources["BgHoverBrush"];

        VoiceEffectPreset? matched = null;
        foreach (var (preset, btn) in _lolVoiceButtons)
        {
            bool isMatch =
                preset.MagicEnabled == mic.MagicVoiceEnabled &&
                (!preset.MagicEnabled || preset.MagicMode == mic.MagicVoiceMode) &&
                preset.EchoEnabled == mic.MicEchoEnabled &&
                (!preset.EchoEnabled || preset.EchoLevelDb == mic.MicEchoLevelDb);

            if (isMatch && matched is null)
            {
                matched = preset;
            }

            btn.BorderBrush = isMatch ? accent : normalBorder;
            btn.Background = isMatch ? accentBg : normalBg;
        }

        string magicText = mic.MagicVoiceEnabled ? FormatMagicMode(mic.MagicVoiceMode) : "Apagado";
        string echoText = mic.MicEchoEnabled ? FormatDb(mic.MicEchoLevelDb) : "Apagado";
        string encText = mic.EncEnabled ? $"{mic.EncStrengthDb} dB" : "Apagado";

        LolSelectedVoiceTitle.Text = matched is not null
            ? $"Perfil activo: {matched.Name}"
            : "Perfil activo: Ajuste personalizado";
        LolSelectedVoiceNote.Text = matched is not null
            ? matched.LatamProfileNote
            : "Combinación personalizada activa en el APO de captura del Viper V380.";
        LolSelectedVoiceParams.Text = $"Magic Voice: {magicText} | Eco: {echoText} | ENC: {encText} | Ganancia Mic: {mic.Volume}%";
    }

    private static string FormatMagicMode(MagicVoiceMode mode) => mode switch
    {
        MagicVoiceMode.Monster => "Monstruo",
        MagicVoiceMode.Cartoon => "Caricatura",
        MagicVoiceMode.Male => "Masculina",
        MagicVoiceMode.Female => "Femenina",
        _ => "Monstruo"
    };

    private void OnEqCurveCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateEqCurveVisual(_coordinator.ActiveProfile.Equalizer.BandsDb);
    }

    private void UpdateEqCurveVisual(int[] bandsDb)
    {
        double width = EqCurveCanvas.ActualWidth;
        double height = EqCurveCanvas.ActualHeight;
        if (width <= 10 || height <= 10 || bandsDb.Length < EqualizerSettings.BandCount)
        {
            return;
        }

        double midY = height / 2.0;
        EqZeroLine.X1 = 0;
        EqZeroLine.X2 = width;
        EqZeroLine.Y1 = midY;
        EqZeroLine.Y2 = midY;

        double padX = width / (EqualizerSettings.BandCount * 2.0);
        double stepX = (width - padX * 2.0) / (EqualizerSettings.BandCount - 1);

        var linePoints = new PointCollection();
        var fillPoints = new PointCollection { new Point(padX, midY) };

        for (int i = 0; i < EqualizerSettings.BandCount; i++)
        {
            double x = padX + i * stepX;
            double normalized = Math.Clamp(bandsDb[i], EqualizerSettings.MinDb, EqualizerSettings.MaxDb) / (double)EqualizerSettings.MaxDb;
            double y = midY - normalized * (midY - 6.0);
            var pt = new Point(x, y);
            linePoints.Add(pt);
            fillPoints.Add(pt);
        }

        fillPoints.Add(new Point(padX + (EqualizerSettings.BandCount - 1) * stepX, midY));
        EqCurveLine.Points = linePoints;
        EqCurveFill.Points = fillPoints;
    }

    private void UpdateLightingPreviewVisuals(HeadsetProfile p)
    {
        var l = p.Lighting;
        var previewColor = l.Enabled
            ? Color.FromRgb(
                (byte)(l.Red * l.Brightness / 10),
                (byte)(l.Green * l.Brightness / 10),
                (byte)(l.Blue * l.Brightness / 10))
            : Color.FromRgb(18, 20, 26);

        LedPreviewBox.Background = new SolidColorBrush(previewColor);
        LedHexLabel.Text = l.Enabled ? $"#{l.Red:X2}{l.Green:X2}{l.Blue:X2}" : "APAGADO";

        byte hwR = l.Enabled ? ViperHidProtocol.ScaleColorChannel(l.Red, l.Brightness) : (byte)0;
        byte hwG = l.Enabled ? ViperHidProtocol.ScaleColorChannel(l.Green, l.Brightness) : (byte)0;
        byte hwB = l.Enabled ? ViperHidProtocol.ScaleColorChannel(l.Blue, l.Brightness) : (byte)0;
        LedHardwareByteLabel.Text = $"HW G,B,R: 0x{hwG:X2}, 0x{hwB:X2}, 0x{hwR:X2} | Modo=0x{ViperHidProtocol.MapHardwareMode(l):X2}";

        var f = HardwareStatusFlags.FromProfile(p);
        LedStatusFlagsLabel.Text = $"Indicadores: VC={B(f.VoiceClarity)} 7.1={B(f.Surround71)} ENC={B(f.Enc)} MV={B(f.MagicVoice)} Mic={(f.MicUnmuted ? "ACTIVO" : "MUDO")}";
    }

    private void UpdatePeakMeters()
    {
        var peaks = _coordinator.ReadPeakMeters();
        // Perceptual VU curve so low-to-medium studio signal moves clearly like a hardware meter
        MeterSpeakerL.Value = Math.Pow(Math.Clamp(peaks.SpeakerLeft, 0f, 1f), 0.55) * 100.0;
        MeterSpeakerR.Value = Math.Pow(Math.Clamp(peaks.SpeakerRight, 0f, 1f), 0.55) * 100.0;
        MeterMic.Value = Math.Pow(Math.Clamp(peaks.Microphone, 0f, 1f), 0.55) * 100.0;
    }

    private static void SetBadge(Border border, TextBlock text, string label, bool ok)
    {
        text.Text = label;
        border.Background = new SolidColorBrush(ok ? Color.FromRgb(20, 83, 45) : Color.FromRgb(51, 65, 85));
        text.Foreground = new SolidColorBrush(ok ? Color.FromRgb(134, 239, 172) : Color.FromRgb(203, 213, 225));
    }

    private static string FormatDb(int db) => db > 0 ? $"+{db} dB" : $"{db} dB";
    private static string B(bool flag) => flag ? "1" : "0";

    // ==================== NAVEGACIÓN ====================
    private void OnNavTabChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        PanelAudio.Visibility = NavAudio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMic.Visibility = NavMic.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelLolVoices.Visibility = NavLolVoices.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelRgb.Visibility = NavRgb.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelSystem.Visibility = NavSystem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnJumpLolVoicesClick(object sender, RoutedEventArgs e) => NavLolVoices.IsChecked = true;

    private void OnQuickJumpSystemClick(object sender, RoutedEventArgs e) => NavSystem.IsChecked = true;
    private void OnReapplyNowClick(object sender, RoutedEventArgs e) => _coordinator.ApplyActiveProfileToHardware("Reaplicación manual");
    private void OnHideToTrayClick(object sender, RoutedEventArgs e) => Hide();

    // ==================== PERFILES ====================
    private void OnProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUi || ProfileCombo.SelectedItem is not string name) return;
        _coordinator.SwitchProfile(name);
    }

    private void OnNewProfileClick(object sender, RoutedEventArgs e)
    {
        string? name = PromptDialog.Show(this, "Nuevo perfil", "Ingresa un nombre para el nuevo perfil (copiado del actual):", "Valorant");
        if (!string.IsNullOrWhiteSpace(name))
        {
            _coordinator.CreateProfile(name, cloneActive: true);
        }
    }

    private void OnRenameProfileClick(object sender, RoutedEventArgs e)
    {
        string? name = PromptDialog.Show(this, "Renombrar perfil", "Ingresa el nuevo nombre del perfil:", _coordinator.ActiveProfile.Name);
        if (!string.IsNullOrWhiteSpace(name) && !_coordinator.RenameActiveProfile(name))
        {
            MessageBox.Show(this, "Ya existe un perfil con ese nombre.", "No se pudo renombrar", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnDeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if (_coordinator.Config.Profiles.Count <= 1)
        {
            MessageBox.Show(this, "Debe permanecer al menos un perfil.", "No se puede eliminar", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show(this, $"¿Eliminar el perfil '{_coordinator.ActiveProfile.Name}'?", "Confirmar eliminación", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _coordinator.DeleteActiveProfile();
        }
    }

    private void OnResetProfileClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, $"¿Restablecer '{_coordinator.ActiveProfile.Name}' a su configuración recomendada?", "Restablecer perfil", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _coordinator.ResetActiveProfile();
        }
    }

    // ==================== AUDIO Y EQ ====================
    private void OnSpeakerVolumeControlChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        bool link = LinkChannelsCheck.IsChecked == true;
        SplitChannelsGrid.Visibility = link ? Visibility.Collapsed : Visibility.Visible;
        int master = (int)Math.Round(MasterVolSlider.Value);
        int left = link ? master : (int)Math.Round(LeftVolSlider.Value);
        int right = link ? master : (int)Math.Round(RightVolSlider.Value);
        _coordinator.UpdateSpeakerVolume(master, left, right, link, SpeakerMuteCheck.IsChecked == true);
    }

    private void OnMasterVolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingUi) return;
        int master = (int)Math.Round(e.NewValue);
        MasterVolLabel.Text = $"{master}%";
        bool link = LinkChannelsCheck.IsChecked == true;
        if (link)
        {
            _syncingUi = true;
            LeftVolSlider.Value = master;
            RightVolSlider.Value = master;
            LeftVolLabel.Text = $"{master}%";
            RightVolLabel.Text = $"{master}%";
            _syncingUi = false;
        }
        _coordinator.UpdateSpeakerVolume(master, (int)Math.Round(LeftVolSlider.Value), (int)Math.Round(RightVolSlider.Value), link, SpeakerMuteCheck.IsChecked == true);
    }

    private void OnChannelVolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingUi) return;
        int left = (int)Math.Round(LeftVolSlider.Value);
        int right = (int)Math.Round(RightVolSlider.Value);
        LeftVolLabel.Text = $"{left}%";
        RightVolLabel.Text = $"{right}%";
        int avg = (left + right) / 2;
        _syncingUi = true;
        MasterVolSlider.Value = avg;
        MasterVolLabel.Text = $"{avg}%";
        _syncingUi = false;
        _coordinator.UpdateSpeakerVolume(avg, left, right, false, SpeakerMuteCheck.IsChecked == true);
    }

    private void OnSurround71Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        _coordinator.UpdateVirtualSurround71(Surround71Check.IsChecked == true);
    }

    private void OnEqEnableChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        _coordinator.UpdateEqualizer(EqEnableCheck.IsChecked == true, _coordinator.ActiveProfile.Equalizer.BandsDb, _coordinator.ActiveProfile.Equalizer.PresetName);
    }

    private void OnEqPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUi || EqPresetCombo.SelectedItem is not string presetName) return;
        var preset = EqualizerPresets.All.FirstOrDefault(x => x.Name == presetName);
        if (preset is null) return;

        _coordinator.UpdateEqualizer(true, preset.BandsDb, preset.Name);
        SyncUiFromState();
    }

    private void OnEqFlatClick(object sender, RoutedEventArgs e)
    {
        _coordinator.UpdateEqualizer(EqEnableCheck.IsChecked == true, new int[EqualizerSettings.BandCount], "Plano");
        SyncUiFromState();
    }

    private void OnXearRenderChanged(object sender, RoutedEventArgs e) => PushXearRenderFromUi();
    private void OnXearRenderSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushXearRenderFromUi();

    private void PushXearRenderFromUi()
    {
        if (_syncingUi || !IsLoaded) return;
        int dynLevel = (int)Math.Round(DynBassLevelSlider.Value);
        int dynCutoff = (int)Math.Round(DynBassCutoffSlider.Value / 50.0) * 50;
        int brilliant = (int)Math.Round(AudioBrilliantSlider.Value);
        int smartVol = (int)Math.Round(SmartVolLevelSlider.Value);
        int vcLevel = (int)Math.Round(VoiceClarityLevelSlider.Value);
        int vcNoise = (int)Math.Round(VoiceClarityNoiseSlider.Value);

        DynBassLevelLabel.Text = $"{dynLevel} / 10";
        DynBassCutoffLabel.Text = $"{dynCutoff} Hz";
        AudioBrilliantLabel.Text = $"{brilliant} / 6";
        SmartVolLevelLabel.Text = $"{smartVol}%";
        VoiceClarityLevelLabel.Text = $"{vcLevel} / 6";
        VoiceClarityNoiseLabel.Text = $"{vcNoise} dB";

        SurroundRoomSize room = SurroundRoomSize.Medium;
        if (SurrRoomSmallRadio.IsChecked == true) room = SurroundRoomSize.Small;
        else if (SurrRoomLargeRadio.IsChecked == true) room = SurroundRoomSize.Large;

        SurroundMaxMode surrMode = SurrModeMovieRadio.IsChecked == true ? SurroundMaxMode.Movie : SurroundMaxMode.MusicGaming;
        DynamicBassMode bassMode = DynBassSpeakerRadio.IsChecked == true ? DynamicBassMode.Speaker : DynamicBassMode.Headphone;
        SmartVolumeMode svMode = SmartVolSpeechRadio.IsChecked == true ? SmartVolumeMode.Speech : SmartVolumeMode.Music;

        bool prevVc = _coordinator.ActiveProfile.XearRender.VoiceClarityEnabled;
        bool nextVc = VoiceClarityCheck.IsChecked == true;

        _coordinator.UpdateXearRender(x =>
        {
            x.DynamicBassEnabled = DynBassCheck.IsChecked == true;
            x.DynamicBassMode = bassMode;
            x.DynamicBassLevel = dynLevel;
            x.DynamicBassCutoffHz = dynCutoff;
            x.SurroundMaxEnabled = SurrMaxCheck.IsChecked == true;
            x.SurroundMaxRoomSize = room;
            x.SurroundMaxMode = surrMode;
            x.AudioBrilliantEnabled = AudioBrilliantCheck.IsChecked == true;
            x.AudioBrilliantLevel = brilliant;
            x.SmartVolumeEnabled = SmartVolCheck.IsChecked == true;
            x.SmartVolumeLevel = smartVol;
            x.SmartVolumeMode = svMode;
            x.VoiceClarityEnabled = nextVc;
            x.VoiceClarityLevel = vcLevel;
            x.VoiceClarityNoiseSuppressionDb = vcNoise;
        }, syncLed: prevVc != nextVc);
    }

    // ==================== MICRÓFONO ====================
    private void OnMicVolumeControlChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        _coordinator.UpdateMicrophoneVolume((int)Math.Round(MicVolSlider.Value), MicMuteCheck.IsChecked == true);
    }

    private void OnMicVolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingUi) return;
        int vol = (int)Math.Round(e.NewValue);
        MicVolLabel.Text = $"{vol}%";
        _coordinator.UpdateMicrophoneVolume(vol, MicMuteCheck.IsChecked == true, syncLed: false);
    }

    private void OnSidetoneChanged(object sender, RoutedEventArgs e) => PushSidetoneFromUi();
    private void OnSidetoneSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSidetoneFromUi();

    private void PushSidetoneFromUi()
    {
        if (_syncingUi || !IsLoaded) return;
        int vol = (int)Math.Round(SidetoneSlider.Value);
        SidetoneLabel.Text = $"{vol}%";
        _coordinator.UpdateSidetone(SidetoneCheck.IsChecked == true, vol);
    }

    private void OnMicEffectsChanged(object sender, RoutedEventArgs e) => PushMicEffectsFromUi();
    private void OnMicEffectsSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushMicEffectsFromUi();

    private void PushMicEffectsFromUi()
    {
        if (_syncingUi || !IsLoaded) return;

        MagicVoiceMode mode = MagicVoiceMode.Monster;
        if (MagicCartoonRadio.IsChecked == true) mode = MagicVoiceMode.Cartoon;
        else if (MagicMaleRadio.IsChecked == true) mode = MagicVoiceMode.Male;
        else if (MagicFemaleRadio.IsChecked == true) mode = MagicVoiceMode.Female;

        int encStrength = (int)Math.Round(EncStrengthSlider.Value);
        int echoLevel = (int)Math.Round(MicEchoSlider.Value);
        EncStrengthLabel.Text = $"{encStrength} dB";
        MicEchoLabel.Text = FormatDb(echoLevel);

        _coordinator.UpdateMicrophoneEffects(m =>
        {
            m.MagicVoiceEnabled = MagicVoiceCheck.IsChecked == true;
            m.MagicVoiceMode = mode;
            m.EncEnabled = EncEnableCheck.IsChecked == true;
            m.EncStrengthDb = encStrength;
            m.EncSelfCalibration = EncSelfCalibCheck.IsChecked == true;
            m.MicEchoEnabled = MicEchoCheck.IsChecked == true;
            m.MicEchoLevelDb = echoLevel;
        }, syncLed: true);
    }

    // ==================== VOCES DE LOL ====================
    private void OnResetNaturalVoiceClick(object sender, RoutedEventArgs e)
    {
        _coordinator.ApplyVoicePreset(VoiceEffectPresets.All[0]);
    }

    private void OnLolFineTuneChanged(object sender, RoutedEventArgs e) => PushLolFineTuneFromUi();
    private void OnLolFineTuneSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushLolFineTuneFromUi();

    private void PushLolFineTuneFromUi()
    {
        if (_syncingUi || !IsLoaded) return;
        int echoDb = (int)Math.Round(LolEchoSlider.Value);
        int encDb = (int)Math.Round(LolEncSlider.Value);
        LolEchoLabel.Text = FormatDb(echoDb);
        LolEncLabel.Text = $"{encDb} dB";

        _coordinator.UpdateMicrophoneEffects(m =>
        {
            m.MicEchoEnabled = LolEchoCheck.IsChecked == true;
            m.MicEchoLevelDb = echoDb;
            m.EncEnabled = LolEncCheck.IsChecked == true;
            m.EncStrengthDb = encDb;
        }, syncLed: true);
    }

    private void OnLolMicVolSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingUi || !IsLoaded) return;
        int vol = (int)Math.Round(e.NewValue);
        LolMicVolLabel.Text = $"{vol}%";
        _coordinator.UpdateMicrophoneVolume(vol, _coordinator.ActiveProfile.Microphone.Muted, syncLed: false);
    }

    // ==================== ILUMINACIÓN RGB ====================
    private void OnLightingControlChanged(object sender, RoutedEventArgs e) => PushLightingFromUi();
    private void OnLightingSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushLightingFromUi();

    private void PushLightingFromUi()
    {
        if (_syncingUi || !IsLoaded) return;

        LightingMode mode = LightingMode.Constant;
        if (LedStreamingRadio.IsChecked == true) mode = LightingMode.Streaming;
        else if (LedBreathingRadio.IsChecked == true) mode = LightingMode.Breathing;
        else if (LedNeonRadio.IsChecked == true) mode = LightingMode.Neon;
        else if (LedRhythmRadio.IsChecked == true) mode = LightingMode.Rhythm;

        byte r = (byte)Math.Round(LedRedSlider.Value);
        byte g = (byte)Math.Round(LedGreenSlider.Value);
        byte b = (byte)Math.Round(LedBlueSlider.Value);
        int brightness = (int)Math.Round(LedBrightnessSlider.Value);
        int speed = (int)Math.Round(LedSpeedSlider.Value);

        LedRedLabel.Text = r.ToString();
        LedGreenLabel.Text = g.ToString();
        LedBlueLabel.Text = b.ToString();
        LedBrightnessLabel.Text = $"{brightness} / 10";
        LedSpeedLabel.Text = $"{speed} / 10";

        _coordinator.UpdateLighting(l =>
        {
            l.Enabled = LedPowerCheck.IsChecked == true;
            l.Mode = mode;
            l.Red = r;
            l.Green = g;
            l.Blue = b;
            l.Brightness = brightness;
            l.Speed = speed;
        });
    }

    // ==================== SISTEMA Y DIAGNÓSTICO ====================
    private void OnStartupToggleClick(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        var res = _coordinator.SetStartupEnabled(StartWithWindowsCheck.IsChecked == true, exePath);
        if (!res.Success)
        {
            MessageBox.Show(this, res.Message, "Inicio con Windows", MessageBoxButton.OK, MessageBoxImage.Warning);
            SyncUiFromState();
        }
    }

    private void OnAppBehaviorToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        _coordinator.UpdateAppPreferences(c =>
        {
            c.MinimizeToTrayOnClose = MinimizeToTrayCheck.IsChecked == true;
            c.AutoApplyOnConnect = AutoApplyConnectCheck.IsChecked == true;
            c.SyncHardwareButtons = SyncButtonsCheck.IsChecked == true;
        });
    }

    private void OnDisableLegacyAutostartClick(object sender, RoutedEventArgs e)
    {
        var res = _coordinator.DisableLegacyPatriotAutostart();
        MessageBox.Show(this, res.Message, "Limpieza de inicio antiguo", MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnRepairCaptureApoClick(object sender, RoutedEventArgs e)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        var res = _coordinator.RunElevatedCaptureApoRepair(exePath, restore: false);
        MessageBox.Show(this, res.Message, "Reparación de APO VoIP", MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnRestoreCaptureApoClick(object sender, RoutedEventArgs e)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        var res = _coordinator.RunElevatedCaptureApoRepair(exePath, restore: true);
        MessageBox.Show(this, res.Message, "Restaurar respaldo APO", MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnRestartAudioClick(object sender, RoutedEventArgs e)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        var res = _coordinator.RestartWindowsAudioElevated(exePath);
        MessageBox.Show(this, res.Message, "Reinicio de Audio de Windows", MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnOpenConfigFolderClick(object sender, RoutedEventArgs e)
    {
        string? dir = Path.GetDirectoryName(_coordinator.ConfigFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
    }

    private void OnRefreshHardwareClick(object sender, RoutedEventArgs e) => _coordinator.RefreshConnection();

    private void OnRunProbeClick(object sender, RoutedEventArgs e)
    {
        var report = _coordinator.RunLiveProbe();
        MessageBox.Show(this, report.Summary, "Prueba de hardware en vivo (no destructiva)", MessageBoxButton.OK,
            report.WriteReadbackVerified ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }
}
