using ViperV380.Core.Diagnostics;
using ViperV380.Hardware.Platform;
using Xunit;

namespace ViperV380.Tests;

public sealed class SystemIntegrationTests
{
    [Theory]
    [InlineData("{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", true)]
    [InlineData("{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}", true)]
    [InlineData("{0.0.1.00000000}.{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", false)]
    [InlineData("..\\..\\evil", false)]
    [InlineData("", false)]
    public void IsValidEndpointGuidSegment_AcceptsStrictBracedGuidOnly(string value, bool expected)
    {
        Assert.Equal(expected, WindowsSystemIntegration.IsValidEndpointGuidSegment(value));
    }

    [Fact]
    public void BuildStartupRunCommand_QuotesExecutableAndPassesMinimizedFlag()
    {
        string cmd = WindowsSystemIntegration.BuildStartupRunCommand(@"C:\Tools\Viper V380\ViperV380Control.exe");
        Assert.Equal("\"C:\\Tools\\Viper V380\\ViperV380Control.exe\" --minimized", cmd);
    }

    [Fact]
    public void BuildElevatedRepairArguments_ContainsExpectedFlagAndQuotedBackupPath()
    {
        string repairArgs = WindowsSystemIntegration.BuildElevatedRepairArguments(
            restore: false,
            backupPath: @"C:\Users\Test User\AppData\Roaming\ViperV380Control\capture-apo-backup.json",
            endpointGuid: "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}");

        Assert.Contains("--repair-capture-apo", repairArgs);
        Assert.Contains("--endpoint \"{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}\"", repairArgs);
        Assert.Contains("--backup-path \"C:\\Users\\Test User\\AppData\\Roaming\\ViperV380Control\\capture-apo-backup.json\"", repairArgs);

        string restoreArgs = WindowsSystemIntegration.BuildElevatedRepairArguments(
            restore: true,
            backupPath: @"C:\backup.json",
            endpointGuid: null);

        Assert.Contains("--restore-capture-apo", restoreArgs);
        Assert.Contains("--backup-path \"C:\\backup.json\"", restoreArgs);
    }

    [Theory]
    [InlineData(@"C:\temp\a"" --restore-capture-apo ""b")]
    [InlineData("C:\\temp\\a\r\n--restore-capture-apo")]
    public void BuildElevatedRepairArguments_RejectsEmbeddedQuotesOrControlChars(string badPath)
    {
        Assert.Throws<ArgumentException>(() => WindowsSystemIntegration.BuildElevatedRepairArguments(
            restore: false,
            backupPath: badPath,
            endpointGuid: "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}"));
    }

    [Fact]
    public void BuildElevatedRepairArguments_EscapesTrailingBackslashSafely()
    {
        string args = WindowsSystemIntegration.BuildElevatedRepairArguments(
            restore: false,
            backupPath: @"C:\temp\dir\",
            endpointGuid: "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}");

        Assert.Contains("--backup-path \"C:\\temp\\dir\\\\\" --endpoint", args);
    }

    [Theory]
    [InlineData(@"..\..\evil")]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void ParseExplicitEndpointGuid_ReturnsNullForInvalidInput(string badEndpoint)
    {
        Assert.Null(WindowsSystemIntegration.ParseExplicitEndpointGuid(badEndpoint));
    }

    [Fact]
    public void ExecuteCaptureApoRepairElevated_RejectsNonViperEndpointWithoutPoisoningBackup()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"viper-sys-test-{Guid.NewGuid():N}");
        string backupPath = Path.Combine(tempDir, "capture-apo-backup.json");
        try
        {
            var sys = new WindowsSystemIntegration(backupPath);
            var res = sys.ExecuteCaptureApoRepairElevated(restore: false, explicitEndpointId: "{00000000-0000-0000-0000-000000000000}");
            Assert.False(res.Success);
            Assert.False(File.Exists(backupPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("--restart-audio", "--repair-capture-apo")]
    [InlineData("--restart-audio", "--restore-capture-apo")]
    [InlineData("--probe", "--restart-audio")]
    [InlineData("--repair-capture-apo", "--restore-capture-apo")]
    public void CliModeSelector_RejectsMutuallyExclusiveModes(string flagA, string flagB)
    {
        Assert.False(CliModeSelector.TrySelectMode([flagA, flagB], out _, out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData(null, AppCliMode.Gui)]
    [InlineData("--minimized", AppCliMode.Gui)]
    [InlineData("--probe", AppCliMode.Probe)]
    [InlineData("--restart-audio", AppCliMode.RestartAudio)]
    [InlineData("--repair-capture-apo", AppCliMode.RepairCaptureApo)]
    [InlineData("--restore-capture-apo", AppCliMode.RestoreCaptureApo)]
    public void CliModeSelector_SelectsSingleValidMode(string? flag, AppCliMode expected)
    {
        string[] args = flag is null ? [] : [flag];
        Assert.True(CliModeSelector.TrySelectMode(args, out AppCliMode mode, out string? error));
        Assert.Equal(expected, mode);
        Assert.Null(error);
    }

    [Fact]
    public void ExecuteAudioServiceRestartElevated_FailsClosedWhenNotAdmin()
    {
        if (WindowsSystemIntegration.IsRunningAsAdministrator())
        {
            return;
        }

        var sys = new WindowsSystemIntegration();
        var res = sys.ExecuteAudioServiceRestartElevated();
        Assert.False(res.Success);
    }
}
