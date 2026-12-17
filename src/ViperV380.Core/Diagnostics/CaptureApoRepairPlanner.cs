using System.Text.Json;
using System.Text.RegularExpressions;

namespace ViperV380.Core.Diagnostics;

public sealed record CaptureApoPlan(
    bool IsVoipReady,
    IReadOnlyList<string> CurrentModes,
    IReadOnlyList<string> MissingModes,
    IReadOnlyList<string> TargetModes);

public sealed record CaptureApoBackupPayload(
    string EndpointId,
    DateTime CreatedAtUtc,
    IReadOnlyList<string> OriginalModes);

public static partial class CaptureApoRepairPlanner
{
    public const string DefaultModeGuid = "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}";
    public const string CommunicationsModeGuid = "{98951333-B9CD-48B1-A0A3-FF40682D73F7}";
    public const string SpeechModeGuid = "{FC1CFC9B-B9D6-4CFA-B5E0-4BB2166878B2}";
    public const string MediaModeGuid = "{4780004E-7133-41D8-8C74-660DADD2C0EE}";

    public static readonly IReadOnlyList<string> DesiredVoipModes =
    [
        DefaultModeGuid,
        CommunicationsModeGuid,
        SpeechModeGuid,
        MediaModeGuid
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static bool IsStrictBracedGuid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && StrictBracedGuidRegex().IsMatch(value.Trim());

    public static CaptureApoPlan Analyze(IReadOnlyList<string>? currentModes)
    {
        var normalizedCurrent = (currentModes ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existingSet = new HashSet<string>(normalizedCurrent, StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        var target = new List<string>(normalizedCurrent);

        foreach (string required in DesiredVoipModes)
        {
            if (!existingSet.Contains(required))
            {
                missing.Add(required);
                target.Add(required);
            }
        }

        bool voipReady = existingSet.Contains(CommunicationsModeGuid) && existingSet.Contains(DefaultModeGuid);
        return new CaptureApoPlan(voipReady, normalizedCurrent, missing, target);
    }

    public static CaptureApoBackupPayload CreateBackup(string endpointId, IReadOnlyList<string> originalModes) =>
        new(
            EndpointId: endpointId,
            CreatedAtUtc: DateTime.UtcNow,
            OriginalModes: originalModes.Where(IsStrictBracedGuid).Select(s => s.Trim()).ToArray());

    public static string SerializeBackup(CaptureApoBackupPayload payload) =>
        JsonSerializer.Serialize(payload, JsonOptions);

    public static CaptureApoBackupPayload? DeserializeBackup(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<CaptureApoBackupPayload>(json, JsonOptions);
            if (payload is null ||
                !IsStrictBracedGuid(payload.EndpointId) ||
                payload.OriginalModes is null)
            {
                return null;
            }

            foreach (string mode in payload.OriginalModes)
            {
                if (!IsStrictBracedGuid(mode))
                {
                    return null;
                }
            }

            return payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}$")]
    private static partial Regex StrictBracedGuidRegex();
}
