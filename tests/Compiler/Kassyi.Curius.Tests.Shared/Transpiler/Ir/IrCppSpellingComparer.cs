#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Naming;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Backends.Cpp.Support;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Sequencing;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Spells every expression of a method that the C++ writer supports twice, once from the IR and once with the syntax
/// rules of the same dialect, and compares the two texts. The syntax route is the oracle: a form whose texts differ
/// is not supported until the writer is fixed.
/// </summary>
/// <remarks>
/// One key is the exception: <c>IrConstant/Null</c>. The IR holds <c>null</c>, <c>default</c>, <c>default(T)</c> and
/// <c>(T)null</c> as one constant, which the syntax route spells by the shape of the syntax, so it cannot be the
/// oracle there. That key is compared with the rule by type (the empty view for an array, the zero value for any other
/// type, with the type spelled by the syntax route), which the writer also implements: its count is a check of the
/// spelling of the type only and cannot fail on the rule. The real checks of null are the <c>NullSpelling</c> difference
/// of <c>IrCppRouteTests</c> (the text of a whole method) and the native run of <c>IrNullSpellingTests</c> (the value).
/// </remarks>
internal static class IrCppSpellingComparer
{
    private const string UnsupportedPlaceholder = "/*unsupported:";
    private const string SequenceStart = "([&]() {";

    /// <summary>
    /// Spells every supported expression of the body of <paramref name="method"/> from the IR and with the syntax rules
    /// of <paramref name="dialect"/>, and compares them. The body is the one before any split, decided and sequenced
    /// for the route of the dialect, whether or not the whole method is eligible.
    /// </summary>
    public static IrSpellingReport Compare(Compilation compilation, IMethodSymbol method, ITranspilerDialect dialect)
    {
        var report = new IrSpellingReport();
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        if (front.Classified is not { } classified ||
            method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } declaration)
        {
            return report;
        }

        var profile = CppBodyProfile.For(dialect);
        var decisions = IrDecisionTestContext.Create(compilation, classified, dialect);
        var decided = IrDecisions.Decide(classified, decisions);
        var sequenced = IrSequencer.Sequence(decided, new IrSequenceContext(decisions));
        var body = new IrBody(front, profile, decided, sequenced, decisions);
        var names = IrCppNames.Create(body, new TranspilerCppNameSource());

        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        using var visitor = RoslynToCudaVisitor.Rent(dialect, model);
        // The receiver of an instance device function is the explicit parameter, as MethodTranspiler sets it for the
        // body: this and the members read without this. are spelled in that form by both routes
        if (declaration is MethodDeclarationSyntax methodDeclaration &&
            ReceiverParameter.Plan(MethodEmissionPlan.Create(methodDeclaration, model, isKernel: false)).Type is
                { } receiverType)
        {
            visitor.Context.Emitter.StructSelf = new StructSelfReference(receiverType, SelfForm.ReceiverParameter);
        }

        var outputs = new IrEmissionOutputs(compilation, method.Name, null, [],
            ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
        var context = new IrCppContext(new TranspilationCppEnvironment(visitor, profile), names, outputs, body,
            IrCppReturnForm.DeviceFunction, IrCppParameterPointers.ByRefKind,
            IrCppMethodBodies.ImplicitThisOf(visitor.Context.Emitter.StructSelf));

        var where = method.ContainingType.Name + "." + method.Name;
        Walk(sequenced.Body, null, null, new Spelling(declaration.SyntaxTree.GetRoot(), visitor, context, profile, where,
            report, new IrCppNamingState(sequenced.Body)));
        return report;
    }

    // Everything one comparison of a method needs, so that the walk passes one thing
    private sealed record Spelling(SyntaxNode Root, RoslynToCudaVisitor Visitor, IrCppContext Context,
        CppBodyProfile Profile, string Method, IrSpellingReport Report, IrCppNamingState Numbers);

    private static void Walk(IrNode node, IrNode? parent, IrNode? grandparent, Spelling spelling)
    {
        if (node is IrExpression { Source.Synthesized: false } expression &&
            IrCppSupport.Of(expression, parent, spelling.Profile) is { IsSupported: true } support)
        {
            CompareExpression(expression, parent, grandparent,
                IrSupportKey.Of(spelling.Profile.Route, expression, support), spelling);
        }

        foreach (var child in IrNodeChildren.Of(node))
        {
            Walk(child, node, parent, spelling);
        }
    }

    private static void CompareExpression(IrExpression expression, IrNode? parent, IrNode? grandparent,
        IrSupportKey key, Spelling spelling)
    {
        if (HasNoTextToCompare(expression, parent, grandparent, spelling))
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // The IR holds null, default and default(T) as one constant, which the syntax route spells by the shape of the
        // syntax. The IR writer spells it by its type, so the rule by type is the oracle, with the type spelled by the
        // syntax route
        if (expression is IrConstant { Value: null } nullConstant)
        {
            spelling.Report.AddComparison(key, SpellNullByType(nullConstant, spelling),
                SpellFromIrOrMessage(expression, parent, spelling), spelling.Method + " [null by type]");
            return;
        }

        // An assignment of such a null holds the text that the two routes spell apart (NullSpelling)
        if (expression is IrAssignment && IrNodeChildren.Exists(expression, node =>
                node is IrConstant { Value: null } constant && IsSpelledApart(constant, spelling.Root)))
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        var syntax = SyntaxOf(expression, spelling.Root);
        if (syntax is null)
        {
            spelling.Report.AddComparison(key, "<no syntax at the span>", "", spelling.Method);
            return;
        }

        // The syntax route takes the value of a discard that is a whole expression body as used and leaves out the
        // cast to void (the DiscardCast difference of IrCppRouteTests, which compares the text of the whole method)
        if (expression is IrAssignment { Target: IrDiscard } && syntax.Parent is ArrowExpressionClauseSyntax)
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // The syntax route writes checked(x) and unchecked(x) as (x), which the IR does not spell: no method that holds
        // one takes the IR route (the CheckedExpression key), so the text of an expression around one is not one that
        // the IR writer gives
        if (syntax.DescendantNodesAndSelf().Any(static node => node is CheckedExpressionSyntax))
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // Both routes number the temporaries of a sequence on from those written before it in the method. The
        // comparison spells one expression at a time, so the syntax route starts from the number the IR plans for the
        // first temporary of the expression; the numbers inside the expression are still compared
        if (FirstTemporaryNumber(expression, spelling.Numbers) is { } first)
        {
            spelling.Visitor.Context.Emitter.SequenceTempCounter = first;
        }

        string legacy;
        try
        {
            legacy = SpellWithSyntax(syntax, spelling.Visitor);
        }
        catch (InvalidOperationException)
        {
            spelling.Report.AddLegacyFailure(key);
            return;
        }

        // The syntax route writes a placeholder where it reports that it does not support the syntax: it has no text
        // of the expression to compare with
        if (legacy.Contains(UnsupportedPlaceholder, StringComparison.Ordinal))
        {
            spelling.Report.AddLegacyFailure(key);
            return;
        }

        if (IsSequencedOverSizeOrName(expression, legacy, spelling.Root))
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        spelling.Report.AddComparison(key, legacy, SpellFromIrOrMessage(expression, parent, spelling),
            spelling.Method + " [" + Describe(expression, syntax) + "]");
    }

    // Whether the text of the expression alone is not one that both routes write: what holds it, or what it holds,
    // decides the text
    private static bool HasNoTextToCompare(IrExpression expression, IrNode? parent, IrNode? grandparent,
        Spelling spelling)
    {
        // The syntax route spells a conversion around the operand it converts in the one text that writes the operand.
        // While the writer has no row for the conversion, no body that holds it takes the IR route, and the text of
        // the operand alone is not one the syntax route ever writes
        if (parent is IrExpression { Source.Span: var parentSpan } &&
            parentSpan == expression.Source.Span && !IrCppSupport.Of(parent, grandparent, spelling.Profile).IsSupported)
        {
            return true;
        }

        // A discard is written by the assignment around it, which has no text for it: nothing of its own to compare
        if (expression is IrDiscard)
        {
            return true;
        }

        // The value of a sequence is the form the sequence was made of, at the span of the whole form: the syntax
        // route writes that span as the lambda around it, which the comparison of the sequence itself covers
        if (parent is IrSequence { Value: var value } && value == expression)
        {
            return true;
        }

        // An expression inside a sequence that reads a temporary of it (the initializer of a temporary of a flattened
        // operator, the target of an assignment whose array and index were stored first) has no text of its own on the
        // syntax route, which writes the original operands only inside the lambda of the sequence. The comparison of
        // the sequence covers it; a sequence nested below is compared on its own and is not looked into
        if (expression is not IrSequence && ReadsTemporary(expression))
        {
            return true;
        }

        // The syntax route spells an operand it has no row for as the whole text; the IR writer stops at it, so the
        // text of the expression is not one that the IR writer can give until every operand below it has a row. A
        // form written as its value does not write its operands (the comparison of two constant strings is the bool
        // C# folds it to), so it is compared whatever its operands are
        return !IrCppSupport.Of(expression, parent, spelling.Profile).WritesNoOperands &&
               HasUnspellableOperand(expression, spelling.Profile);
    }

    // Whether the two routes spell the null constant apart: the syntax route writes the empty view for the null of an
    // array as the IR does, and {} for its default
    private static bool IsSpelledApart(IrConstant constant, SyntaxNode root) =>
        !constant.Type.IsArrayLikeType() ||
        SyntaxOf(constant, root)?.DescendantNodesAndSelf().Any(static node =>
            node is DefaultExpressionSyntax || node.IsKind(SyntaxKind.DefaultLiteralExpression)) == true;

    // The syntax walk takes sizeof and nameof as operations that may raise (the known effect difference "a nameof is a
    // constant" of IrEffectDifferences). Over such a constant and an operand that runs a check, the syntax route keeps
    // the order of an operator in a sequence, which the IR, holding the constant, does not need. The operator is the
    // whole expression or stands inside an assignment
    private static bool IsSequencedOverSizeOrName(IrExpression expression, string legacy, SyntaxNode root) =>
        expression switch
        {
            IrBinary binary => legacy.StartsWith(SequenceStart, StringComparison.Ordinal) &&
                               HoldsSizeOrNameOperand(binary, root),
            IrAssignment => legacy.Contains(SequenceStart, StringComparison.Ordinal) &&
                            IrNodeChildren.DescendantsAndSelf(expression).OfType<IrBinary>()
                                .Any(inner => HoldsSizeOrNameOperand(inner, root)),
            _ => false
        };

    private static bool HoldsSizeOrNameOperand(IrBinary binary, SyntaxNode root) =>
        HoldsSizeOrName(binary.Left, root) || HoldsSizeOrName(binary.Right, root);

    // The number the IR plans for the first temporary of the sequences in the node, null when it holds none
    private static int? FirstTemporaryNumber(IrNode node, IrCppNamingState numbers)
    {
        int? first = null;
        if (node is IrSequence sequence)
        {
            foreach (var local in sequence.Locals)
            {
                if (numbers.TryGetSequenceNumber(local, out var number) && (first is not { } known || number < known))
                {
                    first = number;
                }
            }
        }

        foreach (var child in IrNodeChildren.Of(node))
        {
            if (FirstTemporaryNumber(child, numbers) is { } number && (first is not { } known || number < known))
            {
                first = number;
            }
        }

        return first;
    }

    // An operand made of constants only (C# folds it), written with sizeof or nameof
    private static bool HoldsSizeOrName(IrExpression operand, SyntaxNode root) =>
        IsConstantTree(operand) && SyntaxOf(operand, root) is { } syntax && syntax
            .DescendantNodesAndSelf()
            .Any(static node => node is SizeOfExpressionSyntax or InvocationExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" }
            });

    private static bool IsConstantTree(IrNode node) =>
        node is IrConstant ||
        (node is IrBinary or IrUnary or IrConversion && IrNodeChildren.Of(node).All(IsConstantTree));

    // Whether a temporary is read below the node, outside the sequences nested in it
    private static bool ReadsTemporary(IrNode node)
    {
        foreach (var child in IrNodeChildren.Of(node))
        {
            if (child is IrVariableReference { Variable.Kind: IrVariableKind.Temporary } ||
                (child is not IrSequence && ReadsTemporary(child)))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a node below the expression is one the writer has no row for on the route of the profile. A child
    // written as its value does not write its own operands, so the walk does not go below it
    private static bool HasUnspellableOperand(IrNode node, CppBodyProfile profile)
    {
        foreach (var child in IrNodeChildren.Of(node))
        {
            var support = IrCppSupport.Of(child, node, profile);
            if (!support.IsSupported || (!support.WritesNoOperands && HasUnspellableOperand(child, profile)))
            {
                return true;
            }
        }

        return false;
    }

    private static string SpellFromIrOrMessage(IrExpression expression, IrNode? parent, Spelling spelling)
    {
        try
        {
            return SpellFromIr(expression, parent, spelling);
        }
        catch (InvalidOperationException exception)
        {
            return "<" + exception.Message + ">";
        }
    }

    // <type>() for an array or a span, __curius_type<type>() for any other type, in as many parentheses as the node has
    private static string SpellNullByType(IrConstant constant, Spelling spelling)
    {
        using var writer = new SourceWriter();
        spelling.Visitor.Context.Emitter.Writer = writer;
        var isView = constant.Type.IsArrayLikeType();
        for (var i = 0; i < constant.Parentheses; i++)
        {
            writer.Append('(');
        }

        if (!isView)
        {
            writer.Append(CuriusInternalNames.Prelude.TypedValue).Append('<');
        }

        spelling.Profile.Dialect.AppendType(ref spelling.Visitor.Context, constant.Type);
        writer.Append(isView ? "()" : ">()");

        for (var i = 0; i < constant.Parentheses; i++)
        {
            writer.Append(')');
        }

        return writer.ToString();
    }

    // What the IR node and the syntax at its span are, for a difference to be told apart
    private static string Describe(IrExpression expression, ExpressionSyntax syntax) =>
        expression is IrConstant constant
            ? $"{syntax.Kind()} type={constant.Type.Name} literal={constant.LiteralText ?? "-"} " +
              $"origin={(constant.Origin is null ? "-" : "yes")} use={constant.Decided.TypeAtUse.Name}"
            : syntax.Kind().ToString();

    // The syntax of the expression and as many parentheses around it as the IR node keeps: the IR drops the
    // parentheses of a node that a pass moves, and the node is then the expression without them
    private static ExpressionSyntax? SyntaxOf(IrExpression expression, SyntaxNode root)
    {
        var syntax = IrClassificationEquivalence.FindExpression(root, expression.Source.Span);
        for (var i = 0; i < expression.Parentheses && syntax is not null; i++)
        {
            syntax = syntax.Parent as ParenthesizedExpressionSyntax;
        }

        return syntax;
    }

    private static string SpellWithSyntax(ExpressionSyntax syntax, RoslynToCudaVisitor visitor)
    {
        using var writer = new SourceWriter();
        visitor.Context.Emitter.Writer = writer;
        visitor.Visit(syntax);
        return writer.ToString();
    }

    // The use the writer passes at this place: only the expression of a statement is discarded
    private static string SpellFromIr(IrExpression expression, IrNode? parent, Spelling spelling)
    {
        using var writer = new SourceWriter();
        spelling.Visitor.Context.Emitter.Writer = writer;
        IrCppExpressionWriter.Write(expression,
            parent is IrExpressionStatement ? IrCppUse.Discarded : IrCppUse.Used, spelling.Context);
        return writer.ToString();
    }
}
