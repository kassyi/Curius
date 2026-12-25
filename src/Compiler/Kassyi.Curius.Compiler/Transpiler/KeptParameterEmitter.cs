using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Layout;
using Kassyi.Curius.Compiler.Lowering;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the by-value ref struct parameters that the native frame of a device function keeps across a split
/// (<see cref="KeptParameters"/>). The frame holds the parameter itself, and the body names it by its own name.
/// </summary>
internal static class KeptParameterEmitter
{
    /// <summary>
    /// The parameters whose incoming value the signature renames, because the frame has the one that the body uses.
    /// </summary>
    public static IReadOnlyList<string> GetRenamed(LoweredStateMachine lowered)
    {
        if (lowered.KeptParameters.IsEmpty)
        {
            return lowered.CopiedParameters;
        }

        var names = new List<string>(lowered.CopiedParameters);
        lowered.KeptParameters
            .AsStackEnumerable()
            .Select(static kept => kept.Parameter.Name)
            .AddTo(names);
        return names;
    }

    /// <summary>
    /// Writes, before the state switch, the name of each parameter as a reference to the frame's, its first value, and
    /// the references that a resume passes again:
    /// <c>auto&amp; c=__curius_ctx-&gt;c; if(__curius_state==0){c=__curius_in_c;}else{c.Data=__curius_in_c.Data;}</c>.
    /// </summary>
    public static void WriteDeclarations(ImmutableArray<KeptParameter> parameters, ref TranspileContext context)
    {
        foreach (var kept in parameters)
        {
            var writer = context.Emitter.Writer;
            var name = CppNameResolver.Resolve(kept.Parameter, kept.Parameter.Name, context.Emitter.Dialect);
            writer.Append("auto& ").AppendCppName(name).Append($"={CuriusInternalNames.StateMachine.Context}->")
                .AppendCppName(name).AppendLine(";");
            writer.Append("if");
            using (writer.Parentheses())
            {
                writer.Append($"{CuriusInternalNames.StateMachine.State}==0");
            }

            using (writer.Scope())
            {
                WriteAssignment(name, ImmutableArray<StructAbiMember>.Empty, ref context);
            }

            if (kept.References.IsEmpty && !kept.PassedAgain.AsStackEnumerable().Any(IsPassedAgainByNative))
            {
                continue;
            }

            writer.Append("else");
            using (writer.Scope())
            {
                foreach (var path in kept.References)
                {
                    WriteAssignment(name, path, ref context);
                }

                foreach (var path in kept.PassedAgain)
                {
                    if (IsPassedAgainByNative(path))
                    {
                        WriteAssignment(name, path, ref context);
                    }
                }
            }
        }
    }

    // A field that the managed code passes again, which the native frame passes again as well when it holds a reference
    // (a ref field among them), so that both paths see the same part; it keeps the others
    private static bool IsPassedAgainByNative(ImmutableArray<StructAbiMember> path)
    {
        var last = path[path.Length - 1];
        return last.StorageField is not { RefKind: RefKind.None } || KeptParameters.HoldsReference(last.Type);
    }

    // <name>.<path>=__curius_in_<name>.<path>;
    private static void WriteAssignment(CppName name, ImmutableArray<StructAbiMember> path,
        ref TranspileContext context)
    {
        using var suffix = new SourceWriter();
        foreach (var member in path)
        {
            suffix.Append(".").Append(StructMemberEmitter.GetMemberName(member, ref context));
        }

        var members = suffix.ToString();
        context.Emitter.Writer.AppendCppName(name).Append(members)
            .Append($"={CuriusInternalNames.StateMachine.CopiedParameterPrefix}").AppendCppName(name).Append(members)
            .AppendLine(";");
    }
}
