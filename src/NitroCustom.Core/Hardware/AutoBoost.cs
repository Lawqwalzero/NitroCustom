namespace NitroCustom.Core.Hardware;

/// <summary>
/// Decides when the Adaptive profile (ThermalProfile.Optimal) lets the CPU boost. Boost costs heat and takes power from the graphics card,
/// so it is on only when the card is not the limit. Switches are rare on purpose: a decision needs a steady load.
/// </summary>
public sealed class AutoBoost
{
    /// <summary>Above this the graphics card is the limit and boost adds no frames.</summary>
    public const double GpuLimited = 80;

    /// <summary>Below this there is room on the card; with a full CPU thread the CPU is the limit.</summary>
    public const double GpuHasRoom = 70;

    /// <summary>Below this no game is running: desktop work, where boost makes short tasks quicker.</summary>
    public const double GpuIdle = 25;

    private const double ThreadFull = 85;
    private const double ThreadFree = 60;

    /// <summary>Readings in favour of a change; the service takes one every 5 s.</summary>
    public const int GameVotes = 3, IdleVotes = 6;

    /// <summary>Boost needed again this soon after it was turned off means it helps this game, so it stays for a while.</summary>
    private static readonly TimeSpan QuickReturn = TimeSpan.FromMinutes(3), Hold = TimeSpan.FromMinutes(15);

    private int _votes;
    private TimeSpan? _offAt;
    private TimeSpan _holdUntil;

    public bool On { get; private set; }

    /// <summary>Takes one reading. Returns true when <see cref="On"/> has changed.</summary>
    /// <param name="now">Any clock that only goes forward.</param>
    public bool Update(LoadSample load, TimeSpan now)
    {
        if (Wanted(load) is not { } wanted || wanted == On || (!wanted && now < _holdUntil))
        {
            _votes = Math.Max(0, _votes - 1); // one odd reading must not throw away the others
            return false;
        }
        var idle = load.Gpu < GpuIdle;
        if (++_votes < (idle ? IdleVotes : GameVotes)) return false;

        _votes = 0;
        On = wanted;
        if (!wanted) _offAt = now;
        else if (!idle && _offAt is { } off && now - off < QuickReturn) _holdUntil = now + Hold;
        return true;
    }

    /// <summary>Null = in between, leave it as it is.</summary>
    private static bool? Wanted(LoadSample load) => load switch
    {
        { Gpu: >= GpuLimited } => false,
        { Gpu: < GpuIdle } => true,
        { Gpu: < GpuHasRoom, Thread: >= ThreadFull } => true,
        { Gpu: < GpuHasRoom, Thread: < ThreadFree } => false, // a light game or a frame limit: enough speed already
        _ => null,
    };
}
