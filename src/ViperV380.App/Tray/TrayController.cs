using System.Drawing;
using System.Windows.Forms;
using ViperV380.Core.Localization;
using ViperV380.Core.Models;
using ViperV380.Core.Services;

namespace ViperV380.App.Tray;

internal sealed class TrayController : IDisposable
{
    private readonly HeadsetCoordinator _coordinator;
    private readonly Action _openWindowAction;
    private readonly Action _exitAction;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Font _boldMenuFont;
    private Icon? _currentIcon;
    private bool _disposed;

    public TrayController(
        HeadsetCoordinator coordinator,
        Action openWindowAction,
        Action exitAction)
    {
        _coordinator = coordinator;
        _openWindowAction = openWindowAction;
        _exitAction = exitAction;

        _menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(20, 24, 34),
            ForeColor = Color.FromArgb(243, 244, 246),
            ShowImageMargin = true
        };
        _boldMenuFont = new Font(_menu.Font, FontStyle.Bold);

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            ContextMenuStrip = _menu
        };

        _notifyIcon.DoubleClick += (_, _) => _openWindowAction();
        _menu.Opening += (_, _) => RebuildMenu();

        RefreshVisualState();
    }

    public void RefreshVisualState()
    {
        if (_disposed)
        {
            return;
        }

        var conn = _coordinator.Connection;
        var profile = _coordinator.GetActiveProfileSnapshot();
        bool connected = conn.RenderConnected || conn.HidConnected;

        Icon nextIcon = TrayIconFactory.CreateStatusIcon(connected, profile.Microphone.Muted);
        _notifyIcon.Icon = nextIcon;
        _currentIcon?.Dispose();
        _currentIcon = nextIcon;

        string lang = _coordinator.Language;
        string status = connected ? $"Viper V380 • {profile.Name}" : AppStrings.Get(lang, "TrayDisconnected");
        if (profile.Speaker.Muted && profile.Microphone.Muted)
        {
            status += " " + AppStrings.Get(lang, "TrayBothMuted");
        }
        else if (profile.Microphone.Muted)
        {
            status += " " + AppStrings.Get(lang, "TrayMicMuted");
        }
        else if (profile.Speaker.Muted)
        {
            status += " " + AppStrings.Get(lang, "TrayAudioMuted");
        }

        _notifyIcon.Text = status.Length > 63 ? status[..63] : status;
    }

    private void RebuildMenu()
    {
        foreach (ToolStripItem old in _menu.Items)
        {
            old.Dispose();
        }
        _menu.Items.Clear();

        string lang = _coordinator.Language;
        var profile = _coordinator.GetActiveProfileSnapshot();

        var openItem = new ToolStripMenuItem(AppStrings.Get(lang, "TrayOpen")) { Font = _boldMenuFont };
        openItem.Click += (_, _) => _openWindowAction();
        _menu.Items.Add(openItem);
        _menu.Items.Add(new ToolStripSeparator());

        // Profiles submenu
        var profilesRoot = new ToolStripMenuItem($"{AppStrings.Get(lang, "TrayProfilePrefix")} {profile.Name}");
        foreach (string targetName in _coordinator.GetProfileNames())
        {
            var item = new ToolStripMenuItem(targetName)
            {
                Checked = string.Equals(targetName, profile.Name, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => _coordinator.SwitchProfile(targetName);
            profilesRoot.DropDownItems.Add(item);
        }
        _menu.Items.Add(profilesRoot);
        _menu.Items.Add(new ToolStripSeparator());

        AddToggle(AppStrings.Get(lang, "TrayMuteAudio"), profile.Speaker.Muted, () =>
        {
            var spk = _coordinator.GetActiveProfileSnapshot().Speaker;
            _coordinator.UpdateSpeakerVolume(spk.MasterVolume, spk.LeftVolume, spk.RightVolume, spk.LinkChannels, !spk.Muted);
        });

        AddToggle(AppStrings.Get(lang, "TrayMuteMic"), profile.Microphone.Muted, () =>
        {
            var mic = _coordinator.GetActiveProfileSnapshot().Microphone;
            _coordinator.UpdateMicrophoneVolume(mic.Volume, !mic.Muted);
        });

        AddToggle(AppStrings.Get(lang, "TrayListenMic"), _coordinator.IsMicMonitorActive, () =>
            _coordinator.SetMicMonitorEnabled(!_coordinator.IsMicMonitorActive));

        AddToggle(AppStrings.Get(lang, "TraySurround71"), profile.Speaker.VirtualSurround71, () =>
            _coordinator.UpdateVirtualSurround71(!_coordinator.GetActiveProfileSnapshot().Speaker.VirtualSurround71));

        AddToggle(AppStrings.Get(lang, "TrayEq"), profile.Equalizer.Enabled, () =>
        {
            var eq = _coordinator.GetActiveProfileSnapshot().Equalizer;
            _coordinator.UpdateEqualizer(!eq.Enabled, eq.BandsDb, eq.PresetName);
        });

        AddToggle(AppStrings.Get(lang, "TrayEnc"), profile.Microphone.EncEnabled, () =>
            _coordinator.UpdateMicrophoneEffects(m => m.EncEnabled = !m.EncEnabled));

        AddToggle($"{AppStrings.Get(lang, "TrayMagicVoice")} ({AppStrings.FormatMagicMode(lang, profile.Microphone.MagicVoiceMode)})", profile.Microphone.MagicVoiceEnabled, () =>
            _coordinator.UpdateMicrophoneEffects(m => m.MagicVoiceEnabled = !m.MagicVoiceEnabled));

        AddToggle(AppStrings.Get(lang, "TrayRgb"), profile.Lighting.Enabled, () =>
            _coordinator.UpdateLighting(l => l.Enabled = !l.Enabled));

        _menu.Items.Add(new ToolStripSeparator());

        var reapplyItem = new ToolStripMenuItem(AppStrings.Get(lang, "TrayReapply"));
        reapplyItem.Click += (_, _) => _coordinator.ApplyActiveProfileToHardware(
            lang == "en" ? "Manual reapply from tray" : "Reaplicación manual desde bandeja");
        _menu.Items.Add(reapplyItem);

        var exitItem = new ToolStripMenuItem(AppStrings.Get(lang, "TrayExit"));
        exitItem.Click += (_, _) => _exitAction();
        _menu.Items.Add(exitItem);
    }

    private void AddToggle(string label, bool isChecked, Action toggle)
    {
        var item = new ToolStripMenuItem(label) { Checked = isChecked };
        item.Click += (_, _) => toggle();
        _menu.Items.Add(item);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _boldMenuFont.Dispose();
        _currentIcon?.Dispose();
    }
}
