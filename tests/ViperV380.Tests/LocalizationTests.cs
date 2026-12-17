using ViperV380.Core.Localization;
using ViperV380.Core.Models;
using ViperV380.Core.Protocols;
using Xunit;

namespace ViperV380.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void SpanishAndEnglishTables_HaveExactKeyParityAndNonEmptyValues()
    {
        var esKeys = AppStrings.AllSpanishKeys.ToHashSet(StringComparer.Ordinal);
        var enKeys = AppStrings.AllEnglishKeys.ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(esKeys);
        Assert.Equal(esKeys, enKeys);

        foreach (string key in esKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(AppStrings.Get("es", key)), $"Empty Spanish string for key '{key}'");
            Assert.False(string.IsNullOrWhiteSpace(AppStrings.Get("en", key)), $"Empty English string for key '{key}'");
        }
    }

    [Theory]
    [InlineData("es", "es")]
    [InlineData("es-AR", "es")]
    [InlineData("en", "en")]
    [InlineData("en-US", "en")]
    [InlineData("EN", "en")]
    [InlineData("", "es")]
    [InlineData(null, "es")]
    [InlineData("fr", "es")]
    public void NormalizeLanguage_ResolvesOnlySupportedEsOrEn(string? input, string expected)
    {
        Assert.Equal(expected, AppStrings.NormalizeLanguage(input));
    }

    [Fact]
    public void FormatEqPresetName_TranslatesAllBuiltInPresetsToEnglish()
    {
        foreach (var preset in EqualizerPresets.All)
        {
            string enName = AppStrings.FormatEqPresetName("en", preset.Name);
            Assert.False(string.IsNullOrWhiteSpace(enName));
        }

        Assert.Equal("Flat", AppStrings.FormatEqPresetName("en", "Plano"));
        Assert.Equal("CS2 Competitive", AppStrings.FormatEqPresetName("en", "CS2 Competitivo"));
        Assert.Equal("Custom", AppStrings.FormatEqPresetName("en", "Personalizado"));
    }

    [Fact]
    public void FormatVoicePreset_ReturnsNonEmptyEnglishTranslationsForAllPresets()
    {
        foreach (var preset in VoiceEffectPresets.All)
        {
            var (name, subtitle, note) = AppStrings.FormatVoicePreset("en", preset);
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.False(string.IsNullOrWhiteSpace(subtitle));
            Assert.False(string.IsNullOrWhiteSpace(note));
        }

        var announcer = VoiceEffectPresets.All.First(p => p.Name == "Anunciadora de la Grieta");
        Assert.Equal("Rift Announcer", AppStrings.FormatVoicePreset("en", announcer).Name);
    }

    [Fact]
    public void AppConfig_DefaultLanguageIsSpanishAndNormalizesInvalidValues()
    {
        var cfg = AppConfig.CreateDefault();
        Assert.Equal("es", cfg.Language);

        cfg.Language = "en-GB";
        cfg.Normalize();
        Assert.Equal("en", cfg.Language);

        cfg.Language = "invalid";
        cfg.Normalize();
        Assert.Equal("es", cfg.Language);
    }
}
