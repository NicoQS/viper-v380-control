using System.Runtime.InteropServices;
using ViperV380.Core.Diagnostics;
using ViperV380.Hardware.Audio;
using ViperV380.Hardware.Hid;
using ViperV380.Hardware.Platform;

namespace ViperV380.App;

public static class Program
{
    private const string SingleInstanceMutexName = @"Local\ViperV380Control_SingleInstance_v1";
    private const string ShowWindowEventName = @"Local\ViperV380Control_ShowWindow_v1";

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    public static int Main(string[] args)
    {
        if (!CliModeSelector.TrySelectMode(args, out AppCliMode cliMode, out string? modeError))
        {
            if (!Console.IsOutputRedirected) AttachConsole(-1);
            Console.Error.WriteLine(modeError);
            return 1;
        }

        switch (cliMode)
        {
            case AppCliMode.Probe:
                if (!Console.IsOutputRedirected) AttachConsole(-1);
                return RunProbeCli();

            case AppCliMode.RestartAudio:
            {
                if (!Console.IsOutputRedirected) AttachConsole(-1);
                var system = new WindowsSystemIntegration();
                var result = system.ExecuteAudioServiceRestartElevated();
                Console.WriteLine(result.Message);
                return result.Success ? 0 : 1;
            }

            case AppCliMode.RepairCaptureApo:
            case AppCliMode.RestoreCaptureApo:
            {
                if (!Console.IsOutputRedirected) AttachConsole(-1);

                if (!TryGetOptionalArgValue(args, "--backup-path", out string? backupPath))
                {
                    Console.Error.WriteLine("Error: --backup-path requires a value.");
                    return 1;
                }

                if (!TryGetOptionalArgValue(args, "--endpoint", out string? endpoint))
                {
                    Console.Error.WriteLine("Error: --endpoint requires a value.");
                    return 1;
                }

                bool restore = cliMode == AppCliMode.RestoreCaptureApo;
                var system = new WindowsSystemIntegration(backupPath);
                var result = system.ExecuteCaptureApoRepairElevated(restore, endpoint);
                Console.WriteLine(result.Message);
                return result.Success ? 0 : 1;
            }
        }

        bool startMinimized = CliModeSelector.HasFlag(args, "--minimized");

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            if (!startMinimized && EventWaitHandle.TryOpenExisting(ShowWindowEventName, out var showSignal))
            {
                using (showSignal)
                {
                    showSignal.Set();
                }
            }
            return 0;
        }

        using var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        var app = new App(startMinimized, activateEvent);
        app.InitializeComponent();
        return app.Run();
    }

    private static int RunProbeCli()
    {
        var system = new WindowsSystemIntegration();
        using var audio = new ViperAudioDspAdapter(system);
        using var hid = new ViperHidController();

        bool hidFound = hid.TryConnect();
        var probe = audio.RunNonDestructiveProbe();
        var c = probe.Connection;

        Console.WriteLine("=== Patriot Viper V380 Live Hardware Probe ===");
        Console.WriteLine($"Render Endpoint : {(c.RenderConnected ? $"{c.RenderEndpoint!.FriendlyName} [{c.RenderEndpoint.Id}]" : "NOT FOUND")}");
        Console.WriteLine($"Capture Endpoint: {(c.CaptureConnected ? $"{c.CaptureEndpoint!.FriendlyName} [{c.CaptureEndpoint.Id}]" : "NOT FOUND")}");
        Console.WriteLine($"HID Interface   : {(hidFound ? hid.DevicePath : "NOT FOUND")}");
        Console.WriteLine($"Feature Mask    : 0x{c.Capabilities.RawMask:X8} (EQ={c.Capabilities.Equalizer}, SurrMax={c.Capabilities.SurroundMax}, ENC={c.Capabilities.Enc}, Magic={c.Capabilities.MagicVoice}, Echo={c.Capabilities.MicEcho}, VC={c.Capabilities.VoiceClarity}, DynBass={c.Capabilities.DynamicBass}, SmartVol={c.Capabilities.SmartVolume}, Brilliant={c.Capabilities.AudioBrilliant})");
        Console.WriteLine($"7.1 Surround    : {(probe.Surround71CurrentState.HasValue ? (probe.Surround71CurrentState.Value ? "ON" : "OFF") : "Unavailable")}");
        Console.WriteLine($"Hardware Sidetone: {(c.HasSidetoneControl ? "Available" : "Not exposed by driver topology")}");
        Console.WriteLine($"VoIP Capture APO: {(c.CaptureVoipPlan?.IsVoipReady == true ? "READY (COMMUNICATIONS registered)" : $"MISSING {string.Join(", ", c.CaptureVoipPlan?.MissingModes ?? [])}")}");
        Console.WriteLine($"COM Write Test  : {(probe.WriteReadbackVerified ? "VERIFIED (write + readback + restore without Admin)" : "FAILED")}");
        Console.WriteLine($"Summary         : {probe.Summary}");
        Console.WriteLine("--- Topology Diagnostics ---");
        foreach (string line in audio.InspectRenderTopologyDiagnostics())
        {
            Console.WriteLine(line);
        }

        return (c.RenderConnected && c.CaptureConnected && hidFound && probe.WriteReadbackVerified) ? 0 : 2;
    }

    private static bool TryGetOptionalArgValue(string[] args, string name, out string? value)
    {
        value = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            value = args[i + 1];
            return true;
        }

        return true;
    }
}
