using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the by-value ref struct arguments of the calls that may suspend, of which the managed frame of the caller keeps
/// the parts that the callee cannot reach (<see cref="KeptArgument"/>). The caller calls the state machine of the callee
/// again on every resume and passes the argument again, with the changes that its variable got meanwhile; the callee has
/// to see the value that the first of these calls passed.
/// </summary>
/// <remarks>
/// The frame holds, for each such call, whether it is suspended and the bytes of the parts. Each argument goes through a
/// method of the caller's class, which stores the parts of its copy when the call starts and puts them back into the copy
/// when it goes on. The variable of the caller is never written.
/// </remarks>
internal sealed class ManagedKeptArguments
{
    private const string Copy = "value";
    private const string Suspended = "suspended";
    private const string Kept = "kept";

    private readonly ImmutableArray<ManagedKeptArgument> _arguments;
    private readonly IMethodSymbol _caller;
    private readonly string _context;

    private ManagedKeptArguments(ImmutableArray<ManagedKeptArgument> arguments, IMethodSymbol caller, bool isUnsafe)
    {
        _arguments = arguments;
        _caller = caller;
        _context = CuriusInternalNames.StateMachine.Context + (isUnsafe ? "->" : ".");
    }

    /// <summary>
    /// The arguments of the calls to <paramref name="callees"/>, in call order, that the frame of
    /// <paramref name="caller"/> keeps a part of.
    /// </summary>
    public static ImmutableArray<ManagedKeptArgument> Plan(ImmutableArray<IMethodSymbol> callees, IMethodSymbol caller,
        Compilation compilation)
    {
        var arguments = ImmutableArray.CreateBuilder<ManagedKeptArgument>();
        for (var call = 0; call < callees.Length; call++)
        {
            foreach (var parameter in callees[call].Parameters)
            {
                if (parameter.RefKind == RefKind.None &&
                    KeptParameters.GetKeptByCaller(parameter, caller.ContainingType, compilation) is
                        { Values: { IsEmpty: false } values })
                {
                    arguments.Add(new ManagedKeptArgument(call, parameter, values));
                }
            }
        }

        return arguments.ToImmutable();
    }

    /// <summary>The writer of the planned <paramref name="arguments"/> of <paramref name="caller"/>.</summary>
    /// <param name="arguments">The arguments that <see cref="Plan"/> found.</param>
    /// <param name="caller">The device function that calls.</param>
    /// <param name="isUnsafe">Whether the frame of the caller is an unsafe struct taken by pointer.</param>
    public static ManagedKeptArguments Create(ImmutableArray<ManagedKeptArgument> arguments, IMethodSymbol caller,
        bool isUnsafe) => new(arguments, caller, isUnsafe);

    /// <summary>
    /// Writes the fields of the frame: whether each call that keeps an argument is suspended, and the bytes of each part.
    /// </summary>
    public static void AppendFields(SourceWriter writer, string accessibility,
        ImmutableArray<ManagedKeptArgument> arguments)
    {
        var last = -1;
        foreach (var argument in arguments)
        {
            if (argument.Call != last)
            {
                writer.AppendLine($"{accessibility} bool {GetSuspendedField(argument.Call)};");
                last = argument.Call;
            }

            for (var part = 0; part < argument.Values.Length; part++)
            {
                writer.AppendLine($"{accessibility} byte[]? {GetPartField(argument, part)};");
            }
        }
    }

    /// <summary>
    /// The argument for <paramref name="parameter"/> of the call with frame <paramref name="call"/>, through the method
    /// that keeps its parts, or <paramref name="value"/> itself when the frame keeps none:
    /// <c>global::&lt;class&gt;.__curius_keep_argument_&lt;caller&gt;_&lt;call&gt;_&lt;n&gt;(&lt;value&gt;,
    /// __curius_ctx.__curius_suspended_&lt;call&gt;, ref __curius_ctx.__curius_argument_&lt;call&gt;_&lt;n&gt;_0, ...)</c>.
    /// </summary>
    public ExpressionSyntax Wrap(int call, IParameterSymbol parameter, ExpressionSyntax value)
    {
        if (!TryFind(call, parameter, out var argument))
        {
            return value;
        }

        var arguments = SyntaxFactory.SeparatedList<ArgumentSyntax>()
            .Add(SyntaxFactory.Argument(value))
            .Add(SyntaxFactory.Argument(SyntaxFactory.ParseExpression(_context + GetSuspendedField(call))));
        for (var part = 0; part < argument.Values.Length; part++)
        {
            arguments = arguments.Add(
                SyntaxFactory.Argument(SyntaxFactory.ParseExpression(_context + GetPartField(argument, part)))
                    .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword)));
        }

        using var method = new SourceWriter();
        method.AppendFullyQualifiedCsharpName(_caller.ContainingType);
        method.Append($".{GetMethod(argument)}");
        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression(method.ToString()),
            SyntaxFactory.ArgumentList(arguments)
        );
    }

    /// <summary>
    /// The call with frame <paramref name="call"/>, which records whether it is suspended when the frame keeps an argument
    /// of it: <c>ManagedGpuContext.__curius_end_call(&lt;state machine&gt;, ref
    /// __curius_ctx.__curius_suspended_&lt;call&gt;)</c>.
    /// </summary>
    public InvocationExpressionSyntax WrapCall(int call, InvocationExpressionSyntax stateMachine)
    {
        if (!_arguments
                .AsStackEnumerable()
                .Any(call, static (argument, frame) => argument.Call == frame))
        {
            return stateMachine;
        }

        var arguments = SyntaxFactory.SeparatedList<ArgumentSyntax>()
            .Add(SyntaxFactory.Argument(stateMachine))
            .Add(SyntaxFactory.Argument(SyntaxFactory.ParseExpression(_context + GetSuspendedField(call)))
                .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword)));
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(CuriusInternalNames.StateMachine.EndCall),
            SyntaxFactory.ArgumentList(arguments)
        );
    }

    /// <summary>
    /// Writes the methods that <see cref="Wrap"/> calls, with a stub of <paramref name="accessors"/> for each field that
    /// the class cannot take a reference to by its name.
    /// </summary>
    public void WriteMethods(SourceWriter writer, ManagedAccessorSet accessors, Compilation compilation)
    {
        foreach (var argument in _arguments)
        {
            var parts = ImmutableArray.CreateBuilder<ManagedKeptPart>(argument.Values.Length);
            foreach (var path in argument.Values)
            {
                parts.Add(ManagedKeptPart.Spell(Copy, path, accessors, _caller.ContainingType, compilation));
            }

            WriteMethod(writer, argument, parts.MoveToImmutable());
        }
    }

    // private static [unsafe] <type> <name>(<type> value, bool suspended, scoped ref byte[]? kept0, ...) {
    // if (suspended) { <restore>(kept0, ref value.<part>, <count>); ... } else { <keep>(ref kept0, ...); ... }
    // return value; }
    private void WriteMethod(SourceWriter writer, ManagedKeptArgument argument, ImmutableArray<ManagedKeptPart> parts)
    {
        writer.AppendLine(ManagedStateMachineEmitter.EditorBrowsableNever);
        writer.Append("private static ");
        writer.AppendIf(parts
            .AsStackEnumerable()
            .Any(static part => part.NeedsUnsafe), "unsafe ");
        writer.AppendCsharpTypeName(argument.Parameter.Type);
        writer.Append($" {GetMethod(argument)}");
        using (writer.Parentheses())
        {
            writer.AppendCsharpTypeName(argument.Parameter.Type);
            writer.Append($" {Copy}, bool {Suspended}");
            for (var i = 0; i < parts.Length; i++)
            {
                writer.Append($", scoped ref byte[]? {Kept}{Format(i)}");
            }
        }

        using (writer.Scope(" {"))
        {
            using (writer.Scope($"if ({Suspended}) {{"))
            {
                for (var i = 0; i < parts.Length; i++)
                {
                    writer.AppendLine(parts[i].SpellCall(CuriusInternalNames.StateMachine.RestoreParameter,
                        Kept + Format(i)));
                }
            }

            using (writer.Scope("else {"))
            {
                for (var i = 0; i < parts.Length; i++)
                {
                    writer.AppendLine(parts[i].SpellCall(CuriusInternalNames.StateMachine.KeepParameter,
                        $"ref {Kept}{Format(i)}"));
                }
            }

            writer.AppendLine($"return {Copy};");
        }

        writer.AppendLine();
    }

    private bool TryFind(int call, IParameterSymbol parameter, out ManagedKeptArgument found) => _arguments
        .AsStackEnumerable()
        .TryFirst((Call: call, parameter.Ordinal),
            static (argument, key) => argument.Call == key.Call && argument.Parameter.Ordinal == key.Ordinal, out found);

    private string GetMethod(in ManagedKeptArgument argument) =>
        GlobalCppNames.GetKernelDerivedName(CuriusInternalNames.StateMachine.KeepArgumentPrefix, _caller) +
        $"_{Format(argument.Call)}_{Format(argument.Parameter.Ordinal)}";

    private static string GetSuspendedField(int call) =>
        CuriusInternalNames.StateMachine.SuspendedCallPrefix + Format(call);

    private static string GetPartField(in ManagedKeptArgument argument, int part) =>
        $"{CuriusInternalNames.StateMachine.KeptArgumentPrefix}{Format(argument.Call)}_" +
        $"{Format(argument.Parameter.Ordinal)}_{Format(part)}";

    private static string Format(int number) => number.ToString(CultureInfo.InvariantCulture);
}
