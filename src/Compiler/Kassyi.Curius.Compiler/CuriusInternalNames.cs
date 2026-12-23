namespace Kassyi.Curius.Compiler;

/// <summary>Identifiers the compiler emits into generated host and device code.</summary>
/// <remarks>
/// <para>
/// CURI0055 rejects user identifiers containing <c>__</c>, so names under the <c>__curius_</c> prefix cannot collide with
/// user code. The nested classes other than <see cref="Renamed"/> are generated from <c>Resources/InternalNames.yml</c>,
/// which also records which names the Prelude declares; the build checks those against <c>Resources/Prelude</c>.
/// </para>
/// <para>
/// A name belongs in the YAML when something outside one emitter also spells it: the Prelude, a native export, another
/// emitter, or both the host and the device code. A temporary whose declaration and uses one emitter writes may stay a
/// constant in that file, but it must not start with <see cref="Renamed.IdentifierPrefix"/> or
/// <see cref="Renamed.MemberPrefix"/>.
/// </para>
/// </remarks>
internal static partial class CuriusInternalNames
{
    /// <summary>The prefix of every name the compiler declares; a user name cannot start with it (CURI0055).</summary>
    public const string Prefix = "__curius_";

    /// <summary>Whether <paramref name="name"/> is a name the compiler declared (it starts with <see cref="Prefix"/>).</summary>
    public static bool IsCompilerName(string name) => name.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Family prefixes for renamed user declarations (see CppNameResolver). No other name may start with them.</summary>
    internal static class Renamed
    {
        public const string IdentifierPrefix = CuriusNameEncoding.IdentifierPrefix;
        public const string InlinedIdentifierPrefix = CuriusNameEncoding.InlinedIdentifierPrefix;
        public const string MemberPrefix = CuriusNameEncoding.MemberPrefix;
        public const string BackingFieldPrefix = CuriusNameEncoding.BackingFieldPrefix;
        public const string EscapedIdentifierPrefix = CuriusNameEncoding.EscapedIdentifierPrefix;
        public const string EscapedInlinedIdentifierPrefix = CuriusNameEncoding.EscapedInlinedIdentifierPrefix;
        public const string EscapedMemberPrefix = CuriusNameEncoding.EscapedMemberPrefix;
        public const string EscapedBackingFieldPrefix = CuriusNameEncoding.EscapedBackingFieldPrefix;
    }

    internal static partial class StateMachine
    {
        /// <summary>Marks the current thread's state machine as finished.</summary>
        public const string Termination = State + " = -1;";
    }

    internal static partial class StackLinq
    {
        /// <summary>
        /// Suffix of a position stage's argument local (<c>__curius_stage_&lt;i&gt;_n</c>), evaluated before the loop.
        /// </summary>
        public const string StageCountSuffix = "_n";

        /// <summary>
        /// Suffix of a <c>SkipWhile</c> stage's state flag (<c>__curius_stage_&lt;i&gt;_skipping</c>).
        /// </summary>
        public const string StageSkippingSuffix = "_skipping";

        /// <summary>
        /// Suffix of an element counter (<c>__curius_fusion_res_count</c>, <c>__curius_stage_&lt;i&gt;_count</c>).
        /// </summary>
        public const string CountSuffix = "_count";

        /// <summary>
        /// Suffix of a terminal's match flag (<c>__curius_fusion_res_found</c>).
        /// </summary>
        public const string FoundSuffix = "_found";

        /// <summary>
        /// Suffix of a terminal's initialized flag (<c>__curius_fusion_res_init</c>).
        /// </summary>
        public const string InitSuffix = "_init";

        /// <summary>
        /// Suffix of <c>Contains</c>'s target value local (<c>__curius_fusion_res_target</c>).
        /// </summary>
        public const string TargetSuffix = "_target";
    }
}
