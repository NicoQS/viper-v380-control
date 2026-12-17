namespace ViperV380.Core.Diagnostics;

public enum AppCliMode
{
    Gui,
    Probe,
    RestartAudio,
    RepairCaptureApo,
    RestoreCaptureApo
}

public static class CliModeSelector
{
    public static bool TrySelectMode(string[] args, out AppCliMode mode, out string? error)
    {
        mode = AppCliMode.Gui;
        error = null;

        var matched = new List<(string Flag, AppCliMode Mode)>(4);
        if (HasFlag(args, "--probe")) matched.Add(("--probe", AppCliMode.Probe));
        if (HasFlag(args, "--restart-audio")) matched.Add(("--restart-audio", AppCliMode.RestartAudio));
        if (HasFlag(args, "--repair-capture-apo")) matched.Add(("--repair-capture-apo", AppCliMode.RepairCaptureApo));
        if (HasFlag(args, "--restore-capture-apo")) matched.Add(("--restore-capture-apo", AppCliMode.RestoreCaptureApo));

        if (matched.Count > 1)
        {
            string flags = string.Join(", ", matched.Select(m => m.Flag));
            error = $"Error: conflicting CLI mode flags cannot be combined ({flags}).";
            return false;
        }

        if (matched.Count == 1)
        {
            mode = matched[0].Mode;
        }

        return true;
    }

    public static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
}
