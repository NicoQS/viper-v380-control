using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ViperV380.Core.Abstractions;
using ViperV380.Core.Diagnostics;
using ViperV380.Core.Localization;
using ViperV380.Core.Persistence;
using ViperV380.Core.Protocols;
using ViperV380.Hardware.Audio;

namespace ViperV380.Hardware.Platform;

public sealed partial class WindowsSystemIntegration : ISystemIntegrationPort
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "ViperV380Control";
    private const string LegacyPatriotShortcutName = "Patriot Viper V380.lnk";
    private const string CaptureEndpointsRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
    private const string ViperSfxClsid = "{7B3431F1-140E-46A0-8539-CB60FA919DE4}";
    private const string SfxClsidValueName = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5";

    private readonly string _backupFilePath;

    public WindowsSystemIntegration(string? backupFilePath = null)
    {
        _backupFilePath = string.IsNullOrWhiteSpace(backupFilePath)
            ? Path.Combine(JsonConfigStore.GetDefaultDirectory(), "capture-apo-backup.json")
            : backupFilePath;
    }

    public string BackupFilePath => _backupFilePath;

    public static bool IsRunningAsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsValidEndpointGuidSegment(string? segment) =>
        !string.IsNullOrWhiteSpace(segment) && BracedGuidRegex().IsMatch(segment);

    public static string? ParseExplicitEndpointGuid(string? explicitEndpointId)
    {
        if (string.IsNullOrWhiteSpace(explicitEndpointId))
        {
            return null;
        }

        string? extracted = ViperAudioDspAdapter.ExtractEndpointGuid(explicitEndpointId.Trim());
        return IsValidEndpointGuidSegment(extracted) ? extracted : null;
    }

    public static string QuoteWindowsPathArgument(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path argument cannot be empty.", paramName);
        }

        if (path.IndexOfAny(['"', '\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException("Path argument contains disallowed quote or control characters.", paramName);
        }

        // Per Win32 CommandLineToArgvW rules, N trailing backslashes before a closing quote
        // must be doubled to 2N backslashes so the closing quote is not escaped.
        int trailingSlashes = 0;
        for (int i = path.Length - 1; i >= 0 && path[i] == '\\'; i--)
        {
            trailingSlashes++;
        }

        string escaped = trailingSlashes > 0
            ? path + new string('\\', trailingSlashes)
            : path;

        return $"\"{escaped}\"";
    }

    public static string BuildStartupRunCommand(string executablePath) =>
        $"{QuoteWindowsPathArgument(executablePath, nameof(executablePath))} --minimized";

    public static string BuildElevatedRepairArguments(bool restore, string backupPath, string? endpointGuid)
    {
        string action = restore ? "--restore-capture-apo" : "--repair-capture-apo";
        string quotedBackup = QuoteWindowsPathArgument(backupPath, nameof(backupPath));
        string args = $"{action} --backup-path {quotedBackup}";

        if (!restore && endpointGuid is not null)
        {
            if (!IsValidEndpointGuidSegment(endpointGuid))
            {
                throw new ArgumentException("Endpoint GUID must be a strict braced GUID.", nameof(endpointGuid));
            }

            args += $" --endpoint \"{endpointGuid}\"";
        }

        return args;
    }

    public bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: false);
        string? value = key?.GetValue(StartupValueName) as string;
        return !string.IsNullOrWhiteSpace(value);
    }

    public HardwareOperationResult SetStartupEnabled(bool enabled, string executablePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunSubKey, writable: true);

            if (key is null)
            {
                return new HardwareOperationResult(false, AppStrings.T("SysStartupOpenErr"));
            }

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    return new HardwareOperationResult(false, AppStrings.T("SysStartupEmptyPath"));
                }

                key.SetValue(StartupValueName, BuildStartupRunCommand(executablePath), RegistryValueKind.String);
                return new HardwareOperationResult(true, AppStrings.T("SysStartupEnabled"));
            }

            if (key.GetValue(StartupValueName) is not null)
            {
                key.DeleteValue(StartupValueName, throwOnMissingValue: false);
            }

            return new HardwareOperationResult(true, AppStrings.T("SysStartupRemoved"));
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, AppStrings.IsEnglish
                ? $"Startup configuration failed: {ex.Message}"
                : $"No se pudo configurar el inicio con Windows: {ex.Message}");
        }
    }

    public bool HasLegacyPatriotAutostart() => File.Exists(GetLegacyPatriotShortcutPath());

    public HardwareOperationResult DisableLegacyPatriotAutostart()
    {
        string shortcutPath = GetLegacyPatriotShortcutPath();
        if (!File.Exists(shortcutPath))
        {
            return new HardwareOperationResult(true, AppStrings.T("SysLegacyAlreadyOff"));
        }

        try
        {
            string archiveDir = Path.Combine(JsonConfigStore.GetDefaultDirectory(), "disabled-startup");
            Directory.CreateDirectory(archiveDir);
            string destination = Path.Combine(archiveDir, LegacyPatriotShortcutName);
            File.Move(shortcutPath, destination, overwrite: true);
            return new HardwareOperationResult(true, AppStrings.IsEnglish
                ? $"Moved legacy Patriot shortcut to {destination}."
                : $"Acceso directo antiguo de Patriot movido a {destination}.");
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, AppStrings.IsEnglish
                ? $"Could not move legacy Patriot shortcut: {ex.Message}"
                : $"No se pudo mover el acceso directo antiguo de Patriot: {ex.Message}");
        }
    }

    public CaptureApoPlan InspectCaptureVoipModes(string? captureEndpointId)
    {
        string? guid = ResolveCaptureEndpointGuid(captureEndpointId);
        if (guid is null)
        {
            return CaptureApoRepairPlanner.Analyze([]);
        }

        string fxPath = $@"{CaptureEndpointsRoot}\{guid}\FxProperties";
        using var fxKey = Registry.LocalMachine.OpenSubKey(fxPath, writable: false);
        string[]? currentModes = fxKey?.GetValue(XearPropertyKeys.SfxProcessingModesSupportedForStreaming.ToRegistryValueName()) as string[];
        return CaptureApoRepairPlanner.Analyze(currentModes);
    }

    public bool HasCaptureApoBackup() => File.Exists(_backupFilePath);

    public HardwareOperationResult LaunchElevatedCaptureApoRepair(string executablePath, bool restore)
    {
        string? activeCaptureGuid = restore ? null : ResolveCaptureEndpointGuid(null);
        if (!restore && activeCaptureGuid is null)
        {
            return new HardwareOperationResult(false, AppStrings.T("SysNoActiveCapture"));
        }

        try
        {
            string arguments = BuildElevatedRepairArguments(restore, _backupFilePath, activeCaptureGuid);
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas"
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return new HardwareOperationResult(false, AppStrings.T("SysUacLaunchErr"));
            }

            process.WaitForExit(15_000);
            if (!process.HasExited)
            {
                return new HardwareOperationResult(false, AppStrings.T("SysRepairTimeout"));
            }

            return process.ExitCode == 0
                ? new HardwareOperationResult(true, AppStrings.T(restore ? "SysRestoreDone" : "SysRepairDone"))
                : new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? $"Elevated helper exited with code {process.ExitCode}."
                    : $"El asistente elevado finalizó con código {process.ExitCode}.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new HardwareOperationResult(false, AppStrings.T("SysUacCanceled"));
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, AppStrings.IsEnglish
                ? $"Elevation failed: {ex.Message}"
                : $"No se pudo elevar el proceso: {ex.Message}");
        }
    }

    public HardwareOperationResult LaunchElevatedAudioServiceRestart(string executablePath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = "--restart-audio",
                UseShellExecute = true,
                Verb = "runas"
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return new HardwareOperationResult(false, AppStrings.T("SysUacLaunchErr"));
            }

            process.WaitForExit(20_000);
            if (!process.HasExited)
            {
                return new HardwareOperationResult(false, AppStrings.T("SysRestartTimeout"));
            }

            return process.ExitCode == 0
                ? new HardwareOperationResult(true, AppStrings.T("SysRestartDone"))
                : new HardwareOperationResult(false, AppStrings.IsEnglish
                    ? $"Audio restart exited with code {process.ExitCode}."
                    : $"El reinicio de audio finalizó con código {process.ExitCode}.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new HardwareOperationResult(false, AppStrings.T("SysUacCanceled"));
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, AppStrings.IsEnglish
                ? $"Failed to elevate audio restart: {ex.Message}"
                : $"Error al elevar el reinicio de audio: {ex.Message}");
        }
    }

    public HardwareOperationResult ExecuteAudioServiceRestartElevated()
    {
        if (!IsRunningAsAdministrator())
        {
            return new HardwareOperationResult(false, AppStrings.T("SysAdminRequiredAudio"));
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add("Restart-Service AudioEndpointBuilder -Force; Start-Service Audiosrv -ErrorAction SilentlyContinue");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return new HardwareOperationResult(false, "No se pudo ejecutar PowerShell para reiniciar el servicio.");
            }

            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(18_000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new HardwareOperationResult(false, "Tiempo de espera agotado al reiniciar los servicios de audio.");
            }

            string stderr = stderrTask.Wait(1_000) ? stderrTask.Result : string.Empty;
            return proc.ExitCode == 0
                ? new HardwareOperationResult(true, "AudioEndpointBuilder y Audiosrv reiniciados correctamente.")
                : new HardwareOperationResult(false, string.IsNullOrWhiteSpace(stderr) ? $"Código de salida {proc.ExitCode}" : stderr.Trim());
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, $"Error al reiniciar servicios de audio: {ex.Message}");
        }
    }

    public HardwareOperationResult ExecuteCaptureApoRepairElevated(bool restore, string? explicitEndpointId = null)
    {
        if (!IsRunningAsAdministrator())
        {
            return new HardwareOperationResult(false, "Administrator elevation is required to update HKLM Capture APO processing modes.");
        }

        string valueName = XearPropertyKeys.SfxProcessingModesSupportedForStreaming.ToRegistryValueName();

        if (restore)
        {
            if (!File.Exists(_backupFilePath))
            {
                return new HardwareOperationResult(false, $"No backup file found at {_backupFilePath}.");
            }

            CaptureApoBackupPayload? backup;
            try
            {
                backup = CaptureApoRepairPlanner.DeserializeBackup(File.ReadAllText(_backupFilePath));
            }
            catch (Exception ex)
            {
                return new HardwareOperationResult(false, $"Unable to read backup file: {ex.Message}");
            }

            if (backup is null || !IsValidEndpointGuidSegment(backup.EndpointId))
            {
                return new HardwareOperationResult(false, "Backup payload is missing, corrupt, or contains invalid mode GUIDs.");
            }

            return WriteCaptureProcessingModes(backup.EndpointId, valueName, backup.OriginalModes.ToArray(), requireViperClsid: true);
        }

        string? targetGuid = ResolveCaptureEndpointGuid(explicitEndpointId);
        if (!IsValidEndpointGuidSegment(targetGuid))
        {
            return new HardwareOperationResult(false, explicitEndpointId is not null
                ? $"Invalid Capture endpoint GUID specified: '{explicitEndpointId}'."
                : "No active Viper V380 Capture endpoint found to repair.");
        }

        // Verify HKLM FxProperties existence & Viper V380 SFX CLSID BEFORE creating or touching backup
        var targetCheck = VerifyViperCaptureFxKey(targetGuid!, requireViperClsid: true);
        if (!targetCheck.Success)
        {
            return targetCheck;
        }

        var plan = InspectCaptureVoipModes(targetGuid);
        if (plan.IsVoipReady && plan.MissingModes.Count == 0)
        {
            return new HardwareOperationResult(true, "Capture APO already supports COMMUNICATIONS/SPEECH/MEDIA modes.");
        }

        // Preserve original value atomically before first modification for this endpoint
        var backupResult = EnsureEndpointBackup(targetGuid!, plan.CurrentModes);
        if (!backupResult.Success)
        {
            return backupResult;
        }

        return WriteCaptureProcessingModes(targetGuid!, valueName, plan.TargetModes.ToArray(), requireViperClsid: true);
    }

    private HardwareOperationResult EnsureEndpointBackup(string endpointGuid, IReadOnlyList<string> currentModes)
    {
        try
        {
            if (File.Exists(_backupFilePath))
            {
                var existing = CaptureApoRepairPlanner.DeserializeBackup(File.ReadAllText(_backupFilePath));
                if (existing is not null &&
                    string.Equals(existing.EndpointId, endpointGuid, StringComparison.OrdinalIgnoreCase))
                {
                    // Valid backup already exists for this exact endpoint; never overwrite original baseline.
                    return new HardwareOperationResult(true, "Existing endpoint backup preserved.");
                }
            }

            string? dir = Path.GetDirectoryName(_backupFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var backup = CaptureApoRepairPlanner.CreateBackup(endpointGuid, currentModes);
            string tempPath = $"{_backupFilePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, CaptureApoRepairPlanner.SerializeBackup(backup));
            File.Move(tempPath, _backupFilePath, overwrite: true);
            return new HardwareOperationResult(true, "Backup saved.");
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, $"Failed to persist Capture APO backup before write: {ex.Message}");
        }
    }

    private static HardwareOperationResult VerifyViperCaptureFxKey(string endpointGuid, bool requireViperClsid)
    {
        string fxPath = $@"{CaptureEndpointsRoot}\{endpointGuid}\FxProperties";
        using var readKey = Registry.LocalMachine.OpenSubKey(fxPath, writable: false);
        if (readKey is null)
        {
            return new HardwareOperationResult(false, $"Capture FxProperties key not found for {endpointGuid}.");
        }

        if (requireViperClsid)
        {
            string? sfxClsid = readKey.GetValue(SfxClsidValueName) as string;
            if (!string.Equals(sfxClsid, ViperSfxClsid, StringComparison.OrdinalIgnoreCase))
            {
                return new HardwareOperationResult(false, $"Endpoint {endpointGuid} does not match Viper V380 SFX CLSID; refusing write.");
            }
        }

        return new HardwareOperationResult(true, "Verified.");
    }

    private static HardwareOperationResult WriteCaptureProcessingModes(
        string endpointGuid,
        string valueName,
        string[] modes,
        bool requireViperClsid)
    {
        if (!IsValidEndpointGuidSegment(endpointGuid))
        {
            return new HardwareOperationResult(false, "Invalid Capture endpoint GUID.");
        }

        var check = VerifyViperCaptureFxKey(endpointGuid, requireViperClsid);
        if (!check.Success)
        {
            return check;
        }

        string fxPath = $@"{CaptureEndpointsRoot}\{endpointGuid}\FxProperties";

        try
        {
            // Request minimal QueryValues | SetValue rights (Administrators hold SetValue+ReadKey under TrustedInstaller ownership)
            using var writeKey = Registry.LocalMachine.OpenSubKey(
                fxPath,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                RegistryRights.QueryValues | RegistryRights.SetValue);

            if (writeKey is null)
            {
                return new HardwareOperationResult(false, $"Unable to open {fxPath} with SetValue permission.");
            }

            writeKey.SetValue(valueName, modes, RegistryValueKind.MultiString);
            return new HardwareOperationResult(true, $"Updated {endpointGuid} Capture APO processing modes ({modes.Length} modes).");
        }
        catch (Exception ex)
        {
            return new HardwareOperationResult(false, $"Registry update failed: {ex.Message}");
        }
    }

    private static string? ResolveCaptureEndpointGuid(string? explicitEndpointId)
    {
        // Never fall back to auto-discovery if caller passed an explicit endpoint argument that is invalid.
        if (explicitEndpointId is not null)
        {
            return ParseExplicitEndpointGuid(explicitEndpointId);
        }

        using var audio = new ViperAudioDspAdapter();
        var conn = audio.InspectConnection();
        if (conn.CaptureEndpoint is not null)
        {
            string? extracted = ParseExplicitEndpointGuid(conn.CaptureEndpoint.Id);
            if (extracted is not null)
            {
                return extracted;
            }
        }

        // Fallback: scan active Capture keys hosting Viper V380 SFX CLSID
        using var root = Registry.LocalMachine.OpenSubKey(CaptureEndpointsRoot, writable: false);
        if (root is null)
        {
            return null;
        }

        foreach (string subName in root.GetSubKeyNames())
        {
            if (!IsValidEndpointGuidSegment(subName))
            {
                continue;
            }

            using var epKey = root.OpenSubKey(subName, writable: false);
            if (epKey?.GetValue("DeviceState") is not int state || state != 1)
            {
                continue;
            }

            using var fxKey = epKey.OpenSubKey("FxProperties", writable: false);
            if (string.Equals(fxKey?.GetValue(SfxClsidValueName) as string, ViperSfxClsid, StringComparison.OrdinalIgnoreCase))
            {
                return subName;
            }
        }

        return null;
    }

    private static string GetLegacyPatriotShortcutPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), LegacyPatriotShortcutName);

    [GeneratedRegex(@"^\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}$")]
    private static partial Regex BracedGuidRegex();
}
