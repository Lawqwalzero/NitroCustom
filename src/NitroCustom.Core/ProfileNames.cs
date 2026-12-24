using NitroCustom.Core.Hardware;

namespace NitroCustom.Core;

public static class ProfileNames
{
    /// <summary>Mode names as Acer NitroSense shows them (Adaptive is our own), in the interface language.</summary>
    public static string Title(ThermalProfile profile) => Title(profile, Loc.Russian);

    public static string Title(ThermalProfile profile, bool russian) => profile switch
    {
        ThermalProfile.Eco => russian ? "Эко" : "Eco",
        ThermalProfile.Quiet => russian ? "Тихий" : "Quiet",
        ThermalProfile.Balanced => russian ? "Сбалансированный" : "Balanced",
        ThermalProfile.Optimal => russian ? "Адаптивный" : "Adaptive",
        ThermalProfile.Performance => russian ? "Производительность" : "Performance",
        ThermalProfile.Turbo => russian ? "Турбо" : "Turbo",
        _ => profile.ToString(),
    };

    /// <summary>Reads an English name or the name in the settings file, in any letter case.</summary>
    public static bool TryParse(string name, out ThermalProfile profile)
    {
        foreach (var p in Enum.GetValues<ThermalProfile>())
            if (name.Equals(Title(p, false), StringComparison.OrdinalIgnoreCase) || name.Equals(p.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                profile = p;
                return true;
            }
        profile = default;
        return false;
    }
}
