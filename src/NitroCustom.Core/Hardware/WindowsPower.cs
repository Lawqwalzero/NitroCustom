using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NitroCustom.Core.Hardware;

/// <summary>"Processor performance boost mode" of one Windows power scheme, on mains (Ac) and on battery (Dc).</summary>
public sealed record CpuBoostState(Guid Scheme, uint Ac, uint Dc)
{
    /// <summary>The same scheme with boost off: the CPU stays at its base clock.</summary>
    public CpuBoostState Off() => this with { Ac = 0, Dc = 0 };
}

/// <summary>Windows power settings changed by the service. Tests use a fake so they never touch the real ones.</summary>
public interface IWindowsPower
{
    /// <summary>Power mode overlay, see <see cref="WindowsPowerMode"/>.</summary>
    Guid GetMode();

    /// <summary>Returns the Win32 error code (0 = success).</summary>
    uint SetMode(Guid mode);

    /// <summary>Boost setting of the active power scheme.</summary>
    CpuBoostState ReadBoost();

    /// <summary>Writes the setting to <see cref="CpuBoostState.Scheme"/> and makes it take effect.</summary>
    void WriteBoost(CpuBoostState state);
}

/// <summary>
/// The real settings, through the Windows power API. For the CPU boost, limiting "maximum processor state" to 99% or the maximum frequency
/// does not work here: Windows ignores both while a game is in the foreground (measured on ANV16S-41).
/// </summary>
public sealed class WindowsPower : IWindowsPower
{
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid BoostMode = new("be337238-0d82-4146-a960-4f3749d470c7");

    public Guid GetMode() => WindowsPowerMode.Get();

    public uint SetMode(Guid mode) => WindowsPowerMode.Set(mode);

    public CpuBoostState ReadBoost()
    {
        var scheme = ActiveScheme();
        Check(PowerReadACValueIndex(0, in scheme, in Processor, in BoostMode, out var ac));
        Check(PowerReadDCValueIndex(0, in scheme, in Processor, in BoostMode, out var dc));
        return new CpuBoostState(scheme, ac, dc);
    }

    public void WriteBoost(CpuBoostState state)
    {
        var scheme = state.Scheme;
        Check(PowerWriteACValueIndex(0, in scheme, in Processor, in BoostMode, state.Ac));
        Check(PowerWriteDCValueIndex(0, in scheme, in Processor, in BoostMode, state.Dc));
        // A changed value is used only after the scheme is activated again. Never switch the user to another scheme.
        if (ActiveScheme() == scheme) Check(PowerSetActiveScheme(0, in scheme));
    }

    private static Guid ActiveScheme()
    {
        Check(PowerGetActiveScheme(0, out var pointer));
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    private static void Check(uint error)
    {
        if (error != 0) throw new Win32Exception((int)error);
    }

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, uint value);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
