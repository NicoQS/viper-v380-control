using ViperV380.Core.Diagnostics;
using Xunit;

namespace ViperV380.Tests;

public sealed class CaptureApoRepairPlanTests
{
    [Fact]
    public void Analyze_WhenOnlyDefaultPresent_RequiresRepairAndAddsVoipModesWithoutDuplicates()
    {
        var plan = CaptureApoRepairPlanner.Analyze([CaptureApoRepairPlanner.DefaultModeGuid]);

        Assert.False(plan.IsVoipReady);
        Assert.Contains(CaptureApoRepairPlanner.CommunicationsModeGuid, plan.MissingModes);
        Assert.Equal(4, plan.TargetModes.Count);
        Assert.Contains(CaptureApoRepairPlanner.DefaultModeGuid, plan.TargetModes);
        Assert.Contains(CaptureApoRepairPlanner.CommunicationsModeGuid, plan.TargetModes);
        Assert.Contains(CaptureApoRepairPlanner.SpeechModeGuid, plan.TargetModes);
        Assert.Contains(CaptureApoRepairPlanner.MediaModeGuid, plan.TargetModes);
    }

    [Fact]
    public void Analyze_IsCaseInsensitiveAndIdempotentWhenAlreadyPatched()
    {
        var existing = new[]
        {
            CaptureApoRepairPlanner.DefaultModeGuid.ToLowerInvariant(),
            CaptureApoRepairPlanner.CommunicationsModeGuid.ToLowerInvariant(),
            CaptureApoRepairPlanner.SpeechModeGuid.ToUpperInvariant(),
            CaptureApoRepairPlanner.MediaModeGuid.ToLowerInvariant()
        };

        var plan = CaptureApoRepairPlanner.Analyze(existing);

        Assert.True(plan.IsVoipReady);
        Assert.Empty(plan.MissingModes);
        Assert.Equal(4, plan.TargetModes.Count);
    }

    [Fact]
    public void BackupPayload_RoundTripsOriginalModesForSafeRestore()
    {
        var original = new[] { CaptureApoRepairPlanner.DefaultModeGuid };
        var backup = CaptureApoRepairPlanner.CreateBackup("{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", original);

        string json = CaptureApoRepairPlanner.SerializeBackup(backup);
        var restored = CaptureApoRepairPlanner.DeserializeBackup(json);

        Assert.NotNull(restored);
        Assert.Equal("{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", restored!.EndpointId);
        Assert.Equal(original, restored.OriginalModes);
    }

    [Theory]
    [InlineData("{ bad json")]
    [InlineData("{\"EndpointId\":\"{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}\"}")]
    [InlineData("{\"EndpointId\":\"{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}\",\"OriginalModes\":[\"not-a-guid\"]}")]
    [InlineData("{\"EndpointId\":\"{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}\",\"OriginalModes\":[null]}")]
    public void DeserializeBackup_RejectsCorruptPartialOrNonGuidModesWithoutThrowing(string json)
    {
        Assert.Null(CaptureApoRepairPlanner.DeserializeBackup(json));
    }
}
