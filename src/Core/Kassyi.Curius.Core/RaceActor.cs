namespace Kassyi.Curius.Core;

/// <summary>The thread that makes an access and what the access is.</summary>
internal readonly struct RaceActor(ManagedRaceDetector detector, int tid, uint clock, int site, RaceOp op, int family)
{
    /// <summary>The detector, which holds the clocks.</summary>
    public readonly ManagedRaceDetector Detector = detector;

    /// <summary>The number of the thread in its block.</summary>
    public readonly int Tid = tid;

    /// <summary>The warp of the thread.</summary>
    public readonly int Warp = tid >> 5;

    /// <summary>The lane of the thread.</summary>
    public readonly int Lane = tid & 31;

    /// <summary>The clock of the thread at the access.</summary>
    public readonly uint Clock = clock;

    /// <summary>The site of the access.</summary>
    public readonly int Site = site;

    /// <summary>What the access does.</summary>
    public readonly RaceOp Op = op;

    /// <summary>The <see cref="ManagedRaceAtomicFamily"/> of an atomic update, as an integer.</summary>
    public readonly int Family = family;
}
