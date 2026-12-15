namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// How the read of a warp collective is called: the Prelude function, the C# name for messages, and whether it takes
/// the value, the lane operand, the predicate target, the width, and the mask. <see cref="StackFunction"/> is the
/// function that runs the whole collective on the CPU stack models: (frame, site, "place", the arguments of the C#
/// call), the same name in the C++ prelude and in <c>ManagedGpuContext</c>.
/// </summary>
internal readonly record struct WarpShuffleShape(
    string ReadFunction,
    string StackFunction,
    string DisplayName,
    bool HasValue,
    bool HasLane,
    string? PredicateArgument,
    bool HasWidth,
    bool HasMask = true)
{
    /// <summary>Parameter position of the mask operand.</summary>
    public const int ShuffleMaskPosition = 0;

    /// <summary>Parameter position of the value or predicate operand.</summary>
    public const int ShuffleValuePosition = 1;

    /// <summary>Parameter position of the lane, delta, lane mask, or match predicate operand.</summary>
    public const int ShuffleLanePosition = 2;

    /// <summary>Parameter position of the shuffle width operand.</summary>
    public const int ShuffleWidthPosition = 3;

    /// <summary>Parameter name of the warp mask.</summary>
    public const string ShuffleMaskParameter = "mask";

    /// <summary>Parameter name of the value of a shuffle.</summary>
    public const string ShuffleValueParameter = "var";

    /// <summary>Parameter name of the value of a match collective.</summary>
    public const string MatchValueParameter = "value";

    /// <summary>Parameter name of the predicate of a vote collective.</summary>
    public const string VotePredicateParameter = "predicate";

    /// <summary>Parameter name of the value of a reduction collective.</summary>
    public const string ReduceValueParameter = "val";

    /// <summary>Parameter name of the shuffle width.</summary>
    public const string ShuffleWidthParameter = "width";

    private static readonly Dictionary<WarpShuffleKind, WarpShuffleShape> s_shapes = new()
    {
        [WarpShuffleKind.Sync] = Shuffle(
            CuriusInternalNames.Prelude.WarpShuffleReadSync,
            CuriusInternalNames.StackWarp.ShuffleSync,
            "Warp.ShuffleSync"),
        [WarpShuffleKind.Down] = Shuffle(
            CuriusInternalNames.Prelude.WarpShuffleReadDownSync,
            CuriusInternalNames.StackWarp.ShuffleDownSync,
            "Warp.ShuffleDownSync"),
        [WarpShuffleKind.Up] = Shuffle(
            CuriusInternalNames.Prelude.WarpShuffleReadUpSync,
            CuriusInternalNames.StackWarp.ShuffleUpSync,
            "Warp.ShuffleUpSync"),
        [WarpShuffleKind.Xor] = Shuffle(
            CuriusInternalNames.Prelude.WarpShuffleReadXorSync,
            CuriusInternalNames.StackWarp.ShuffleXorSync,
            "Warp.ShuffleXorSync"),
        [WarpShuffleKind.MatchAny] = Vote(
            CuriusInternalNames.Prelude.WarpMatchAnyRead,
            CuriusInternalNames.StackWarp.MatchAnySync,
            "Gpu.MatchAnySync"),
        [WarpShuffleKind.MatchAll] = new(
            CuriusInternalNames.Prelude.WarpMatchAllRead,
            CuriusInternalNames.StackWarp.MatchAllSync,
            "Gpu.MatchAllSync",
            HasValue: true,
            HasLane: false,
            PredicateArgument: "pred",
            HasWidth: false),
        // The votes and reductions read the mask and the published predicate or value of every lane (#845)
        [WarpShuffleKind.Ballot] = Vote(
            CuriusInternalNames.Prelude.WarpBallotRead,
            CuriusInternalNames.StackWarp.BallotSync,
            "Warp.BallotSync"),
        [WarpShuffleKind.All] = Vote(
            CuriusInternalNames.Prelude.WarpAllRead,
            CuriusInternalNames.StackWarp.AllSync,
            "Warp.AllSync"),
        [WarpShuffleKind.Any] = Vote(
            CuriusInternalNames.Prelude.WarpAnyRead,
            CuriusInternalNames.StackWarp.AnySync,
            "Warp.AnySync"),
        [WarpShuffleKind.ReduceAdd] = Vote(
            CuriusInternalNames.Prelude.WarpReduceAddRead,
            CuriusInternalNames.StackWarp.ReduceAddSync,
            "Warp.ReduceAddSync"),
        [WarpShuffleKind.ReduceMin] = Vote(
            CuriusInternalNames.Prelude.WarpReduceMinRead,
            CuriusInternalNames.StackWarp.ReduceMinSync,
            "Warp.ReduceMinSync"),
        [WarpShuffleKind.ReduceMax] = Vote(
            CuriusInternalNames.Prelude.WarpReduceMaxRead,
            CuriusInternalNames.StackWarp.ReduceMaxSync,
            "Warp.ReduceMaxSync"),
        [WarpShuffleKind.ReduceAnd] = Vote(
            CuriusInternalNames.Prelude.WarpReduceAndRead,
            CuriusInternalNames.StackWarp.ReduceAndSync,
            "Warp.ReduceAndSync"),
        [WarpShuffleKind.ReduceOr] = Vote(
            CuriusInternalNames.Prelude.WarpReduceOrRead,
            CuriusInternalNames.StackWarp.ReduceOrSync,
            "Warp.ReduceOrSync"),
        [WarpShuffleKind.ReduceXor] = Vote(
            CuriusInternalNames.Prelude.WarpReduceXorRead,
            CuriusInternalNames.StackWarp.ReduceXorSync,
            "Warp.ReduceXorSync"),
        // The lanes of the mask meet without a value
        [WarpShuffleKind.SyncWarp] = new(
            CuriusInternalNames.Prelude.WarpSyncRead,
            CuriusInternalNames.StackWarp.SyncWarp,
            "Gpu.SyncWarp",
            HasValue: false,
            HasLane: false,
            PredicateArgument: null,
            HasWidth: false),
        // The lanes that stopped at the same call in the same round: read(<root>, <frame>, <site>, "<place>")
        [WarpShuffleKind.ActiveMask] = new(
            CuriusInternalNames.Prelude.WarpActiveMaskRead,
            CuriusInternalNames.StackWarp.ActiveMask,
            "Warp.ActiveMask",
            HasValue: false,
            HasLane: false,
            PredicateArgument: null,
            HasWidth: false,
            HasMask: false),
    };

    // A shuffle: read(<root>, <frame>, <site>, mask, val, <lane operand>, width, "<place>")
    private static WarpShuffleShape Shuffle(string readFunction, string stackFunction, string displayName) =>
        new(readFunction, stackFunction, displayName, HasValue: true, HasLane: true,
            PredicateArgument: null, HasWidth: true);

    // A vote, reduction or match: read(<root>, <frame>, <site>, mask, <predicate or value>, "<place>")
    private static WarpShuffleShape Vote(string readFunction, string stackFunction, string displayName) =>
        new(readFunction, stackFunction, displayName, HasValue: true, HasLane: false,
            PredicateArgument: null, HasWidth: false);

    /// <summary>Returns the shape for <paramref name="kind"/>.</summary>
    public static WarpShuffleShape ForKind(WarpShuffleKind kind) =>
        s_shapes.TryGetValue(kind, out var shape)
            ? shape
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, $"No shuffle shape for kind {kind}");
}
