using System.Collections.Immutable;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>
/// Builds the statements that have nodes (blocks, local declarations, expression statements, <see langword="return"/>,
/// <see langword="if"/>, the loops of <see cref="IrLoopShape"/>, jumps, labeled statements); every other statement is
/// an <see cref="IrOpaqueStatement"/> leaf.
/// </summary>
internal static class IrStatementBuilder
{
    /// <summary>
    /// Builds a method or local function body: first makes the label of every labeled statement and of every loop the
    /// builder builds, so that a forward <see langword="goto"/> finds its label, then builds the block.
    /// </summary>
    public static IrBlock BuildBody(IBlockOperation body, IrBuildContext context)
    {
        RegisterLabels(body, context);
        return BuildBlock(body, context);
    }

    /// <summary>
    /// The statements that <paramref name="statement"/> keeps opaque and runs as part of the method: the sections of a
    /// <see langword="switch"/> in their order, the body of a loop, the statements of a <see langword="checked"/> or
    /// <see langword="unchecked"/> block, the body of a macro lambda; empty for any other statement.
    /// </summary>
    public static ImmutableArray<IOperation> StatementsInside(IrStatement statement)
    {
        switch (statement)
        {
            case IrOpaqueStatement opaque:
                return StatementsInside(opaque.Operation);
            case IrExpressionStatement { Expression: { } expression }:
                foreach (var node in IrNodeChildren.DescendantsAndSelf(expression))
                {
                    if (node is IrOpaqueExpression { Operation: { } operation } &&
                        MacroStatements(operation) is { IsEmpty: false } statements)
                    {
                        return statements;
                    }
                }

                return ImmutableArray<IOperation>.Empty;
            default:
                return ImmutableArray<IOperation>.Empty;
        }
    }

    // The statements of the lambda of the macro call that the statement of operation is; empty for any other statement
    private static ImmutableArray<IOperation> MacroStatements(IOperation operation)
    {
        var statement = operation;
        while (statement is not (null or IExpressionStatementOperation))
        {
            statement = statement.Parent;
        }

        if (statement is not IExpressionStatementOperation { Operation: IInvocationOperation invocation } ||
            GpuMacroClassifier.Classify(invocation.TargetMethod) is not { HasBody: true } call)
        {
            return ImmutableArray<IOperation>.Empty;
        }

        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter?.Ordinal == call.BodyOrdinal &&
                argument.Value is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda })
            {
                // [WHY] Roslyn ends the body of a void lambda with a return that is not in the source
                var statements = ImmutableArray.CreateBuilder<IOperation>(lambda.Body.Operations.Length);
                foreach (var inner in lambda.Body.Operations)
                {
                    if (inner is not IReturnOperation { IsImplicit: true, ReturnedValue: null })
                    {
                        statements.Add(inner);
                    }
                }

                return statements.ToImmutable();
            }
        }

        return ImmutableArray<IOperation>.Empty;
    }

    private static ImmutableArray<IOperation> StatementsInside(IOperation? statement)
    {
        switch (statement)
        {
            case ISwitchOperation @switch:
                var sections = ImmutableArray.CreateBuilder<IOperation>();
                foreach (var section in @switch.Cases)
                {
                    sections.AddRange(section.Body);
                }

                return sections.ToImmutable();
            case ILoopOperation loop:
                return [loop.Body];
            // [WHY] A using stays opaque, so that no writer of the IR drops the Dispose, but C# evaluates its
            // initializers as those of a plain declaration
            case IUsingDeclarationOperation @using:
                return [@using.DeclarationGroup];
            case IUsingOperation { Resources: IVariableDeclarationGroupOperation resources } @using:
                return [resources, @using.Body];
            case IUsingOperation @using:
                return [@using.Resources, @using.Body];
            case IBlockOperation { Syntax.Parent: CheckedStatementSyntax } checkedBlock:
                return checkedBlock.Operations;
            default:
                return ImmutableArray<IOperation>.Empty;
        }
    }

    /// <summary>Builds <paramref name="statements"/> of an opaque statement as one block, with their labels.</summary>
    public static IrBlock BuildNested(ImmutableArray<IOperation> statements, IrSource source, IrBuildContext context)
    {
        foreach (var statement in statements)
        {
            RegisterLabels(statement, context);
        }

        var built = ImmutableArray.CreateBuilder<IrStatement>(statements.Length);
        foreach (var statement in statements)
        {
            AddTo(built, statement, context);
        }

        return new IrBlock(built.ToImmutable(), ImmutableArray<IrVariable>.Empty, source);
    }

    /// <summary>Builds a block (a method body, a nested block) with the locals of its scope.</summary>
    public static IrBlock BuildBlock(IBlockOperation block, IrBuildContext context)
    {
        var statements = ImmutableArray.CreateBuilder<IrStatement>(block.Operations.Length);
        foreach (var statement in block.Operations)
        {
            AddTo(statements, statement, context);
        }

        var locals = LocalsOf(block.Locals, context);
        return new IrBlock(statements.ToImmutable(), locals, context.SourceOf(block));
    }

    /// <summary>Builds one statement; a declaration of several locals becomes a block of declarations.</summary>
    public static IrStatement Build(IOperation statement, IrBuildContext context)
    {
        if (statement is IBlockOperation { Syntax.Parent: not CheckedStatementSyntax } block)
        {
            var builtBlock = BuildBlock(block, context);
            var blockComments = IrSpelling.CommentsBefore(statement.Syntax, statement.IsImplicit);
            return blockComments.IsEmpty ? builtBlock : builtBlock.WithCommentsBefore(blockComments);
        }

        var built = ImmutableArray.CreateBuilder<IrStatement>();
        AddTo(built, statement, context);
        return built is [var single]
            ? single
            : new IrBlock(built.ToImmutable(), ImmutableArray<IrVariable>.Empty,
                context.SourceOf(statement).AsSynthesized());
    }

    // Adds the statements of one operation: several for a declaration of several locals
    private static void AddTo(ImmutableArray<IrStatement>.Builder statements, IOperation statement,
        IrBuildContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var first = statements.Count;
        switch (statement)
        {
            case IBlockOperation { Syntax.Parent: CheckedStatementSyntax checkedStatement } checkedBlock:
                // [WHY] checked and unchecked statements set the overflow context, which the syntax route reads, so
                // they stay to the syntax rules.
                // Roslyn binds the block of a checked statement, so the statement is the block's parent
                statements.Add(new IrOpaqueStatement(checkedStatement, checkedBlock, IrOpaqueReason.UnsupportedShape,
                    IrOpaqueSplit.Unclassified, context.SourceOf(checkedStatement, synthesized: false)));
                break;
            case IBlockOperation block:
                statements.Add(BuildBlock(block, context));
                break;
            case ILoopOperation loop:
                statements.Add(BuildLoop(loop, context));
                break;
            case IBranchOperation branch:
                statements.Add(BuildBranch(branch, context));
                break;
            case ILabeledOperation labeled:
                statements.Add(BuildLabeled(labeled, context));
                break;
            case IVariableDeclarationGroupOperation group:
                AddDeclarations(statements, group, context);
                break;
            case IExpressionStatementOperation expression:
                statements.Add(new IrExpressionStatement(
                    IrExpressionBuilder.BuildRead(expression.Operation, context), context.SourceOf(expression)));
                break;
            case IReturnOperation { Kind: OperationKind.Return } @return:
                statements.Add(new IrReturn(BuildReturnValue(@return, context), context.SourceOf(@return)));
                break;
            case IConditionalOperation { WhenTrue: { } then } conditional when conditional.Type is null:
                statements.Add(new IrIf(IrExpressionBuilder.BuildRead(conditional.Condition, context),
                    Build(then, context), conditional.WhenFalse is { } @else ? Build(@else, context) : null,
                    context.SourceOf(conditional)));
                break;
            // [WHY] using (e) S reads the value of e once, as a return does; the caller writes it back into the using
            case { Parent: IUsingOperation @using } resource when @using.Resources == resource:
                statements.Add(new IrReturn(IrExpressionBuilder.BuildRead(resource, context),
                    context.SourceOf(resource)));
                break;
            default:
                statements.Add(new IrOpaqueStatement(statement.Syntax, statement, IrOpaqueReason.UnsupportedOperation,
                    IrOpaqueSplit.Unclassified, context.SourceOf(statement)));
                break;
        }

        var comments = IrSpelling.CommentsBefore(CommentSyntaxOf(statement), statement.IsImplicit);
        if (statements.Count > first && !comments.IsEmpty)
        {
            statements[first] = statements[first].WithCommentsBefore(comments);
        }
    }

    // [WHY] Lambdas and local functions are opaque in this body and have bodies of their own, built in their own
    // context
    private static void RegisterLabels(IOperation operation, IrBuildContext context)
    {
        switch (operation)
        {
            case IAnonymousFunctionOperation or ILocalFunctionOperation:
                return;
            case ILabeledOperation labeled:
                context.Labels.Register(labeled.Label, IrLabelKind.User, labeled, context.SourceOf(labeled));
                break;
            case ILoopOperation loop when IrLoopShape.IsBuilt(loop, context.Compilation):
                var source = context.SourceOf(loop);
                context.Labels.Register(loop.ContinueLabel, IrLabelKind.Continue, loop, source);
                context.Labels.Register(loop.ExitLabel, IrLabelKind.Exit, loop, source);
                break;
        }

        foreach (var child in operation.ChildOperations)
        {
            RegisterLabels(child, context);
        }
    }

    // A loop of a shape the builder builds, with the labels the pre-pass made for it; any other loop is opaque
    private static IrStatement BuildLoop(ILoopOperation loop, IrBuildContext context)
    {
        if (!IrLoopShape.IsBuilt(loop, context.Compilation) ||
            !context.Labels.TryGet(loop.ContinueLabel, out var continueLabel) ||
            !context.Labels.TryGet(loop.ExitLabel, out var exitLabel))
        {
            return Opaque(loop, IrOpaqueReason.UnsupportedShape, context);
        }

        var source = context.SourceOf(loop);
        switch (loop)
        {
            case IWhileLoopOperation { Condition: { } condition } @while when IrLoopShape.IsWhile(@while):
                return new IrWhile(IrExpressionBuilder.BuildRead(condition, context), Build(loop.Body, context),
                    LocalsOf(loop.Locals, context), continueLabel, exitLabel, source);
            case IWhileLoopOperation { Condition: { } condition }:
                return new IrDoWhile(Build(loop.Body, context), IrExpressionBuilder.BuildRead(condition, context),
                    LocalsOf(loop.Locals, context), continueLabel, exitLabel, source);
            case IForLoopOperation @for:
                return BuildFor(@for, continueLabel, exitLabel, context);
            case IForEachLoopOperation forEach
                when IrForEachShape.TryOf(forEach, context.Compilation, out var kind, out var element,
                    out var collection):
                return new IrForEach(IrExpressionBuilder.BuildRead(collection, context),
                    context.Variables.GetLocal(forEach.Locals[0]), kind, element, Build(loop.Body, context),
                    continueLabel, exitLabel, source);
            default:
                return Opaque(loop, IrOpaqueReason.UnsupportedShape, context);
        }
    }

    // The initializers, built as the statements they are; the condition; the incrementors as expressions
    private static IrFor BuildFor(IForLoopOperation loop, IrLabel continueLabel, IrLabel exitLabel,
        IrBuildContext context)
    {
        var before = ImmutableArray.CreateBuilder<IrStatement>();
        foreach (var initializer in loop.Before)
        {
            AddTo(before, initializer, context);
        }

        var condition = loop.Condition is { } written ? IrExpressionBuilder.BuildRead(written, context) : null;
        IrLoopShape.TryIncrementors(loop, out var bottom);
        var incrementors = ImmutableArray.CreateBuilder<IrExpression>(bottom.Length);
        bottom
            .AsStackEnumerable()
            .Select(context, static (incrementor, state) =>
                IrExpressionBuilder.BuildRead(((IExpressionStatementOperation)incrementor).Operation, state)
            ).AddTo(incrementors);

        return new IrFor(before.ToImmutable(), condition, incrementors.MoveToImmutable(), Build(loop.Body, context),
            LocalsOf(loop.Locals, context), LocalsOf(loop.ConditionLocals, context), continueLabel, exitLabel,
            context.SourceOf(loop));
    }

    // A break or continue to the nearest loop, or a goto to a label of this body, that leaves no scope the IR cannot
    // exit; any other jump is opaque
    private static IrStatement BuildBranch(IBranchOperation branch, IrBuildContext context)
    {
        var kind = branch.BranchKind switch
        {
            BranchKind.Break => IrLabelKind.Exit,
            BranchKind.Continue => IrLabelKind.Continue,
            BranchKind.GoTo => IrLabelKind.User,
            _ => (IrLabelKind?)null
        };
        if (kind is null ||
            !context.Labels.TryGet(branch.Target, out var label) || label.Kind != kind ||
            !context.Labels.TryGetOwner(branch.Target, out var owner) ||
            (kind != IrLabelKind.User && owner != NearestLoop(branch)) ||
            IrJumpScopes.LeavesDisposeScope(branch, owner, context.Compilation))
        {
            return Opaque(branch, IrOpaqueReason.UnsupportedShape, context);
        }

        return new IrJump(label, context.SourceOf(branch));
    }

    private static ILoopOperation? NearestLoop(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            switch (parent)
            {
                case ILoopOperation loop:
                    return loop;
                case IAnonymousFunctionOperation or ILocalFunctionOperation:
                    return null;
            }
        }

        return null;
    }

    // L: ; has no statement of its own
    private static IrStatement BuildLabeled(ILabeledOperation labeled, IrBuildContext context)
    {
        if (!context.Labels.TryGet(labeled.Label, out var label))
        {
            return Opaque(labeled, IrOpaqueReason.UnsupportedShape, context);
        }

        var statement = labeled.Operation is null or IEmptyOperation ? null : Build(labeled.Operation, context);
        return new IrLabeledStatement(label, statement, context.SourceOf(labeled));
    }

    private static IrOpaqueStatement Opaque(IOperation statement, IrOpaqueReason reason, IrBuildContext context) =>
        new(statement.Syntax, statement, reason, IrOpaqueSplit.Unclassified, context.SourceOf(statement));

    private static SyntaxNode CommentSyntaxOf(IOperation statement) =>
        statement is IBlockOperation { Syntax.Parent: CheckedStatementSyntax checkedStatement }
            ? checkedStatement
            : statement.Syntax;

    private static ImmutableArray<IrVariable> LocalsOf(ImmutableArray<ILocalSymbol> symbols, IrBuildContext context)
    {
        if (symbols.IsEmpty)
        {
            return ImmutableArray<IrVariable>.Empty;
        }

        var locals = ImmutableArray.CreateBuilder<IrVariable>(symbols.Length);
        symbols
            .AsStackEnumerable()
            .Select(context, static (local, state) => state.Variables.GetLocal(local))
            .AddTo(locals);

        return locals.MoveToImmutable();
    }

    // int a = 1, b = a; is one declaration per local, in the order written
    private static void AddDeclarations(ImmutableArray<IrStatement>.Builder statements,
        IVariableDeclarationGroupOperation group, IrBuildContext context)
    {
        foreach (var declaration in group.Declarations)
        {
            foreach (var declarator in declaration.Declarators)
            {
                var local = declarator.Symbol;
                var initializer = (declarator.Initializer ?? declaration.Initializer)?.Value;
                var category = local.RefKind == RefKind.None
                    ? IrCategories.ForRead(local.Type)
                    : IrCategories.ForReference(local.RefKind == RefKind.RefReadOnly ? RefKind.In : RefKind.Ref);
                var value = initializer is null ? null : IrExpressionBuilder.Build(initializer, category, context);
                statements.Add(new IrLocalDeclaration(context.Variables.GetLocal(local), value,
                    context.SourceOf(declarator)));
            }
        }
    }

    private static IrExpression? BuildReturnValue(IReturnOperation operation, IrBuildContext context)
    {
        if (operation.ReturnedValue is not { } value)
        {
            return null;
        }

        var refKind = context.Method.RefKind;
        return refKind == RefKind.None
            ? IrExpressionBuilder.BuildRead(value, context)
            : IrExpressionBuilder.Build(value,
                IrCategories.ForReference(refKind == RefKind.RefReadOnly ? RefKind.In : RefKind.Ref), context);
    }
}
