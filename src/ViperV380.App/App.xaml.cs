using System.Windows;
using ViperV380.App.Tray;
using ViperV380.Core.Persistence;
using ViperV380.Core.Services;
using ViperV380.Hardware.Audio;
using ViperV380.Hardware.Hid;
using ViperV380.Hardware.Platform;

namespace ViperV380.App;

public partial class App : System.Windows.Application
{
    private readonly bool _startMinimized;
    private readonly EventWaitHandle _activateEvent;
    private CancellationTokenSource? _signalCts;
    private HeadsetCoordinator? _coordinator;
    private TrayController? _tray;
    private MainWindow? _mainWindow;

    public App(bool startMinimized, EventWaitHandle activateEvent)
    {
        _startMinimized = startMinimized;
        _activateEvent = activateEvent;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var configStore = new JsonConfigStore();
        var system = new WindowsSystemIntegration();
        var audio = new ViperAudioDspAdapter(system);
        var hid = new ViperHidController();

        _coordinator = new HeadsetCoordinator(configStore, audio, hid, system);
        _coordinator.InitializeAndApply();

        _tray = new TrayController(
            _coordinator,
            openWindowAction: () => Dispatcher.BeginInvoke(ShowControlPanel),
            exitAction: () => Dispatcher.BeginInvoke(ShutdownApplication));

        _coordinator.StateChanged += () => Dispatcher.BeginInvoke(() => _tray?.RefreshVisualState());

        StartActivationListener();

        if (!_startMinimized)
        {
            ShowControlPanel();
        }
    }

    private void StartActivationListener()
    {
        _signalCts = new CancellationTokenSource();
        CancellationToken ct = _signalCts.Token;

        Task.Run(() =>
        {
            WaitHandle[] handles = [_activateEvent, ct.WaitHandle];
            while (!ct.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                {
                    Dispatcher.BeginInvoke(ShowControlPanel);
                }
                else
                {
                    break;
                }
            }
        }, ct);
    }

    private void ShowControlPanel()
    {
        if (_coordinator is null)
        {
            return;
        }

        if (_mainWindow is null)
        {
            _mainWindow = new MainWindow(_coordinator, ShutdownApplication);
            _mainWindow.Closed += (_, _) => _mainWindow = null;
            MainWindow = _mainWindow;
        }

        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void ShutdownApplication()
    {
        _signalCts?.Cancel();
        _mainWindow?.ForceClose();
        _tray?.Dispose();
        _coordinator?.Dispose();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _coordinator?.SaveNow();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _signalCts?.Cancel();
        _signalCts?.Dispose();
        _tray?.Dispose();
        _coordinator?.Dispose();
        base.OnExit(e);
    }
}
