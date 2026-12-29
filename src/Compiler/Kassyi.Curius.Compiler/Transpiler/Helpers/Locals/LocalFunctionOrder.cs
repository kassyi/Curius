using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Locals;

/// <summary>Writes the local functions of a statement list in an order and a form that C++ accepts.</summary>
/// <remarks>
/// [WHY] A local function is written as a C++ lambda. C# lets a statement call a local function that is declared
/// later in the same list, and lets a local function call itself or another one declared after it. A lambda cannot be
/// named before its definition, and it cannot call itself through the <c>auto</c> variable that it initializes.
/// <list type="bullet">
///   <item><description>A local function that an earlier statement uses (also through another local function) is
///   written in front of that statement. C# makes sure that every variable it captures is declared and assigned before
///   that use, so the lambda still captures it by reference.</description></item>
///   <item><description>A local function that reaches itself, directly or through others, is written as a group:
///   one lambda per member that takes the lambdas of the group as parameters, and a lambda with the name of the member
///   that passes them. Inside a member, the names of the group are lambdas of the same shape, so the body is written
///   as it is.</description></item>
/// </list>
/// What is used by what, and which local functions form a group, is decided by <see cref="LocalFunctionPlan"/>; this
/// class only walks the plan and writes.
/// </remarks>
internal sealed class LocalFunctionOrder
{
    private const string SelfPrefix = "__curius_lf_self_";
    private const string ImplPrefix = "__curius_lf_impl_";

    private readonly IReadOnlyList<StatementSyntax> _statements;
    private readonly LocalFunctionPlan _plan;
    private readonly HashSet<int> _written = [];

    private LocalFunctionOrder(IReadOnlyList<StatementSyntax> statements, LocalFunctionPlan plan, int start,
        HashSet<LocalFunctionStatementSyntax>? writtenElsewhere)
    {
        _statements = statements;
        _plan = plan;

        // The ones before start were written by the caller, and the ones in writtenElsewhere are written there
        for (var i = 0; i < statements.Count; i++)
        {
            if (plan.IsFunction(i) && (i < start || IsWrittenElsewhere(statements[i], writtenElsewhere)))
            {
                _written.Add(i);
            }
        }
    }

    private static bool IsWrittenElsewhere(StatementSyntax statement,
        HashSet<LocalFunctionStatementSyntax>? writtenElsewhere) =>
        writtenElsewhere != null && statement is LocalFunctionStatementSyntax function &&
        writtenElsewhere.Contains(function);

    /// <summary>
    /// The writer for <paramref name="statements"/> from <paramref name="start"/> on, or <see langword="null"/> when
    /// the list declares no local function.
    /// </summary>
    /// <param name="statements">The statement list.</param>
    /// <param name="start">The first statement that the caller writes.</param>
    /// <param name="model">The semantic model of the tree of the list.</param>
    /// <param name="writtenElsewhere">The local functions of the list that another writer has written, if any.</param>
    public static LocalFunctionOrder? Create(IReadOnlyList<StatementSyntax> statements, int start,
        SemanticModel model, HashSet<LocalFunctionStatementSyntax>? writtenElsewhere = null) =>
        LocalFunctionPlan.Create(statements, model) is { } plan
            ? new LocalFunctionOrder(statements, plan, start, writtenElsewhere)
            : null;

    /// <summary>
    /// Writes what the local functions of the list need before the statement at <paramref name="index"/>, and the
    /// statement itself when it is a local function. Returns <see langword="true"/> when the statement was written
    /// here or before, so the caller must not write it again.
    /// </summary>
    /// <param name="index">The statement that is about to be written.</param>
    /// <param name="context">The transpile context.</param>
    public bool TryWriteStatement(int index, ref TranspileContext context)
    {
        if (_plan.IsFunction(index) && _written.Contains(index))
        {
            return true;
        }

        // The local functions that the statement uses and that are declared later
        foreach (var used in _plan.Uses(index))
        {
            if (used > index && !_written.Contains(used) && !TryDefer(index, used, ref context))
            {
                Write(used, ref context);
            }
        }

        if (!_plan.IsFunction(index))
        {
            return false;
        }

        // Writing the local functions that this one uses may have written its group already
        if (!_written.Contains(index))
        {
            Write(index, ref context);
        }

        return true;
    }

    // [WHY] using T a = e, b = F(); lets F read a, which C++ declares with the statement. A function that a later
    // variable of a using declaration uses first is written in front of that variable (WriteDeferred), as the outputs
    // write the variables one at a time
    private bool TryDefer(int index, int function, ref TranspileContext context)
    {
        if (!UsingCpuEmitter.TryGetUsingDeclaration(_statements[index], out var declaration))
        {
            return false;
        }

        var variables = declaration.Declaration.Variables;
        for (var i = 0; i < variables.Count; i++)
        {
            if (!LocalFunctionPlan.IsUsedIn(variables[i], _statements[function], context.Query.SemanticModel))
            {
                continue;
            }

            if (i == 0)
            {
                return false;
            }

            if (!context.Emitter.DeferredFunctions.TryGetValue(variables[i], out var deferred))
            {
                deferred = [];
                context.Emitter.DeferredFunctions.Add(variables[i], deferred);
            }

            deferred.Add((this, function));
            return true;
        }

        return false;
    }

    /// <summary>
    /// Writes the local functions that <paramref name="variable"/>, a variable of a <c>using</c> declaration, is the
    /// first to use. Call it before the variable is written.
    /// </summary>
    public static void WriteDeferred(VariableDeclaratorSyntax variable, ref TranspileContext context)
    {
        if (!context.Emitter.DeferredFunctions.TryGetValue(variable, out var deferred))
        {
            return;
        }

        context.Emitter.DeferredFunctions.Remove(variable);
        foreach (var (order, function) in deferred)
        {
            if (!order._written.Contains(function))
            {
                order.Write(function, ref context);
            }
        }
    }

    // The local function with the ones of its list that its group uses first, as a lambda, or as its group
    private void Write(int index, ref TranspileContext context)
    {
        var group = _plan.Group(index);
        foreach (var member in group)
        {
            _written.Add(member);
        }

        foreach (var member in group)
        {
            foreach (var used in _plan.Uses(member))
            {
                if (_plan.IsFunction(used) && !_written.Contains(used))
                {
                    Write(used, ref context);
                }
            }
        }

        if (group.Count == 1 && !_plan.IsRecursive(index))
        {
            context.Visitor.Visit(_statements[index]);
            context.Emitter.Writer.AppendLine();
            return;
        }

        WriteGroup(_statements, group, ref context);
    }

    // A member of a group names its result type, as no deduction can reach a result that the lambdas of the group
    // return from each other. A type that has no C++ name (a StackLinq query, a delegate on the device) cannot be
    // written, so the group is not translated (a type parameter is reported where the type is written)
    private static void ReportResultWithoutSpelling(LocalFunctionStatementSyntax function, IMethodSymbol? method,
        ref TranspileContext context)
    {
        if (method is not { ReturnType: { } returnType } ||
            returnType.TypeKind is TypeKind.TypeParameter or TypeKind.Error ||
            CppTypeWriter.HasCppSpelling(context.Emitter.Dialect, returnType))
        {
            return;
        }

        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, function,
            $"The result type '{returnType.ToDisplayString()}' of the local function '{MessageText.Name(method)}' has no C++ name, " +
            "and a local function that calls itself or another local function needs one");
    }

    // auto <impl> = <capture>(auto& <self a>, auto& <self b>, <parameters>) -> <return type> { <forwarders> <body> };
    // auto <name> = <capture>(<parameters>) -> <return type> { return <impl>(<impls>, <arguments>); };
    private static void WriteGroup(IReadOnlyList<StatementSyntax> statements, IReadOnlyList<int> group,
        ref TranspileContext context)
    {
        var groupPlan = CreateGroupCapturePlan(statements, group, ref context);
        foreach (var member in group)
        {
            WriteImplementation((LocalFunctionStatementSyntax)statements[member], group, statements, in groupPlan,
                ref context);
        }

        foreach (var member in group)
        {
            WriteForwarder((LocalFunctionStatementSyntax)statements[member], group, statements, useSelves: false,
                groupPlan.KeptPastScope, groupPlan.CopiesVariables, ref context);
        }
    }

    private static LambdaCapturePlan CreateGroupCapturePlan(IReadOnlyList<StatementSyntax> statements,
        IReadOnlyList<int> group, ref TranspileContext context)
    {
        var capturesContext = false;
        var capturesRoot = false;
        var keptPastScope = false;
        var byValue = ImmutableArray.CreateBuilder<CppName>();
        foreach (var member in group)
        {
            var function = (LocalFunctionStatementSyntax)statements[member];
            var memberPlan = LambdaCapture.Create(function, function.Body, function.ExpressionBody?.Expression,
                ref context);
            capturesContext |= memberPlan.CapturesContext;
            capturesRoot |= memberPlan.CapturesRoot;
            keptPastScope |= memberPlan.KeptPastScope;
            if (!memberPlan.ByValue.IsDefaultOrEmpty)
            {
                // Two members that copy the same variable copy it once: a name may appear once in a capture list
                foreach (var name in memberPlan.ByValue)
                {
                    if (!byValue.AsStackEnumerable().Any(name, static (n, x) => LambdaCapture.IsSameName(n, x)))
                    {
                        byValue.Add(name);
                    }
                }
            }
        }

        return new LambdaCapturePlan(capturesContext, capturesRoot,
            byValue.Count == 0 ? default : byValue.ToImmutable(), keptPastScope);
    }

    // auto <impl> = <capture>(auto& <self a>, auto& <self b>, <parameters>) -> <return type> { <forwarders> <body> };
    private static void WriteImplementation(LocalFunctionStatementSyntax function, IReadOnlyList<int> group,
        IReadOnlyList<StatementSyntax> statements, in LambdaCapturePlan groupPlan, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var method = context.Query.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(function);
        var returnType = method?.ReturnType;
        ReportResultWithoutSpelling(function, method, ref context);
        writer.Append("auto ");
        AppendGroupName(function, useSelves: false, ref context);
        writer.Append(" = ");
        LambdaCapture.Append(writer, groupPlan);
        writer.Append('(');
        foreach (var other in group)
        {
            writer.Append("auto& ");
            AppendGroupName((LocalFunctionStatementSyntax)statements[other], useSelves: true, ref context);
            writer.Append(", ");
        }

        AppendParameters(function, ref context);
        writer.Append(')');
        LambdaCapture.AppendSpecifiers(writer, groupPlan);
        writer.Append(" -> ");
        RefLocals.AppendReturnType(method, ref context);
        writer.AppendLine();
        var previousMaskInScope = context.Emitter.IterationMaskInScope;
        context.Emitter.IterationMaskInScope |= method != null && IterationMaskEmitter.Takes(method, ref context);
        try
        {
            using (writer.Scope())
            {
                foreach (var other in group)
                {
                    WriteForwarder((LocalFunctionStatementSyntax)statements[other], group, statements,
                        useSelves: true, copiesClosures: false, groupPlan.CopiesVariables, ref context);
                }

                // A recursive local function checks the stack first, as a device function that calls itself does
                RecursionStackCheck.WriteForLocalFunction(function, ref context);
                LambdaTranspilerHelper.TranspileLambdaBody(ref context, function.Body,
                    function.ExpressionBody?.Expression, returnType is { SpecialType: SpecialType.System_Void });
            }
        }
        finally
        {
            context.Emitter.IterationMaskInScope = previousMaskInScope;
        }

        writer.AppendLine(";");
    }

    // auto <name> = <capture>(<parameters>) -> <return type> { return <impl>(<impls>, <arguments>); }
    // auto <name> = [=](<parameters>) mutable -> <return type> { ... }, when the implementations are mutable
    private static void WriteForwarder(LocalFunctionStatementSyntax function, IReadOnlyList<int> group,
        IReadOnlyList<StatementSyntax> statements, bool useSelves, bool copiesClosures, bool mutableImplementations,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var method = context.Query.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(function);
        var returnType = method?.ReturnType;
        writer.Append("auto ");
        CppNameResolver.AppendDeclaredName(function, function.Identifier, ref context);
        writer.Append(" = ");
        // [WHY] On state-machine CPU dialects, a delegate created from the forwarder can outlive the state function
        // where the stack-local implementation lambdas live. Because the forwarder body only forwards parameters to
        // <impl>/<self>, capturing by value ([=]) copies the closure objects without referencing stack locals.
        // A group that is kept past the scope of its implementation objects copies them as well
        // A forwarder that copies them holds const copies in a call operator that is not mutable, which cannot call a
        // mutable implementation (one that copies variables, LambdaCapture.AppendSpecifiers), so it is mutable as well
        var copiesImplementations = copiesClosures || context.Emitter.Dialect.EmulatesThreadsWithStateMachine();
        writer.Append(copiesImplementations ? "[=]" : "[&]");
        writer.Append('(');
        AppendParameters(function, ref context);
        writer.Append(')');
        writer.AppendIf(copiesImplementations && mutableImplementations, " mutable");
        writer.Append(" -> ");
        RefLocals.AppendReturnType(method, ref context);
        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendIf(returnType is not { SpecialType: SpecialType.System_Void }, "return ");
            AppendGroupName(function, useSelves, ref context);
            using (writer.Parentheses())
            {
                foreach (var other in group)
                {
                    AppendGroupName((LocalFunctionStatementSyntax)statements[other], useSelves, ref context);
                    writer.Append(", ");
                }

                AppendArguments(function, ref context);
            }

            writer.AppendLine(";");
        }

        writer.AppendLine(";");
    }

    private static void AppendGroupName(LocalFunctionStatementSyntax function, bool useSelves,
        ref TranspileContext context)
    {
        context.Emitter.Writer.Append(useSelves ? SelfPrefix : ImplPrefix);
        CppNameResolver.AppendDeclaredName(function, function.Identifier, ref context);
    }

    private static void AppendParameters(LocalFunctionStatementSyntax function, ref TranspileContext context)
    {
        var parameters = function.ParameterList.Parameters;
        for (var i = 0; i < parameters.Count; i++)
        {
            if (i > 0)
            {
                context.Emitter.Writer.Append(", ");
            }

            context.Visitor.Visit(parameters[i]);
        }

        if (TakesIterationMask(function, ref context))
        {
            IterationMaskEmitter.AppendParameter(parameters.Count > 0, ref context);
        }
    }

    private static void AppendArguments(LocalFunctionStatementSyntax function, ref TranspileContext context)
    {
        var parameters = function.ParameterList.Parameters;
        for (var i = 0; i < parameters.Count; i++)
        {
            if (i > 0)
            {
                context.Emitter.Writer.Append(", ");
            }

            CppNameResolver.AppendDeclaredName(parameters[i], parameters[i].Identifier, ref context);
        }

        // The forwarder passes on the iteration mask that it was called with
        if (TakesIterationMask(function, ref context))
        {
            context.Emitter.Writer.AppendIf(parameters.Count > 0, ", ");
            context.Emitter.Writer.Append(CuriusInternalNames.Lowering.IterationMask);
        }
    }

    private static bool TakesIterationMask(LocalFunctionStatementSyntax function, ref TranspileContext context) =>
        context.Query.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(function) is { } method &&
        IterationMaskEmitter.Takes(method, ref context);
}
