using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the by-value ref struct parameters that the managed state machine of a device function keeps across a split
/// (<see cref="KeptParameters"/>). A class cannot hold a ref struct, so the frame holds the bytes of its parts without
/// a reference: the state machine reads them back when it resumes and stores them when it suspends.
/// </summary>
internal sealed class ManagedKeptParameters
{
    private const string Entries = "global::Kassyi.Curius.Core.ManagedGpuContext.";

    private readonly ImmutableArray<Part> _parts;

    private ManagedKeptParameters(ImmutableArray<Part> parts)
    {
        _parts = parts;
    }

    /// <summary>
    /// Spells the parts of <paramref name="parameters"/> for the body of <paramref name="method"/>, with a stub of
    /// <paramref name="accessors"/> for each field that the body cannot take a reference to by its name.
    /// </summary>
    public static ManagedKeptParameters Create(ImmutableArray<KeptParameter> parameters, ManagedAccessorSet accessors,
        IMethodSymbol method, Compilation compilation)
    {
        var parts = ImmutableArray.CreateBuilder<Part>();
        foreach (var kept in parameters)
        {
            foreach (var path in kept.Values)
            {
                parts.Add(Spell(kept.Parameter.Name.ToCSharpIdentifier(), path, accessors, method.ContainingType,
                    compilation));
            }
        }

        return new ManagedKeptParameters(parts.ToImmutable());
    }

    /// <summary>Writes the fields of the frame: one for each part, in the order of <see cref="Create"/>.</summary>
    public static void AppendFields(SourceWriter writer, string accessibility, ImmutableArray<KeptParameter> parameters)
    {
        var index = 0;
        foreach (var kept in parameters)
        {
            for (var i = 0; i < kept.Values.Length; i++)
            {
                writer.AppendLine($"{accessibility} byte[]? {GetField(index++)};");
            }
        }
    }

    /// <summary>
    /// Restores the parts when the state machine resumes and opens a block around its body that keeps them when it
    /// suspends; nothing when there is no part.
    /// </summary>
    public KeptScope Scope(SourceWriter writer, bool isUnsafe)
    {
        if (_parts.IsEmpty)
        {
            return default;
        }

        AppendCalls(writer, isUnsafe, CuriusInternalNames.StateMachine.RestoreParameter, "");
        writer.AppendLine("try {");
        return new KeptScope(this, writer, isUnsafe);
    }

    // if (__curius_ctx.__curius_state != 0) { <entry>(<modifier><field>, ref <part>, <count>); ... }
    private void AppendCalls(SourceWriter writer, bool isUnsafe, string entry, string modifier)
    {
        var context = CuriusInternalNames.StateMachine.Context + (isUnsafe ? "->" : ".");
        using (writer.Scope($"if ({context}{CuriusInternalNames.StateMachine.State} != 0) {{"))
        {
            for (var i = 0; i < _parts.Length; i++)
            {
                var part = _parts[i];
                var call = $"{Entries}{entry}({modifier}{context}{GetField(i)}, ref {part.Reference}, {part.Count});";
                writer.AppendLine(part.NeedsUnsafe && !isUnsafe ? $"unsafe {{ {call} }}" : call);
            }
        }
    }

    private static string GetField(int index) =>
        CuriusInternalNames.StateMachine.KeptParameterPrefix + index.ToString(CultureInfo.InvariantCulture);

    private static Part Spell(string parameter, ImmutableArray<StructAbiMember> path, ManagedAccessorSet accessors,
        INamedTypeSymbol within, Compilation compilation)
    {
        var reference = parameter;
        foreach (var member in path)
        {
            // KeptParameters takes only members with a field
            if (member.StorageField is not { } field)
            {
                throw new InvalidOperationException($"The kept part '{member.Name}' has no field.");
            }

            reference = KeptParameters.IsNamed(member, within, compilation)
                ? $"{reference}.{field.Name.ToCSharpIdentifier()}"
                : accessors.SpellField(field, reference);
        }

        if (path.IsEmpty)
        {
            return new Part(reference, 1, NeedsUnsafe: false);
        }

        var last = path[path.Length - 1];
        if (last.Kind == StructAbiMemberKind.FixedBuffer)
        {
            return new Part($"{reference}[0]", last.ElementCount, NeedsUnsafe: true);
        }

        // A pointer cannot be a type argument
        return last.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol
            ? new Part($"*(nint*)&{reference}", 1, NeedsUnsafe: true)
            : new Part(reference, 1, NeedsUnsafe: false);
    }

    // An expression for the first value of the part, and how many of them follow each other
    private readonly record struct Part(string Reference, int Count, bool NeedsUnsafe);

    /// <summary>The block around the body of a state machine that keeps parameters.</summary>
    public readonly ref struct KeptScope
    {
        private readonly ManagedKeptParameters? _parameters;
        private readonly SourceWriter _writer;
        private readonly bool _isUnsafe;

        internal KeptScope(ManagedKeptParameters parameters, SourceWriter writer, bool isUnsafe)
        {
            _parameters = parameters;
            _writer = writer;
            _isUnsafe = isUnsafe;
        }

        /// <summary>Closes the block and keeps the parts.</summary>
        public void Dispose()
        {
            if (_parameters is null)
            {
                return;
            }

            _writer.AppendLine("}");
            using (_writer.Scope("finally {"))
            {
                _parameters.AppendCalls(_writer, _isUnsafe, CuriusInternalNames.StateMachine.KeepParameter, "ref ");
            }
        }
    }
}
