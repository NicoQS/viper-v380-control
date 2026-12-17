using System.Drawing;
using System.Windows.Forms;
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
        var profile = _coordinator.ActiveProfile;
        bool connected = conn.RenderConnected || conn.HidConnected;

        Icon nextIcon = TrayIconFactory.CreateStatusIcon(connected, profile.Microphone.Muted);
        _notifyIcon.Icon = nextIcon;
        _currentIcon?.Dispose();
        _currentIcon = nextIcon;

        string status = connected ? $"Viper V380 • {profile.Name}" : "Viper V380 • Desconectado";
        if (profile.Microphone.Muted)
        {
            status += " (Mic silenciado)";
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

        var profile = _coordinator.ActiveProfile;

        var openItem = new ToolStripMenuItem("Abrir Viper V380 Control") { Font = _boldMenuFont };
        openItem.Click += (_, _) => _openWindowAction();
        _menu.Items.Add(openItem);
        _menu.Items.Add(new ToolStripSeparator());

        // Profiles submenu
        var profilesRoot = new ToolStripMenuItem($"Perfil: {profile.Name}");
        foreach (var p in _coordinator.Config.Profiles)
        {
            string targetName = p.Name;
            var item = new ToolStripMenuItem(targetName)
            {
                Checked = string.Equals(targetName, profile.Name, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => _coordinator.SwitchProfile(targetName);
            profilesRoot.DropDownItems.Add(item);
        }
        _menu.Items.Add(profilesRoot);
        _menu.Items.Add(new ToolStripSeparator());

        AddToggle("Sonido Envolvente 7.1", profile.Speaker.VirtualSurround71, () =>
            _coordinator.UpdateVirtualSurround71(!_coordinator.ActiveProfile.Speaker.VirtualSurround71));

        AddToggle("Ecualizador (10 bandas)", profile.Equalizer.Enabled, () =>
            _coordinator.UpdateEqualizer(
                !_coordinator.ActiveProfile.Equalizer.Enabled,
                _coordinator.ActiveProfile.Equalizer.BandsDb,
                _coordinator.ActiveProfile.Equalizer.PresetName));

        AddToggle("Silenciar micrófono", profile.Microphone.Muted, () =>
            _coordinator.UpdateMicrophoneVolume(_coordinator.ActiveProfile.Microphone.Volume, !_coordinator.ActiveProfile.Microphone.Muted));

        AddToggle("Cancelación de ruido ENC", profile.Microphone.EncEnabled, () =>
            _coordinator.UpdateMicrophoneEffects(m => m.EncEnabled = !m.EncEnabled));

        AddToggle($"Voz Mágica ({FormatMagicMode(profile.Microphone.MagicVoiceMode)})", profile.Microphone.MagicVoiceEnabled, () =>
            _coordinator.UpdateMicrophoneEffects(m => m.MagicVoiceEnabled = !m.MagicVoiceEnabled));

        AddToggle("Iluminación RGB", profile.Lighting.Enabled, () =>
            _coordinator.UpdateLighting(l => l.Enabled = !l.Enabled));

        _menu.Items.Add(new ToolStripSeparator());

        var reapplyItem = new ToolStripMenuItem("Reaplicar perfil activo");
        reapplyItem.Click += (_, _) => _coordinator.ApplyActiveProfileToHardware("Reaplicación manual desde bandeja");
        _menu.Items.Add(reapplyItem);

        var exitItem = new ToolStripMenuItem("Salir");
        exitItem.Click += (_, _) => _exitAction();
        _menu.Items.Add(exitItem);
    }

    private static string FormatMagicMode(MagicVoiceMode mode) => mode switch
    {
        MagicVoiceMode.Monster => "Monstruo",
        MagicVoiceMode.Cartoon => "Caricatura",
        MagicVoiceMode.Male => "Masculina",
        MagicVoiceMode.Female => "Femenina",
        _ => "Monstruo"
    };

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
