using System.Globalization;
using NitroCustom.Core;
using NitroCustom.Core.Hardware;
using Xunit;

namespace NitroCustom.Core.Tests;

public class LocTests
{
    [Theory]
    [InlineData("ru-RU", true)]
    [InlineData("ru", true)]
    [InlineData("en-US", false)]
    [InlineData("de-DE", false)]
    [InlineData("uk-UA", false)]
    [InlineData("", false)]
    public void OnlyRussianDisplayLanguageSelectsRussian(string culture, bool russian) =>
        Assert.Equal(russian, Loc.IsRussian(CultureInfo.GetCultureInfo(culture)));

    [Theory]
    [InlineData(ThermalProfile.Eco, "Эко", "Eco")]
    [InlineData(ThermalProfile.Quiet, "Тихий", "Quiet")]
    [InlineData(ThermalProfile.Balanced, "Сбалансированный", "Balanced")]
    [InlineData(ThermalProfile.Optimal, "Адаптивный", "Adaptive")]
    [InlineData(ThermalProfile.Performance, "Производительность", "Performance")]
    [InlineData(ThermalProfile.Turbo, "Турбо", "Turbo")]
    public void ProfileNamesFollowNitroSenseInBothLanguages(ThermalProfile profile, string ru, string en)
    {
        Assert.True(ProfileNames.TryParse(en.ToLowerInvariant(), out var byTitle) && byTitle == profile);
        Assert.True(ProfileNames.TryParse(profile.ToString(), out var byKey) && byKey == profile);
        Assert.False(ProfileNames.TryParse("128", out _));
        Assert.Equal(ru, ProfileNames.Title(profile, true));
        Assert.Equal(en, ProfileNames.Title(profile, false));
    }

    [Theory]
    [InlineData("en", "ru-RU", false)]
    [InlineData("ru", "en-US", true)]
    [InlineData(" EN ", "ru-RU", false)]
    [InlineData("", "ru-RU", true)]
    [InlineData(null, "en-US", false)]
    [InlineData("de", "ru-RU", true)]
    public void EnvironmentOverrideWinsOverTheDisplayLanguage(string? value, string culture, bool russian) =>
        Assert.Equal(russian, Loc.Resolve(value, CultureInfo.GetCultureInfo(culture)));
}
