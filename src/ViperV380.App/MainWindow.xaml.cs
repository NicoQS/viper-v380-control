using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ViperV380.Core.Localization;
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
    private sealed record EqPresetItem(string CanonicalName, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private readonly HeadsetCoordinator _coordinator;
    private readonly Action _exitCallback;
    private readonly DispatcherTimer _meterTimer;
    private readonly DispatcherTimer _rgbDebounceTimer;
    private readonly Slider[] _eqSliders = new Slider[EqualizerSettings.BandCount];
    private readonly TextBlock[] _eqLabels = new TextBlock[EqualizerSettings.BandCount];
    private readonly List<(VoiceEffectPreset Preset, Button Button, TextBlock TitleBlock, TextBlock SubtitleBlock)> _lolVoiceButtons = [];
    private readonly List<(string NameEs, string NameEn, byte R, byte G, byte B, Button Button)> _swatchButtons = [];
    private readonly List<EqPresetItem> _eqPresetItems = [];
    private string _lastProfileSignature = string.Empty;
    private string _appliedLanguage = string.Empty;
    private bool _systemTabDirty = true;
    private bool _pendingRgbPush;
    private bool _systemActionBusy;
    private bool _syncingUi;
    private bool _forceClose;
    private bool _isClosing;

    private static readonly (string NameEs, string NameEn, byte R, byte G, byte B)[] QuickSwatches =
    [
        ("Carmesí Viper", "Viper Crimson", 229, 25, 55),
        ("Ámbar CS2", "CS2 Amber", 255, 176, 0),
        ("Rojo Puro", "Pure Red", 255, 0, 0),
        ("Naranja Neón", "Neon Orange", 255, 95, 0),
        ("Esmeralda", "Emerald", 0, 220, 90),
        ("Cian Neón", "Neon Cyan", 0, 210, 255),
        ("Azul Cobalto", "Cobalt Blue", 30, 90, 255),
        ("Violeta Eléctrico", "Electric Violet", 155, 45, 255),
        ("Magenta", "Magenta", 255, 0, 150),
        ("Blanco Ártico", "Arctic White", 255, 255, 255)
    ];

    public MainWindow(HeadsetCoordinator coordinator, Action exitCallback)
    {
        InitializeComponent();
        _coordinator = coordinator;
        _exitCallback = exitCallback;

        BuildDynamicControls();

        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _meterTimer.Tick += (_, _) => UpdatePeakMeters();

        _rgbDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        _rgbDebounceTimer.Tick += (_, _) => FlushPendingRgbPush();

        // Load prior startup logs BEFORE subscribing so early entries are never dropped
        var initialLogs = _coordinator.GetActivityLog();
        if (initialLogs.Count > 0)
        {
            ActivityLogBox.Text = string.Join(Environment.NewLine, initialLogs) + Environment.NewLine;
            ActivityLogBox.ScrollToEnd();
        }

        _coordinator.StateChanged += OnCoordinatorStateChanged;
        _coordinator.ActivityLogged += OnActivityLogged;

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _systemTabDirty = true;
                SyncUiFromState();
                _meterTimer.Start();
            }
            else
            {
                FlushPendingRgbPush();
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
        FlushPendingRgbPush();
        _meterTimer.Stop();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        FlushPendingRgbPush();
        if (!_forceClose && _coordinator.Config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            _meterTimer.Stop();
            Hide();
            return;
        }

        _isClosing = true;
        _meterTimer.Stop();
        _rgbDebounceTimer.Stop();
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
                UpdateEqCurveVisual(_coordinator.GetActiveProfileSnapshot().Equalizer.BandsDb);
                _syncingUi = true;
                SelectEqPresetComboItem("Personalizado");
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

        // Preajustes calibrados en la pestaña Voces de LOL
        LolVoicePresetsHost.Children.Clear();
        _lolVoiceButtons.Clear();
        foreach (var preset in VoiceEffectPresets.All)
        {
            var captured = preset;
            var titleBlock = new TextBlock { Text = captured.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            var subtitleBlock = new TextBlock
            {
                Text = captured.Subtitle,
                FontSize = 10,
                Foreground = (Brush)System.Windows.Application.Current.Resources["TextSecondaryBrush"],
                Margin = new Thickness(0, 2, 0, 0)
            };

            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
            stack.Children.Add(titleBlock);
            stack.Children.Add(subtitleBlock);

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

            _lolVoiceButtons.Add((captured, btn, titleBlock, subtitleBlock));
            LolVoicePresetsHost.Children.Add(btn);
        }

        // Colores rápidos RGB
        ColorSwatchesHost.Children.Clear();
        _swatchButtons.Clear();
        foreach (var swatch in QuickSwatches)
        {
            var captured = swatch;
            var btn = new Button
            {
                Width = 34,
                Height = 26,
                Margin = new Thickness(0, 0, 7, 7),
                ToolTip = $"{captured.NameEs} (#{captured.R:X2}{captured.G:X2}{captured.B:X2})",
                Background = new SolidColorBrush(Color.FromRgb(captured.R, captured.G, captured.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) =>
            {
                _rgbDebounceTimer.Stop();
                _pendingRgbPush = false;
                _coordinator.UpdateLighting(l =>
                {
                    l.Enabled = true;
                    l.Red = captured.R;
                    l.Green = captured.G;
                    l.Blue = captured.B;
                });
            };
            _swatchButtons.Add((captured.NameEs, captured.NameEn, captured.R, captured.G, captured.B, btn));
            ColorSwatchesHost.Children.Add(btn);
        }
    }

    private void RebuildEqPresetCombo(string lang)
    {
        _eqPresetItems.Clear();
        foreach (var preset in EqualizerPresets.All)
        {
            _eqPresetItems.Add(new EqPresetItem(preset.Name, AppStrings.FormatEqPresetName(lang, preset.Name)));
        }

        _eqPresetItems.Add(new EqPresetItem("Personalizado", AppStrings.FormatEqPresetName(lang, "Personalizado")));
        EqPresetCombo.ItemsSource = null;
        EqPresetCombo.ItemsSource = _eqPresetItems;
    }

    private void SelectEqPresetComboItem(string canonicalName)
    {
        var match = _eqPresetItems.FirstOrDefault(x =>
            string.Equals(x.CanonicalName, canonicalName, StringComparison.OrdinalIgnoreCase))
            ?? _eqPresetItems.LastOrDefault();
        EqPresetCombo.SelectedItem = match;
    }

    private void ApplyLanguage(string lang)
    {
        string S(string key) => AppStrings.Get(lang, key);
        bool en = lang == "en";

        AppSubtitleText.Text = S("AppSubtitle");
        NewProfileBtn.Content = S("BtnNewProfile");
        RenameProfileBtn.Content = S("BtnRenameProfile");
        DeleteProfileBtn.Content = S("BtnDeleteProfile");
        ResetProfileBtn.Content = S("BtnResetProfile");

        NavSectionsLabel.Text = S("NavSections");
        NavAudio.Content = S("NavAudio");
        NavMic.Content = S("NavMic");
        NavLolVoices.Content = S("NavLolVoices");
        NavRgb.Content = S("NavRgb");
        NavSystem.Content = S("NavSystem");
        QuickActionsLabel.Text = S("QuickActions");
        ReapplyNowBtn.Content = S("BtnReapplyProfile");
        HideToTrayBtn.Content = S("BtnHideToTray");

        MasterOutputTitleText.Text = S("MasterOutputTitle");
        LinkChannelsCheck.Content = S("ToggleLinkLR");
        SpeakerMuteCheck.Content = S("ToggleMuteAudio");
        MasterOutputDescText.Text = S("MasterOutputDesc");
        MasterSliderTitleText.Text = S("LabelMaster");
        LeftSliderTitleText.Text = S("LabelLeft");
        RightSliderTitleText.Text = S("LabelRight");

        Surround71TitleText.Text = S("Surround71Title");
        Surround71DescText.Text = S("Surround71Desc");
        Surround71Check.Content = S("ToggleSurround71");

        EqTitleText.Text = S("EqTitle");
        EqEnableCheck.Content = S("ToggleActive");
        EqPresetTitleText.Text = S("LabelPreset");
        EqFlatBtn.Content = S("BtnEqFlat");
        RebuildEqPresetCombo(lang);

        XearSuiteTitleText.Text = S("XearSuiteTitle");
        XearSuiteBadgeText.Text = S("BadgeUnlockedSuite");
        string unlocked = S("BadgeUnlocked");
        UnlockedBadge1Text.Text = unlocked;
        UnlockedBadge2Text.Text = unlocked;
        UnlockedBadge3Text.Text = unlocked;
        UnlockedBadge4Text.Text = unlocked;
        UnlockedBadge5Text.Text = unlocked;
        EncBadgeText.Text = S("BadgeUnlockedStrength");

        DynBassDescText.Text = S("DynBassDesc");
        DynBassLevelTitleText.Text = S("LabelBassLevel");
        DynBassCutoffTitleText.Text = S("LabelCutoff");
        DynBassModeTitleText.Text = S("LabelOutputMode");
        DynBassHeadphoneRadio.Content = S("RadioHeadphones");
        DynBassSpeakerRadio.Content = S("RadioSpeakers");

        SurrMaxDescText.Text = S("SurrMaxDesc");
        SurrRoomTitleText.Text = S("LabelRoomSize");
        SurrRoomSmallRadio.Content = S("RadioRoomSmall");
        SurrRoomMedRadio.Content = S("RadioRoomMed");
        SurrRoomLargeRadio.Content = S("RadioRoomLarge");
        SurrModeTitleText.Text = S("LabelContent");
        SurrModeMusicRadio.Content = S("RadioMusicGaming");
        SurrModeMovieRadio.Content = S("RadioMovie");

        AudioBrilliantDescText.Text = S("AudioBrilliantDesc");
        AudioBrilliantTitleText.Text = S("LabelDetailLevel");

        SmartVolDescText.Text = S("SmartVolDesc");
        SmartVolLevelTitleText.Text = S("LabelLevel");
        SmartVolModeTitleText.Text = S("LabelReference");
        SmartVolMusicRadio.Content = S("RadioMusic");
        SmartVolSpeechRadio.Content = S("RadioSpeech");

        VoiceClarityDescText.Text = S("VoiceClarityDesc");
        VoiceClarityLevelTitleText.Text = S("LabelIntensity");
        VoiceClarityNoiseTitleText.Text = S("LabelReduction");

        VoipBannerTitleText.Text = S("VoipBannerTitle");
        VoipBannerDescText.Text = S("VoipBannerDesc");
        BannerRepairVoipBtn.Content = S("BtnRepairVoip");
        BannerRestartAudioBtn.Content = S("BtnRestartAudioShort");

        MicCardTitleText.Text = S("MicCardTitle");
        MicMuteCheck.Content = S("ToggleMuteMic");
        MicGainTitleText.Text = S("LabelGain");
        MicLevelTitleText.Text = S("LabelLiveLevel");
        ListenMicCheck.Content = S("ToggleListenMic");
        ListenMicHintText.Text = S("ListenMicHint");

        MagicVoiceTitleText.Text = S("MagicVoiceTitle");
        MagicVoiceCheck.Content = S("ToggleMagicVoice");
        MagicVoiceDescText.Text = S("MagicVoiceDesc");
        MagicMonsterRadio.Content = AppStrings.FormatMagicMode(lang, MagicVoiceMode.Monster);
        MagicCartoonRadio.Content = AppStrings.FormatMagicMode(lang, MagicVoiceMode.Cartoon);
        MagicMaleRadio.Content = AppStrings.FormatMagicMode(lang, MagicVoiceMode.Male);
        MagicFemaleRadio.Content = AppStrings.FormatMagicMode(lang, MagicVoiceMode.Female);
        LolBannerTitleText.Text = S("LolBannerTitle");
        LolBannerDescText.Text = S("LolBannerDesc");
        OpenLolVoicesBtn.Content = S("BtnOpenLolVoices");

        EncDescText.Text = S("EncDesc");
        EncIntensityTitleText.Text = S("LabelIntensity");
        EncSelfCalibCheck.Content = S("ToggleEncSelfCalib");

        MicEchoTitleText.Text = S("MicEchoTitle");
        MicEchoDescText.Text = S("MicEchoDesc");
        MicEchoDepthTitleText.Text = S("LabelDepth");

        LolTitleText.Text = S("LolTitle");
        LolBadgeText.Text = S("LolBadge");
        LolListenMicCheck.Content = S("ToggleLolListenMic");
        ResetNaturalVoiceBtn.Content = S("BtnResetNaturalVoice");
        LolDescText.Text = S("LolDesc");
        LolFineTuneTitleText.Text = S("LolFineTuneTitle");
        LolEchoTitleText.Text = S("LolEchoLabel");
        LolEncTitleText.Text = S("LolEncLabel");
        LolGainTitleText.Text = S("LolGainLabel");

        foreach (var (preset, btn, titleBlock, subtitleBlock) in _lolVoiceButtons)
        {
            var (name, subtitle, note) = AppStrings.FormatVoicePreset(lang, preset);
            titleBlock.Text = name;
            subtitleBlock.Text = subtitle;
            btn.ToolTip = note;
        }

        RgbTitleText.Text = S("RgbTitle");
        LedPowerCheck.Content = S("ToggleLedPower");
        LedModeTitleText.Text = S("LabelAnimationMode");
        LedConstantRadio.Content = S("RadioLedConstant");
        LedStreamingRadio.Content = S("RadioLedStreaming");
        LedBreathingRadio.Content = S("RadioLedBreathing");
        LedNeonRadio.Content = S("RadioLedNeon");
        LedRhythmRadio.Content = S("RadioLedRhythm");
        LedRedTitleText.Text = S("LabelRed");
        LedGreenTitleText.Text = S("LabelGreen");
        LedBlueTitleText.Text = S("LabelBlue");
        LedBrightnessTitleText.Text = S("LabelBrightness");
        LedSpeedTitleText.Text = S("LabelSpeed");
        QuickColorsTitleText.Text = S("LabelQuickColors");

        foreach (var (nameEs, nameEn, r, g, b, btn) in _swatchButtons)
        {
            btn.ToolTip = $"{(en ? nameEn : nameEs)} (#{r:X2}{g:X2}{b:X2})";
        }

        SystemStartupTitleText.Text = S("SystemStartupTitle");
        SystemLanguageLabelText.Text = S("LabelLanguage");
        StartWithWindowsCheck.Content = S("ToggleStartWithWindows");
        MinimizeToTrayCheck.Content = S("ToggleMinimizeToTray");
        AutoApplyConnectCheck.Content = S("ToggleAutoApply");
        SyncButtonsCheck.Content = S("ToggleSyncButtons");
        DisableLegacyBtn.Content = S("BtnDisableLegacy");

        SystemVoipTitleText.Text = S("SystemVoipTitle");
        SystemVoipDescText.Text = S("SystemVoipDesc");
        RepairCaptureApoBtn.Content = S("BtnRepairVoip");
        RestartAudioBtn.Content = S("BtnRestartAudioFull");
        RestoreCaptureApoBtn.Content = S("BtnRestoreBackup");

        DiagTitleText.Text = S("DiagTitle");
        OpenConfigFolderBtn.Content = S("BtnOpenConfigFolder");
        RefreshHardwareBtn.Content = S("BtnRefreshHardware");
        RunProbeBtn.Content = S("BtnRunProbe");

        _appliedLanguage = lang;
        _systemTabDirty = true;
    }

    private void OnCoordinatorStateChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_isClosing || !IsVisible)
        {
            return;
        }

        SyncUiFromState();
    });

    private void OnActivityLogged(string entry) => Dispatcher.BeginInvoke(() =>
    {
        if (_isClosing)
        {
            return;
        }

        ActivityLogBox.AppendText(entry + Environment.NewLine);
        ActivityLogBox.ScrollToEnd();
    });

    private void SyncUiFromState()
    {
        _syncingUi = true;
        try
        {
            var cfg = _coordinator.Config;
            string lang = _coordinator.Language;
            bool en = lang == "en";

            if (!string.Equals(lang, _appliedLanguage, StringComparison.OrdinalIgnoreCase))
            {
                ApplyLanguage(lang);
            }

            HeaderLangEsRadio.IsChecked = !en;
            HeaderLangEnRadio.IsChecked = en;
            SysLangEsRadio.IsChecked = !en;
            SysLangEnRadio.IsChecked = en;

            var p = _coordinator.GetActiveProfileSnapshot();
            var profileNames = _coordinator.GetProfileNames();
            var conn = _coordinator.Connection;

            // Indicadores de conexión y silencio en cabecera (visibles desde cualquier pestaña)
            if (!conn.RenderConnected)
            {
                SetBadge(BadgeAudio, BadgeAudioText, AppStrings.Get(lang, "BadgeAudioOff"), BadgeTone.Off);
            }
            else if (p.Speaker.Muted)
            {
                SetBadge(BadgeAudio, BadgeAudioText, AppStrings.Get(lang, "BadgeAudioMuted"), BadgeTone.Warn);
            }
            else
            {
                SetBadge(BadgeAudio, BadgeAudioText, AppStrings.Get(lang, "BadgeAudioOk"), BadgeTone.Ok);
            }

            if (!conn.CaptureConnected)
            {
                SetBadge(BadgeMic, BadgeMicText, AppStrings.Get(lang, "BadgeMicOff"), BadgeTone.Off);
            }
            else if (p.Microphone.Muted)
            {
                SetBadge(BadgeMic, BadgeMicText, AppStrings.Get(lang, "BadgeMicMuted"), BadgeTone.Alert);
            }
            else
            {
                SetBadge(BadgeMic, BadgeMicText, AppStrings.Get(lang, "BadgeMicOk"), BadgeTone.Ok);
            }

            SetBadge(
                BadgeHid,
                BadgeHidText,
                conn.HidConnected ? AppStrings.Get(lang, "BadgeHidOk") : AppStrings.Get(lang, "BadgeHidOff"),
                conn.HidConnected ? BadgeTone.Ok : BadgeTone.Off);

            bool voipReady = conn.CaptureVoipPlan?.IsVoipReady == true;
            BadgeVoipBtn.Content = voipReady ? AppStrings.Get(lang, "BadgeVoipOk") : AppStrings.Get(lang, "BadgeVoipFix");
            BadgeVoipBtn.Background = new SolidColorBrush(voipReady ? Color.FromRgb(22, 101, 52) : Color.FromRgb(180, 83, 9));
            BadgeVoipBtn.BorderBrush = new SolidColorBrush(voipReady ? Color.FromRgb(34, 197, 94) : Color.FromRgb(245, 158, 11));
            VoipWarningBanner.Visibility = conn.CaptureConnected && !voipReady ? Visibility.Visible : Visibility.Collapsed;

            // Botones rápidos de perfil (Default / CS2) + selector desplegable (solo reconstruir si cambió)
            string profileSignature = $"{p.Name}|{string.Join("\u001F", profileNames)}";
            if (!string.Equals(profileSignature, _lastProfileSignature, StringComparison.Ordinal))
            {
                _lastProfileSignature = profileSignature;
                RebuildQuickProfilePills(profileNames, p.Name);
                ProfileCombo.ItemsSource = profileNames;
                ProfileCombo.SelectedItem = p.Name;
            }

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
            SelectEqPresetComboItem(p.Equalizer.PresetName);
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

            // Micrófono, Escucha en vivo y Retorno
            MicMuteCheck.IsChecked = p.Microphone.Muted;
            MicVolSlider.Value = p.Microphone.Volume;
            MicVolLabel.Text = $"{p.Microphone.Volume}%";

            bool canListen = conn.RenderConnected && conn.CaptureConnected;
            bool listenActive = _coordinator.IsMicMonitorActive;
            ListenMicCheck.IsEnabled = canListen || listenActive;
            ListenMicCheck.IsChecked = listenActive;
            LolListenMicCheck.IsEnabled = canListen || listenActive;
            LolListenMicCheck.IsChecked = listenActive;

            SidetoneRow.IsEnabled = conn.HasSidetoneControl;
            SidetoneCheck.IsChecked = p.Microphone.SidetoneEnabled;
            SidetoneCheck.Content = conn.HasSidetoneControl
                ? AppStrings.Get(lang, "ToggleSidetoneAvailable")
                : AppStrings.Get(lang, "ToggleSidetoneUnavailable");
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
            SyncLolVoicesUi(p.Microphone, lang);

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

            UpdateLightingPreviewVisuals(p, lang);

            // Sistema y Diagnóstico (solo consultar registro/disco al abrir la pestaña o tras acción de sistema)
            MinimizeToTrayCheck.IsChecked = cfg.MinimizeToTrayOnClose;
            AutoApplyConnectCheck.IsChecked = cfg.AutoApplyOnConnect;
            SyncButtonsCheck.IsChecked = cfg.SyncHardwareButtons;

            if (_systemTabDirty || PanelSystem.Visibility == Visibility.Visible)
            {
                _systemTabDirty = false;
                StartWithWindowsCheck.IsChecked = _coordinator.IsStartupEnabled();

                bool legacyExists = _coordinator.HasLegacyPatriotAutostart();
                LegacyAutostartStatus.Text = legacyExists
                    ? AppStrings.Get(lang, "LegacyDetected")
                    : AppStrings.Get(lang, "LegacyClean");
                DisableLegacyBtn.IsEnabled = legacyExists;

                RestoreCaptureApoBtn.IsEnabled = !_systemActionBusy && _coordinator.HasCaptureApoBackup();
            }

            if (conn.CaptureVoipPlan is not null)
            {
                VoipRepairStatusText.Text = conn.CaptureVoipPlan.IsVoipReady
                    ? (en
                        ? $"Ready: {conn.CaptureVoipPlan.CurrentModes.Count} active modes (COMMUNICATIONS enabled). If you just repaired, click 'Restart Windows Audio'."
                        : $"Correcto: {conn.CaptureVoipPlan.CurrentModes.Count} modos activos (COMMUNICATIONS habilitado). Si acabas de reparar, pulsa 'Reiniciar Audio de Windows'.")
                    : (en
                        ? $"Repair required: {conn.CaptureVoipPlan.CurrentModes.Count} active, missing {conn.CaptureVoipPlan.MissingModes.Count} VoIP modes (COMMUNICATIONS/SPEECH/MEDIA)."
                        : $"Requiere reparación: {conn.CaptureVoipPlan.CurrentModes.Count} activo(s), faltan {conn.CaptureVoipPlan.MissingModes.Count} modos VoIP (COMMUNICATIONS/SPEECH/MEDIA).");
            }
            else
            {
                VoipRepairStatusText.Text = AppStrings.Get(lang, "VoipConnectMic");
            }

            string disc = AppStrings.Get(lang, "Disconnected");
            var caps = conn.Capabilities;
            TelemetryText.Text =
                $"{AppStrings.Get(lang, "TelemetryRender")} : {(conn.RenderConnected ? $"{conn.RenderEndpoint!.FriendlyName} ({conn.RenderEndpoint.Id})" : disc)}\n" +
                $"{AppStrings.Get(lang, "TelemetryCapture")} : {(conn.CaptureConnected ? $"{conn.CaptureEndpoint!.FriendlyName} ({conn.CaptureEndpoint.Id})" : disc)}\n" +
                $"{AppStrings.Get(lang, "TelemetryHid")} : {(conn.HidConnected ? conn.HidDevicePath : disc)}\n" +
                $"{AppStrings.Get(lang, "TelemetryMask")} : 0x{caps.RawMask:X8} [EQ={B(caps.Equalizer)} SurrMax={B(caps.SurroundMax)} ENC={B(caps.Enc)} Magic={B(caps.MagicVoice)} Echo={B(caps.MicEcho)} VC={B(caps.VoiceClarity)} DynBass={B(caps.DynamicBass)} SmartVol={B(caps.SmartVolume)} Brilliant={B(caps.AudioBrilliant)}]\n" +
                $"{AppStrings.Get(lang, "TelemetryFile")} : {_coordinator.ConfigFilePath}";
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void RebuildQuickProfilePills(IReadOnlyList<string> profileNames, string activeName)
    {
        QuickProfilePillsHost.Children.Clear();
        foreach (string target in profileNames.Take(3))
        {
            bool isActive = string.Equals(target, activeName, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Content = target,
                Style = (Style)System.Windows.Application.Current.Resources[isActive ? "AccentButton" : "ModernButton"],
                Margin = new Thickness(0, 0, 5, 0),
                Padding = new Thickness(10, 5, 10, 5)
            };
            btn.Click += (_, _) => _coordinator.SwitchProfile(target);
            QuickProfilePillsHost.Children.Add(btn);
        }
    }

    private void SyncLolVoicesUi(MicrophoneSettings mic, string lang)
    {
        bool en = lang == "en";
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
        foreach (var (preset, btn, _, _) in _lolVoiceButtons)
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

        string off = AppStrings.Get(lang, "Off");
        string magicText = mic.MagicVoiceEnabled ? AppStrings.FormatMagicMode(lang, mic.MagicVoiceMode) : off;
        string echoText = mic.MicEchoEnabled ? FormatDb(mic.MicEchoLevelDb) : off;
        string encText = mic.EncEnabled ? $"{mic.EncStrengthDb} dB" : off;

        if (matched is not null)
        {
            var (displayName, _, displayNote) = AppStrings.FormatVoicePreset(lang, matched);
            LolSelectedVoiceTitle.Text = $"{AppStrings.Get(lang, "LolActiveProfilePrefix")} {displayName}";
            LolSelectedVoiceNote.Text = displayNote;
        }
        else
        {
            LolSelectedVoiceTitle.Text = AppStrings.Get(lang, "LolCustomProfileTitle");
            LolSelectedVoiceNote.Text = AppStrings.Get(lang, "LolCustomProfileNote");
        }

        LolSelectedVoiceParams.Text = en
            ? $"Magic Voice: {magicText} | Echo: {echoText} | ENC: {encText} | Mic Gain: {mic.Volume}%"
            : $"Magic Voice: {magicText} | Eco: {echoText} | ENC: {encText} | Ganancia Mic: {mic.Volume}%";
    }

    private void OnEqCurveCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateEqCurveVisual(_coordinator.GetActiveProfileSnapshot().Equalizer.BandsDb);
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

    private void UpdateLightingPreviewVisuals(HeadsetProfile p, string lang)
    {
        bool en = lang == "en";
        var l = p.Lighting;
        var previewColor = l.Enabled
            ? Color.FromRgb(
                (byte)(l.Red * l.Brightness / 10),
                (byte)(l.Green * l.Brightness / 10),
                (byte)(l.Blue * l.Brightness / 10))
            : Color.FromRgb(18, 20, 26);

        LedPreviewBox.Background = new SolidColorBrush(previewColor);
        LedHexLabel.Text = l.Enabled ? $"#{l.Red:X2}{l.Green:X2}{l.Blue:X2}" : AppStrings.Get(lang, "LedOffText");

        byte hwR = l.Enabled ? ViperHidProtocol.ScaleColorChannel(l.Red, l.Brightness) : (byte)0;
        byte hwG = l.Enabled ? ViperHidProtocol.ScaleColorChannel(l.Green, l.Brightness) : (byte)0;
        byte hwB = l.Enabled ? ViperHidProtocol.ScaleColorChannel(l.Blue, l.Brightness) : (byte)0;
        LedHardwareByteLabel.Text = en
            ? $"HW G,B,R: 0x{hwG:X2}, 0x{hwB:X2}, 0x{hwR:X2} | Mode=0x{ViperHidProtocol.MapHardwareMode(l):X2}"
            : $"HW G,B,R: 0x{hwG:X2}, 0x{hwB:X2}, 0x{hwR:X2} | Modo=0x{ViperHidProtocol.MapHardwareMode(l):X2}";

        var f = HardwareStatusFlags.FromProfile(p);
        string micState = f.MicUnmuted ? AppStrings.Get(lang, "On") : AppStrings.Get(lang, "MutedShort");
        LedStatusFlagsLabel.Text = en
            ? $"Status flags: VC={B(f.VoiceClarity)} 7.1={B(f.Surround71)} ENC={B(f.Enc)} MV={B(f.MagicVoice)} Mic={micState}"
            : $"Indicadores: VC={B(f.VoiceClarity)} 7.1={B(f.Surround71)} ENC={B(f.Enc)} MV={B(f.MagicVoice)} Mic={micState}";
    }

    private void UpdatePeakMeters()
    {
        var peaks = _coordinator.ReadPeakMeters();
        // Perceptual VU curve so low-to-medium studio signal moves clearly like a hardware meter
        MeterSpeakerL.Value = Math.Pow(Math.Clamp(peaks.SpeakerLeft, 0f, 1f), 0.55) * 100.0;
        MeterSpeakerR.Value = Math.Pow(Math.Clamp(peaks.SpeakerRight, 0f, 1f), 0.55) * 100.0;
        MeterMic.Value = Math.Pow(Math.Clamp(peaks.Microphone, 0f, 1f), 0.55) * 100.0;
    }

    private enum BadgeTone { Off, Ok, Warn, Alert }

    private static void SetBadge(Border border, TextBlock text, string label, BadgeTone tone)
    {
        text.Text = label;
        (Color bg, Color fg) = tone switch
        {
            BadgeTone.Ok => (Color.FromRgb(20, 83, 45), Color.FromRgb(134, 239, 172)),
            BadgeTone.Warn => (Color.FromRgb(146, 64, 14), Color.FromRgb(253, 230, 138)),
            BadgeTone.Alert => (Color.FromRgb(153, 27, 27), Color.FromRgb(254, 202, 202)),
            _ => (Color.FromRgb(51, 65, 85), Color.FromRgb(203, 213, 225))
        };
        border.Background = new SolidColorBrush(bg);
        text.Foreground = new SolidColorBrush(fg);
    }

    private static string FormatDb(int db) => db > 0 ? $"+{db} dB" : $"{db} dB";
    private static string B(bool flag) => flag ? "1" : "0";

    // ==================== IDIOMA ====================
    private void OnHeaderLanguageChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi || !IsLoaded) return;
        _coordinator.SetLanguage(HeaderLangEnRadio.IsChecked == true ? "en" : "es");
    }

    private void OnSystemLanguageChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi || !IsLoaded) return;
        _coordinator.SetLanguage(SysLangEnRadio.IsChecked == true ? "en" : "es");
    }

    // ==================== NAVEGACIÓN ====================
    private void OnNavTabChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        PanelAudio.Visibility = NavAudio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMic.Visibility = NavMic.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelLolVoices.Visibility = NavLolVoices.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelRgb.Visibility = NavRgb.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelSystem.Visibility = NavSystem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavSystem.IsChecked == true)
        {
            _systemTabDirty = true;
            SyncUiFromState();
        }
    }

    private void OnJumpLolVoicesClick(object sender, RoutedEventArgs e) => NavLolVoices.IsChecked = true;
    private void OnQuickJumpSystemClick(object sender, RoutedEventArgs e) => NavSystem.IsChecked = true;
    private void OnReapplyNowClick(object sender, RoutedEventArgs e) =>
        _coordinator.ApplyActiveProfileToHardware(_coordinator.Language == "en" ? "Manual reapply" : "Reaplicación manual");
    private void OnHideToTrayClick(object sender, RoutedEventArgs e) => Hide();

    // ==================== PERFILES ====================
    private void OnProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUi || ProfileCombo.SelectedItem is not string name) return;
        _coordinator.SwitchProfile(name);
    }

    private void OnNewProfileClick(object sender, RoutedEventArgs e)
    {
        string lang = _coordinator.Language;
        string? name = PromptDialog.Show(this, AppStrings.Get(lang, "DialogNewProfileTitle"), AppStrings.Get(lang, "DialogNewProfilePrompt"), "Valorant");
        if (!string.IsNullOrWhiteSpace(name))
        {
            _coordinator.CreateProfile(name, cloneActive: true);
        }
    }

    private void OnRenameProfileClick(object sender, RoutedEventArgs e)
    {
        string lang = _coordinator.Language;
        string? name = PromptDialog.Show(this, AppStrings.Get(lang, "DialogRenameTitle"), AppStrings.Get(lang, "DialogRenamePrompt"), _coordinator.ActiveProfile.Name);
        if (!string.IsNullOrWhiteSpace(name) && !_coordinator.RenameActiveProfile(name))
        {
            MessageBox.Show(this, AppStrings.Get(lang, "DialogRenameDupMsg"), AppStrings.Get(lang, "DialogRenameDupTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnDeleteProfileClick(object sender, RoutedEventArgs e)
    {
        string lang = _coordinator.Language;
        if (_coordinator.GetProfileNames().Count <= 1)
        {
            MessageBox.Show(this, AppStrings.Get(lang, "DialogDeleteMinMsg"), AppStrings.Get(lang, "DialogDeleteMinTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string activeName = _coordinator.ActiveProfile.Name;
        string msg = lang == "en" ? $"Delete profile '{activeName}'?" : $"¿Eliminar el perfil '{activeName}'?";
        if (MessageBox.Show(this, msg, AppStrings.Get(lang, "DialogDeleteConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _coordinator.DeleteActiveProfile();
        }
    }

    private void OnResetProfileClick(object sender, RoutedEventArgs e)
    {
        string lang = _coordinator.Language;
        string activeName = _coordinator.ActiveProfile.Name;
        string msg = lang == "en"
            ? $"Reset '{activeName}' to its recommended defaults?"
            : $"¿Restablecer '{activeName}' a su configuración recomendada?";
        if (MessageBox.Show(this, msg, AppStrings.Get(lang, "DialogResetConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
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
        _coordinator.UpdateSpeakerVolume(master, (int)Math.Round(LeftVolSlider.Value), (int)Math.Round(RightVolSlider.Value), link, SpeakerMuteCheck.IsChecked == true, notifyState: false);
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
        _coordinator.UpdateSpeakerVolume(avg, left, right, false, SpeakerMuteCheck.IsChecked == true, notifyState: false);
    }

    private void OnSurround71Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        _coordinator.UpdateVirtualSurround71(Surround71Check.IsChecked == true);
    }

    private void OnEqEnableChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        var eq = _coordinator.GetActiveProfileSnapshot().Equalizer;
        _coordinator.UpdateEqualizer(EqEnableCheck.IsChecked == true, eq.BandsDb, eq.PresetName);
    }

    private void OnEqPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUi || EqPresetCombo.SelectedItem is not EqPresetItem item) return;
        var preset = EqualizerPresets.All.FirstOrDefault(x => x.Name == item.CanonicalName);
        if (preset is null) return;

        _coordinator.UpdateEqualizer(true, preset.BandsDb, preset.Name);
        SyncUiFromState();
    }

    private void OnEqFlatClick(object sender, RoutedEventArgs e)
    {
        _coordinator.UpdateEqualizer(EqEnableCheck.IsChecked == true, new int[EqualizerSettings.BandCount], "Plano");
        SyncUiFromState();
    }

    private void OnXearRenderChanged(object sender, RoutedEventArgs e) => PushXearRenderFromUi(notifyState: true);
    private void OnXearRenderSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushXearRenderFromUi(notifyState: false);

    private void PushXearRenderFromUi(bool notifyState)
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

        bool prevVc = _coordinator.GetActiveProfileSnapshot().XearRender.VoiceClarityEnabled;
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
        }, syncLed: prevVc != nextVc, notifyState: notifyState || prevVc != nextVc);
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
        _syncingUi = true;
        LolMicVolSlider.Value = vol;
        LolMicVolLabel.Text = $"{vol}%";
        _syncingUi = false;
        _coordinator.UpdateMicrophoneVolume(vol, MicMuteCheck.IsChecked == true, syncLed: false, notifyState: false);
    }

    private void OnListenMicChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        ToggleMicMonitor(ListenMicCheck.IsChecked == true);
    }

    private void OnLolListenMicChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        ToggleMicMonitor(LolListenMicCheck.IsChecked == true);
    }

    private void ToggleMicMonitor(bool enable)
    {
        var res = _coordinator.SetMicMonitorEnabled(enable);
        if (!res.Success)
        {
            MessageBox.Show(this, res.Message, AppStrings.Get(_coordinator.Language, "DialogMicMonitorTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            SyncUiFromState();
        }
    }

    private void OnSidetoneChanged(object sender, RoutedEventArgs e) => PushSidetoneFromUi(notifyState: true);
    private void OnSidetoneSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSidetoneFromUi(notifyState: false);

    private void PushSidetoneFromUi(bool notifyState)
    {
        if (_syncingUi || !IsLoaded) return;
        int vol = (int)Math.Round(SidetoneSlider.Value);
        SidetoneLabel.Text = $"{vol}%";
        _coordinator.UpdateSidetone(SidetoneCheck.IsChecked == true, vol, notifyState: notifyState);
    }

    private void OnMicEffectsChanged(object sender, RoutedEventArgs e) => PushMicEffectsFromUi(syncLed: true, notifyState: true);
    private void OnMicEffectsSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushMicEffectsFromUi(syncLed: false, notifyState: false);

    private void PushMicEffectsFromUi(bool syncLed, bool notifyState)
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
        }, syncLed: syncLed, notifyState: notifyState);

        if (!notifyState)
        {
            _syncingUi = true;
            SyncLolVoicesUi(_coordinator.GetActiveProfileSnapshot().Microphone, _coordinator.Language);
            _syncingUi = false;
        }
    }

    // ==================== VOCES DE LOL ====================
    private void OnResetNaturalVoiceClick(object sender, RoutedEventArgs e)
    {
        _coordinator.ApplyVoicePreset(VoiceEffectPresets.All[0]);
    }

    private void OnLolFineTuneChanged(object sender, RoutedEventArgs e) => PushLolFineTuneFromUi(syncLed: true, notifyState: true);
    private void OnLolFineTuneSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushLolFineTuneFromUi(syncLed: false, notifyState: false);

    private void PushLolFineTuneFromUi(bool syncLed, bool notifyState)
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
        }, syncLed: syncLed, notifyState: notifyState);

        if (!notifyState)
        {
            _syncingUi = true;
            var mic = _coordinator.GetActiveProfileSnapshot().Microphone;
            EncStrengthSlider.Value = mic.EncStrengthDb;
            EncStrengthLabel.Text = $"{mic.EncStrengthDb} dB";
            MicEchoSlider.Value = mic.MicEchoLevelDb;
            MicEchoLabel.Text = FormatDb(mic.MicEchoLevelDb);
            SyncLolVoicesUi(mic, _coordinator.Language);
            _syncingUi = false;
        }
    }

    private void OnLolMicVolSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingUi || !IsLoaded) return;
        int vol = (int)Math.Round(e.NewValue);
        LolMicVolLabel.Text = $"{vol}%";
        _syncingUi = true;
        MicVolSlider.Value = vol;
        MicVolLabel.Text = $"{vol}%";
        _syncingUi = false;
        var current = _coordinator.GetActiveProfileSnapshot().Microphone;
        _coordinator.UpdateMicrophoneVolume(vol, current.Muted, syncLed: false, notifyState: false);
        _syncingUi = true;
        SyncLolVoicesUi(_coordinator.GetActiveProfileSnapshot().Microphone, _coordinator.Language);
        _syncingUi = false;
    }

    // ==================== ILUMINACIÓN RGB ====================
    private void OnLightingControlChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingUi || !IsLoaded) return;
        _rgbDebounceTimer.Stop();
        _pendingRgbPush = false;
        PushLightingFromUi(notifyState: true);
    }

    private void OnLightingSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingUi || !IsLoaded) return;
        UpdateLightingSliderLabelsAndPreviewOnly();
        _pendingRgbPush = true;
        if (!_rgbDebounceTimer.IsEnabled)
        {
            _rgbDebounceTimer.Start();
        }
    }

    private void FlushPendingRgbPush()
    {
        _rgbDebounceTimer.Stop();
        if (!_pendingRgbPush)
        {
            return;
        }

        _pendingRgbPush = false;
        PushLightingFromUi(notifyState: false);
    }

    private LightingSettings ReadLightingFromUi()
    {
        LightingMode mode = LightingMode.Constant;
        if (LedStreamingRadio.IsChecked == true) mode = LightingMode.Streaming;
        else if (LedBreathingRadio.IsChecked == true) mode = LightingMode.Breathing;
        else if (LedNeonRadio.IsChecked == true) mode = LightingMode.Neon;
        else if (LedRhythmRadio.IsChecked == true) mode = LightingMode.Rhythm;

        return new LightingSettings
        {
            Enabled = LedPowerCheck.IsChecked == true,
            Mode = mode,
            Red = (byte)Math.Round(LedRedSlider.Value),
            Green = (byte)Math.Round(LedGreenSlider.Value),
            Blue = (byte)Math.Round(LedBlueSlider.Value),
            Brightness = (int)Math.Round(LedBrightnessSlider.Value),
            Speed = (int)Math.Round(LedSpeedSlider.Value)
        };
    }

    private void UpdateLightingSliderLabelsAndPreviewOnly()
    {
        var l = ReadLightingFromUi();
        LedRedLabel.Text = l.Red.ToString();
        LedGreenLabel.Text = l.Green.ToString();
        LedBlueLabel.Text = l.Blue.ToString();
        LedBrightnessLabel.Text = $"{l.Brightness} / 10";
        LedSpeedLabel.Text = $"{l.Speed} / 10";

        var previewProfile = _coordinator.GetActiveProfileSnapshot();
        previewProfile.Lighting = l;
        UpdateLightingPreviewVisuals(previewProfile, _coordinator.Language);
    }

    private void PushLightingFromUi(bool notifyState)
    {
        if (_syncingUi || !IsLoaded) return;
        var next = ReadLightingFromUi();

        LedRedLabel.Text = next.Red.ToString();
        LedGreenLabel.Text = next.Green.ToString();
        LedBlueLabel.Text = next.Blue.ToString();
        LedBrightnessLabel.Text = $"{next.Brightness} / 10";
        LedSpeedLabel.Text = $"{next.Speed} / 10";

        _coordinator.UpdateLighting(l =>
        {
            l.Enabled = next.Enabled;
            l.Mode = next.Mode;
            l.Red = next.Red;
            l.Green = next.Green;
            l.Blue = next.Blue;
            l.Brightness = next.Brightness;
            l.Speed = next.Speed;
        }, notifyState: notifyState);

        if (!notifyState)
        {
            UpdateLightingPreviewVisuals(_coordinator.GetActiveProfileSnapshot(), _coordinator.Language);
        }
    }

    // ==================== SISTEMA Y DIAGNÓSTICO ====================
    private void OnStartupToggleClick(object sender, RoutedEventArgs e)
    {
        if (_syncingUi) return;
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        var res = _coordinator.SetStartupEnabled(StartWithWindowsCheck.IsChecked == true, exePath);
        _systemTabDirty = true;
        if (!res.Success)
        {
            MessageBox.Show(this, res.Message, AppStrings.Get(_coordinator.Language, "DialogStartupTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
        _systemTabDirty = true;
        var res = _coordinator.DisableLegacyPatriotAutostart();
        MessageBox.Show(this, res.Message, AppStrings.Get(_coordinator.Language, "DialogLegacyTitle"), MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void SetSystemElevatedButtonsBusy(bool busy)
    {
        _systemActionBusy = busy;
        RepairCaptureApoBtn.IsEnabled = !busy;
        RestartAudioBtn.IsEnabled = !busy;
        BannerRepairVoipBtn.IsEnabled = !busy;
        BannerRestartAudioBtn.IsEnabled = !busy;
        RestoreCaptureApoBtn.IsEnabled = !busy && _coordinator.HasCaptureApoBackup();
    }

    private async void OnRepairCaptureApoClick(object sender, RoutedEventArgs e)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || _systemActionBusy) return;

        SetSystemElevatedButtonsBusy(true);
        try
        {
            var res = await Task.Run(() => _coordinator.RunElevatedCaptureApoRepair(exePath, restore: false));
            _systemTabDirty = true;
            if (!_isClosing)
            {
                SyncUiFromState();
                MessageBox.Show(this, res.Message, AppStrings.Get(_coordinator.Language, "DialogRepairTitle"), MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (!_isClosing)
            {
                SetSystemElevatedButtonsBusy(false);
            }
        }
    }

    private async void OnRestoreCaptureApoClick(object sender, RoutedEventArgs e)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || _systemActionBusy) return;

        SetSystemElevatedButtonsBusy(true);
        try
        {
            var res = await Task.Run(() => _coordinator.RunElevatedCaptureApoRepair(exePath, restore: true));
            _systemTabDirty = true;
            if (!_isClosing)
            {
                SyncUiFromState();
                MessageBox.Show(this, res.Message, AppStrings.Get(_coordinator.Language, "DialogRestoreTitle"), MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (!_isClosing)
            {
                SetSystemElevatedButtonsBusy(false);
            }
        }
    }

    private async void OnRestartAudioClick(object sender, RoutedEventArgs e)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || _systemActionBusy) return;

        SetSystemElevatedButtonsBusy(true);
        try
        {
            var res = await Task.Run(() => _coordinator.RestartWindowsAudioElevated(exePath));
            _systemTabDirty = true;
            if (!_isClosing)
            {
                SyncUiFromState();
                MessageBox.Show(this, res.Message, AppStrings.Get(_coordinator.Language, "DialogRestartAudioTitle"), MessageBoxButton.OK, res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (!_isClosing)
            {
                SetSystemElevatedButtonsBusy(false);
            }
        }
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

    private void OnRefreshHardwareClick(object sender, RoutedEventArgs e)
    {
        _systemTabDirty = true;
        _coordinator.RefreshConnection();
    }

    private void OnRunProbeClick(object sender, RoutedEventArgs e)
    {
        var report = _coordinator.RunLiveProbe();
        MessageBox.Show(this, report.Summary, AppStrings.Get(_coordinator.Language, "DialogProbeTitle"), MessageBoxButton.OK,
            report.WriteReadbackVerified ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }
}
