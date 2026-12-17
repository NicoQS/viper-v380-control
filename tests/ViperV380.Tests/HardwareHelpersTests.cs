using ViperV380.Hardware.Audio;
using Xunit;

namespace ViperV380.Tests;

public sealed class HardwareHelpersTests
{
    [Theory]
    [InlineData("{0.0.0.00000000}.{11111111-2222-3333-4444-555555555555}", "{11111111-2222-3333-4444-555555555555}")]
    [InlineData("{0.0.1.00000000}.{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}")]
    [InlineData("{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}")]
    [InlineData("", null)]
    public void ExtractEndpointGuid_ParsesMmDeviceIds(string input, string? expected)
    {
        Assert.Equal(expected, ViperAudioDspAdapter.ExtractEndpointGuid(input));
    }
}
