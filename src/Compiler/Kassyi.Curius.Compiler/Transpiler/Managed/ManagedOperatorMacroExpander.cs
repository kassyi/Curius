using Microsoft.CodeAnalysis.Operations;
using Kassyi.Curius.Compiler.Transpiler.Rules.MacroRules;
using static Kassyi.Curius.Compiler.OperatorMacroCallPlanner;
using static Kassyi.Curius.Compiler.OperatorMacroContext;
using static Kassyi.Curius.Compiler.OperatorMacroResolver;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Expands an operator macro assignment (<c>c = a + b;</c> with a <c>[GpuOperatorMacro]</c> operator) into the C# call
/// of its target for the managed path, as <see cref="GpuOperatorMacroTranspiler"/> does in C++ (#711).
/// </summary>
/// <remarks>
/// <para>
/// The call is the one the resolver chose (<see cref="OperatorMacroResolver"/>, #478), whatever C# would pick for
/// the arguments as written: a value argument whose type is not the parameter's is cast to it, which applies the
/// implicit conversion C# would apply and leaves the chosen overload the only one whose parameters all match exactly.
/// The context is the variable the resolver found (#477), spelled as the body being rewritten spells it: a local that a
/// state machine keeps in its context is a field there.
/// </para>
/// <para>
/// A C# call evaluates its arguments from left to right, which is the order of the operator (result, then operands),
/// except that a result argument checks an array element that the operator checks when it stores the value: the
/// operands that check or write are evaluated into temporaries first (<see cref="LastOperandBeforeStoreCheck"/>).
/// An inner operator macro is computed into a temporary before the outer call, so the operands before it that
/// interfere with it are evaluated into temporaries first, in the C# order, as the C++ emitter does
/// (<see cref="LastSequencedOperand"/>).
/// </para>
/// <para>
/// An operand passed by reference is passed as the storage it names, as the C++ emitter passes its address: a variable,
/// an element or a call that returns by reference, a field of one or of <c>this</c>, and an auto-property, which the
/// device stores as a field (its backing field, through an <c>[UnsafeAccessor]</c> stub of
/// <see cref="ManagedAccessorSet"/>). An operand without storage (a field or an auto-property of a value) passes to an
/// <c>in</c> parameter as a value, for which C# makes a temporary.
/// </para>
/// </remarks>
internal static class ManagedOperatorMacroExpander
{
    /// <summary>
    /// The statement that <paramref name="assignment"/> (an operator macro of
    /// <see cref="ManagedRewriteClassifier.TryGetOperatorMacro"/>) becomes, or <see langword="null"/> when its context
    /// variable cannot be found (CURI0003), and the statement stays as written.
    /// </summary>
    /// <param name="assignment">The assignment, a node of the tree that <paramref name="visitor"/> rewrites.</param>
    /// <param name="macro">The operator macro on its right side.</param>
    /// <param name="semanticModel">The model of the user's tree.</param>
    /// <param name="visitor">The rewriter of the body, which rewrites the operands and the context reference.</param>
    /// <param name="spellCallee">Writes the callee of a call of a device function on the managed path.</param>
    /// <param name="accessors">The stubs of the body, which reach the backing field of an auto-property.</param>
    public static StatementSyntax? Expand(AssignmentExpressionSyntax assignment, OperatorMacro macro,
        SemanticModel semanticModel, CSharpSyntaxVisitor<SyntaxNode?> visitor,
        Func<IMethodSymbol, ExpressionSyntax> spellCallee, ManagedAccessorSet accessors)
    {
        var expansion = new Expansion(assignment, semanticModel, visitor, spellCallee, accessors);
        if (macro.Test != null)
        {
            // { <left operand> if (<test>) { ... } else { ... } }
            return expansion.AddConditional(assignment.Left, null, macro)
                ? SyntaxFactory.Block(expansion.Statements.ToImmutable())
                : null;
        }

        if (expansion.CreateCall(assignment.Left, null, macro) is not { } call)
        {
            return null;
        }

        var statement = SyntaxFactory.ExpressionStatement(call);
        if (expansion.Statements.Count == 0)
        {
            return statement;
        }

        // { <temporaries and inner calls> <call>; }
        expansion.Statements.Add(statement);
        return SyntaxFactory.Block(expansion.Statements.ToImmutable());
    }

    /// <summary>
    /// Builds the managed call of the <c>operator false</c> or <c>operator true</c> test for a user-defined
    /// <c>&amp;&amp;</c> or <c>||</c>: <c>&lt;accessor&gt;([in] &lt;operand&gt;)</c>.
    /// </summary>
    internal static InvocationExpressionSyntax CreateTruthTestCall(
        IMethodSymbol test,
        ExpressionSyntax operand,
        ManagedAccessorSet accessors)
    {
        var argument = WithModifier(operand, test.Parameters[0].RefKind);
        var argumentList = SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(argument));
        return SyntaxFactory.InvocationExpression(
            accessors.Spell(test, test.Name),
            argumentList
        );
    }

    // <modifier> <expression>: ref, out or in by the parameter, nothing for a value parameter
    private static ArgumentSyntax WithModifier(ExpressionSyntax expression, RefKind refKind) =>
        ManagedRefKinds.ArgumentKeyword(refKind) is var keyword && keyword != SyntaxKind.None
            ? SyntaxFactory.Argument(expression).WithRefKindKeyword(SyntaxFactory.Token(keyword))
            : SyntaxFactory.Argument(expression);

    private sealed class Expansion(SyntaxNode site, SemanticModel semanticModel,
        CSharpSyntaxVisitor<SyntaxNode?> visitor, Func<IMethodSymbol, ExpressionSyntax> spellCallee,
        ManagedAccessorSet accessors)
    {
        private int _nextTemp;

        public ImmutableArray<StatementSyntax>.Builder Statements { get; private set; } =
            ImmutableArray.CreateBuilder<StatementSyntax>();

        // [ref <T> <t0> = ref <target>;] <T> <t1> = <left>;
        // if (<test>(<t1>)) { <target> = <t1>; } else { <right temporaries> <target method>(<result>, <t1>, <right>); }
        // A && or || over <macro> (OperatorMacroCallPlanner.PlanConditional), as GpuOperatorMacroTranspiler writes it:
        // the left operand is evaluated once and tested, and the target is called with the right operand only when the
        // test fails. <result> or the temporary <resultTemp> receives the left operand or the target's result
        public bool AddConditional(ExpressionSyntax? result, string? resultTemp, OperatorMacro macro)
        {
            if (!TryPrepareCall(result, macro, site, semanticModel, out var call, out _) ||
                call.Result.Parameter is not { } resultParameter ||
                call.Left.Expression is not { } left)
            {
                return false;
            }

            var effects = GetOperandEffects(call, macro, site, semanticModel);
            var plan = PlanConditional(call, macro, effects, semanticModel);
            var last = plan.SpillsRight ? (int)MacroOperandRole.Right : -1;
            var arguments = PlanArguments(call, macro, effects, last, semanticModel);
            var resultPlan = FindResult(arguments);
            var resultArgument = PrepareTarget(result, resultTemp, resultParameter, plan, resultPlan, out var target);

            // The left operand: an operator macro computed into its temporary, or its value as the operand type
            var leftTemp = macro.TryGetNested(left, out var innerLeft)
                ? ComputeNested(innerLeft)
                : DeclareValue(left, macro.ResultType);
            var readFirst = plan.SpillsTarget && !StoresResult(resultParameter) ? target : null;
            if (resultArgument is null || leftTemp is null ||
                CreateTargetCall(call, arguments, resultArgument, leftTemp, readFirst, resultPlan) is not { } otherwise)
            {
                return false;
            }

            // <test accessor>([in] <left temporary>)
            var test = CreateTruthTestCall(plan.Test, Temp(leftTemp), accessors);

            // <target> = <left temporary>;
            var assignLeft = SyntaxFactory.ExpressionStatement(
                SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, target, Temp(leftTemp))
            );

            // if (<test>) { <target> = <left temporary>; } else { <call> }
            Statements.Add(
                SyntaxFactory.IfStatement(
                    test,
                    SyntaxFactory.Block(assignLeft),
                    SyntaxFactory.ElseClause(otherwise)
                )
            );
            return true;
        }

        // The argument of the result of a && or || and the <target> that receives the left operand: the temporary
        // <resultTemp> (<result> is null), a reference to <result> evaluated now (the plan spills it), or <result>
        private ArgumentSyntax? PrepareTarget(ExpressionSyntax? result, string? resultTemp, IParameterSymbol parameter,
            in MacroConditionalPlan plan, in MacroArgument resultPlan, out ExpressionSyntax target)
        {
            if (result is null)
            {
                target = Temp(resultTemp);
                return CreateArgument(target, parameter, isVariable: true, conversion: null);
            }

            if (plan.SpillsTarget && TryDeclareElementTarget(result) is { } element)
            {
                target = element;
                return CreateArgument(target, parameter, isVariable: true, conversion: null);
            }

            if (plan.SpillsTarget && TryCreateReference(result) is { } reference)
            {
                // ref <target type> <temp> = ref <target>;
                var temp = NextTemp();
                Statements.Add(DeclareLocal(semanticModel.GetTypeSymbol(result), temp,
                    SyntaxFactory.RefExpression(reference), RefKind.Ref));
                target = Temp(temp);
                return CreateArgument(target, parameter, isVariable: true, conversion: null);
            }

            target = Visit(result);
            return CreateOperand(resultPlan, null);
        }

        // The argument of the result in <arguments>
        private static MacroArgument FindResult(ImmutableArray<MacroArgument> arguments) =>
            arguments
                .AsStackEnumerable()
                .First(static argument => argument.Role == MacroOperandRole.Result);

        // { [<result>] <right temporaries> <target method>(<context>, <result>, <left temporary>, <right>); }: the call
        // of the target when the test of a && or || fails, after the statements that compute an operator macro among the
        // right operands; null when an operand cannot be expanded. <readFirst>, a result passed by value or as in, is an
        // argument that C# evaluates before the right operand, so its value or its location goes into a temporary before
        // those statements, as GpuOperatorMacroTranspiler.DeclareTargetArgument writes it
        private BlockSyntax? CreateTargetCall(in MacroCall call, ImmutableArray<MacroArgument> plan,
            ArgumentSyntax resultArgument, string leftTemp, ExpressionSyntax? readFirst, in MacroArgument resultPlan)
        {
            var outer = Statements;
            Statements = ImmutableArray.CreateBuilder<StatementSyntax>();
            try
            {
                if (readFirst is not null)
                {
                    resultArgument = Spill(readFirst, resultPlan,
                        isVariable: !resultArgument.RefKindKeyword.IsKind(SyntaxKind.None));
                }

                if (CreateTargetArguments(call, plan, resultArgument, leftTemp) is not { } arguments)
                {
                    return null;
                }

                // <target method>(<arguments>);
                Statements.Add(
                    SyntaxFactory.ExpressionStatement(
                        SyntaxFactory.InvocationExpression(
                            spellCallee(call.Target),
                            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments))
                        )
                    )
                );
                return SyntaxFactory.Block(Statements.ToImmutable());
            }
            finally
            {
                Statements = outer;
            }
        }

        // <context>, <result>, <left temporary>, <right>: the arguments of the target of a && or || in parameter order;
        // null when an operand cannot be expanded
        private ImmutableArray<ArgumentSyntax>? CreateTargetArguments(in MacroCall call,
            ImmutableArray<MacroArgument> plan, ArgumentSyntax resultArgument, string leftTemp)
        {
            var arguments = ImmutableArray.CreateBuilder<ArgumentSyntax>(plan.Length);
            foreach (var planned in plan)
            {
                var argument = planned.Role switch
                {
                    MacroOperandRole.Context => CreateContextArgument(call, planned),
                    MacroOperandRole.Result => resultArgument,
                    MacroOperandRole.Left =>
                        CreateArgument(Temp(leftTemp), planned.Parameter, isVariable: true, conversion: null),
                    _ => CreateOperand(planned, null)
                };
                if (argument is null)
                {
                    return null;
                }

                arguments.Add(argument);
            }

            return arguments.ToImmutable();
        }

        // <type> <temp> = <operand>; the value of <operand> as the operator's operand type
        private string DeclareValue(ExpressionSyntax operand, ITypeSymbol? type)
        {
            var temp = NextTemp();
            Statements.Add(DeclareLocal(type, temp, Visit(operand)));
            return temp;
        }

        // <inner result type> <temp> = default; and the statements that compute the operator macro <inner> into it; the
        // temporary, or null when <inner> cannot be expanded
        private string? ComputeNested(OperatorMacro inner)
        {
            if (inner.ResultType is not { } innerType)
            {
                return null;
            }

            var temp = NextTemp();
            Statements.Add(DeclareLocal(innerType, temp, SyntaxFactory.LiteralExpression(
                SyntaxKind.DefaultLiteralExpression)));
            if (inner.Test != null)
            {
                return AddConditional(null, temp, inner) ? temp : null;
            }

            if (CreateCall(null, temp, inner) is not { } innerCall)
            {
                return null;
            }

            Statements.Add(SyntaxFactory.ExpressionStatement(innerCall));
            return temp;
        }

        // <target>(<context>, <result>, <operands>), after the statements that compute its inner operator macros and
        // the operands before them; the result is the temporary <resultTemp> when <result> is null
        public InvocationExpressionSyntax? CreateCall(ExpressionSyntax? result, string? resultTemp, OperatorMacro macro)
        {
            if (!TryPrepareCall(result, macro, site, semanticModel, out var call, out _))
            {
                return null;
            }

            // An inner operator macro moves a computation in front of the call, and an array element that receives the
            // result is checked after the operands
            var last = -1;
            ExpressionEffects[]? effects = null;
            if (!macro.Nested.IsDefaultOrEmpty)
            {
                effects = GetOperandEffects(call, macro, site, semanticModel);
                last = LastSequencedOperand(call, effects, semanticModel);
            }
            else if (result?.UnwrapValueWrappers() is ElementAccessExpressionSyntax)
            {
                effects = GetOperandEffects(call, macro, site, semanticModel);
                last = LastOperandBeforeStoreCheck(call, effects, semanticModel) >= 0
                    ? LastSequencedOperand(call, effects, semanticModel)
                    : -1;
            }

            var plan = PlanArguments(call, macro, effects, last, semanticModel);
            var arguments = ImmutableArray.CreateBuilder<ArgumentSyntax>(plan.Length);
            foreach (var planned in plan)
            {
                var argument = planned.Kind == MacroArgumentKind.Context
                    ? CreateContextArgument(call, planned)
                    : CreateOperand(planned, resultTemp);
                if (argument is null)
                {
                    return null;
                }

                arguments.Add(argument);
            }

            return SyntaxFactory.InvocationExpression(
                spellCallee(call.Target),
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments.ToImmutable()))
            );
        }

        // The argument of one operand of the plan, as GpuOperatorMacroTranspiler.DeclareOperandTemps and AppendOperand
        // write it: the temporary <resultTemp> of the inner operator macro that this call computes, the temporary of
        // an inner operator macro computed first, the operand evaluated into a temporary now (it spills), or the
        // operand in place
        private ArgumentSyntax? CreateOperand(in MacroArgument argument, string? resultTemp)
        {
            var parameter = argument.Parameter;
            switch (argument)
            {
                case { Kind: MacroArgumentKind.NestedOperand, Nested.Inner: var inner }:
                    return ComputeNested(inner) is { } temp
                        ? CreateArgument(Temp(temp), parameter, isVariable: true, conversion: null)
                        : null;
                case { Role: MacroOperandRole.Result, Spills: true, Operand: { } target }
                    when StoresResult(parameter) && TryDeclareElementTarget(target) is { } element:
                    return CreateArgument(element, parameter, isVariable: true, conversion: null);
                case { Operand: { } operand }:
                    var reference = IsPassedByReference(parameter) &&
                                    (parameter.RefKind is RefKind.Ref or RefKind.Out ||
                                     argument.OperandType.IsEqualTo(parameter.Type))
                        ? TryCreateReference(operand)
                        : null;
                    var expression = reference ?? Visit(operand);
                    return argument.Spills
                        ? Spill(expression, argument, isVariable: reference is not null)
                        : CreateArgument(expression, parameter, isVariable: reference is not null,
                            argument.ConversionType);
                default:
                    // The temporary of the inner operator macro that this call computes, passed to its ref or out
                    // result
                    return CreateArgument(Temp(resultTemp), parameter, isVariable: true, conversion: null);
            }
        }

        // The element of an array that receives the result through ref or out (StoresResult), when the result is
        // evaluated first: C# checks the element when it stores the value, after the operands, so its array and its
        // index are evaluated now and the element is named only in the call, as GpuOperatorMacroTranspiler.DeclareTarget
        // writes it:
        // <array type> <t0> = <array>; int <t1> = <index>;   and the argument   ref <t0>[<t1>]
        // null for any other target, and for an index of another type, whose conversion C# makes when it evaluates it
        private ExpressionSyntax? TryDeclareElementTarget(ExpressionSyntax result)
        {
            if (result.UnwrapValueWrappers() is not ElementAccessExpressionSyntax element ||
                !ArrayNullCheck.IsArrayElement(element, semanticModel) ||
                element.ArgumentList.Arguments[0].Expression is not { } index ||
                semanticModel.GetTypeSymbol(index) is not { SpecialType: SpecialType.System_Int32 } indexType)
            {
                return null;
            }

            // checked(a[k + 1]) evaluates the array and the index in the context the target wrote
            var arrayTemp = NextTemp();
            Statements.Add(DeclareLocal(semanticModel.GetTypeSymbol(element.Expression), arrayTemp,
                KeepOverflowContext(result, Visit(element.Expression))));
            var indexTemp = NextTemp();
            Statements.Add(DeclareLocal(indexType, indexTemp, KeepOverflowContext(result, Visit(index))));
            return SyntaxFactory.ElementAccessExpression(
                Temp(arrayTemp),
                SyntaxFactory.BracketedArgumentList(SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Argument(Temp(indexTemp))
                ))
            );
        }

        // The operand evaluated into a temporary now, in the C# order, as the C++ emitter does (EvaluationOrder.DeclareTemp:
        // auto&& for a parameter passed by reference):
        // ref <type> <temp> = ref <operand>;            a ref or out result, which the call writes through
        // ref readonly <type> <temp> = ref <operand>;   storage passed to an 'in' or 'ref readonly' parameter: the call
        //                                               reads the storage itself, as in C++
        // <type> <temp> = <operand>;                    any other value
        private ArgumentSyntax Spill(ExpressionSyntax operand, in MacroArgument argument, bool isVariable)
        {
            var type = argument.OperandType;
            var parameter = argument.Parameter;
            var temp = NextTemp();
            var reference = type is null ? RefKind.None : parameter.RefKind switch
            {
                RefKind.Ref or RefKind.Out => RefKind.Ref,
                RefKind.In or RefKind.RefReadOnlyParameter when isVariable => RefKind.RefReadOnly,
                _ => RefKind.None
            };
            Statements.Add(DeclareLocal(type, temp,
                reference == RefKind.None ? operand : SyntaxFactory.RefExpression(operand), reference));
            return CreateArgument(Temp(temp), parameter, isVariable: reference != RefKind.None,
                argument.ConversionType);
        }

        // ref <argument> / out <argument>, in <argument> for storage, or the value cast to <conversion>, the parameter
        // type when the value's type is another one (MacroArgument.ConversionType)
        private static ArgumentSyntax CreateArgument(ExpressionSyntax expression, IParameterSymbol parameter,
            bool isVariable, ITypeSymbol? conversion)
        {
            if (parameter.RefKind is RefKind.Ref or RefKind.Out || (isVariable && IsPassedByReference(parameter)))
            {
                return WithModifier(expression, parameter.RefKind);
            }

            if (conversion is null)
            {
                return SyntaxFactory.Argument(expression);
            }

            // (<parameter type>)<expression>, with the expression in parentheses unless it is a primary expression
            return SyntaxFactory.Argument(
                SyntaxFactory.CastExpression(
                    conversion.ToCsharpTypeSyntax(),
                    IsPrimary(expression) ? expression : SyntaxFactory.ParenthesizedExpression(expression)
                )
            );
        }

        private static bool IsPrimary(ExpressionSyntax expression) =>
            expression is SimpleNameSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax
                or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or InvocationExpressionSyntax
                or ParenthesizedExpressionSyntax or ThisExpressionSyntax ||
            expression.IsKind(SyntaxKind.NumericLiteralExpression);

        // The context variable, as the body spells it: a local that a state machine keeps in its context is read through
        // the context there (OperatorMacroContext.FindLoweredReference finds a reference of the lowered body); otherwise,
        // in the user's own tree, its name
        private ArgumentSyntax CreateContextArgument(in MacroCall call, in MacroArgument argument)
        {
            var variable = call.ContextVariable ??
                           throw new InvalidOperationException("A context argument has a variable.");
            var parameter = argument.Parameter;
            ExpressionSyntax reference = FindLoweredReference(site, variable, semanticModel) is { } lowered
                ? Visit(lowered)
                : SyntaxFactory.IdentifierName(SyntaxFactory.Identifier(variable.Name.ToCSharpIdentifier()));
            return WithModifier(reference, parameter.RefKind);
        }

        // The storage that <operand> names, spelled for a by-reference argument, or null when it names none (a value): a C#
        // variable (OperationExtensions.IsVariable), and an auto-property of storage (its backing field, which the device
        // uses for it) or a field of one
        private ExpressionSyntax? TryCreateReference(ExpressionSyntax operand)
        {
            // (x), x!, checked(x) and unchecked(x) have no operation of their own and are the variable x
            var storage = operand.UnwrapValueWrappers();
            var operation = semanticModel.GetSafeOperation(storage);
            if (operation.IsVariable())
            {
                return KeepOverflowContext(operand, VisitStorage(storage));
            }

            switch (operation)
            {
                case IFieldReferenceOperation { Field: { IsConst: false } field }
                    when storage is MemberAccessExpressionSyntax access:
                    // <receiver storage>.<field>
                    return TryCreateReceiver(access) is { } receiverReference
                        ? KeepOverflowContext(operand, SyntaxFactory.MemberAccessExpression(
                            SyntaxKind.SimpleMemberAccessExpression,
                            receiverReference,
                            SyntaxFactory.IdentifierName(field.Name.ToCSharpIdentifier())
                        ))
                        : null;
                case IPropertyReferenceOperation { Property: var property, Instance.Type.IsValueType: true }
                    when StructAbiMembers.IsAutoProperty(property):
                    // <accessor>(in <receiver storage>), of 'this' when the property is named alone
                    return (storage is MemberAccessExpressionSyntax propertyAccess
                        ? TryCreateReceiver(propertyAccess)
                        : SyntaxFactory.ThisExpression()) is { } structReference
                        ? KeepOverflowContext(operand, accessors.SpellBackingField(property, structReference))
                        : null;
                default:
                    return null;
            }
        }

        // The reference wrapped again in the checked(...) and unchecked(...) that the operand wrote around its storage,
        // outermost first: they are no operation of their own, but they set the overflow context of the arithmetic
        // inside (an index such as checked(a[k + 1])), which managed C# keeps only through this syntax. C# accepts
        // ref checked(a[i]): checked(x) is classified as x (C# 12.8.20). Parentheses and ! change nothing and are dropped
        private static ExpressionSyntax KeepOverflowContext(ExpressionSyntax operand, ExpressionSyntax reference) =>
            operand.UnwrapParenthesesAndNullForgiving() is CheckedExpressionSyntax wrapper
                ? SyntaxFactory.CheckedExpression(wrapper.Kind(),
                    KeepOverflowContext(wrapper.Expression, reference))
                : reference;

        // The storage of the struct whose member <access> names: *<pointer> of <pointer>->, 'this',
        // or the storage that the receiver names (TryCreateReference)
        private ExpressionSyntax? TryCreateReceiver(MemberAccessExpressionSyntax access)
        {
            var receiver = access.Expression;
            if (access.IsKind(SyntaxKind.PointerMemberAccessExpression))
            {
                // (*<pointer>)
                return SyntaxFactory.ParenthesizedExpression(
                    SyntaxFactory.PrefixUnaryExpression(
                        SyntaxKind.PointerIndirectionExpression,
                        SyntaxFactory.ParenthesizedExpression(Visit(receiver))
                    )
                );
            }

            return semanticModel.GetSafeOperation(receiver.UnwrapValueWrappers()) switch
            {
                IInstanceReferenceOperation { Type.IsValueType: true } => SyntaxFactory.ThisExpression(),
                _ => TryCreateReference(receiver)
            };
        }

        // The operand passed by reference, which the function that uses it reports (ManagedExecutionRewriter.VisitAsReference)
        private ExpressionSyntax VisitStorage(ExpressionSyntax node) =>
            ManagedExecutionRewriter.ParenthesizeConditional(
                ((visitor as ManagedExecutionRewriter)?.VisitAsReference(node) as ExpressionSyntax ?? Visit(node))
                .WithoutTrivia());

        private ExpressionSyntax Visit(ExpressionSyntax node) =>
            (visitor.Visit(node) as ExpressionSyntax ?? node).WithoutTrivia();

        private string NextTemp() => CuriusInternalNames.ManagedVersion.MacroTempPrefix +
                                     _nextTemp++.ToString(CultureInfo.InvariantCulture);

        private static IdentifierNameSyntax Temp(string? name) =>
            SyntaxFactory.IdentifierName(name ?? throw new InvalidOperationException(
                "An operator macro without a result operand is not an inner operator macro."));

        // [ref [readonly]] <type> <name> = <value>;   (var when the type is not known)
        private static LocalDeclarationStatementSyntax DeclareLocal(ITypeSymbol? type, string name,
            ExpressionSyntax value, RefKind reference = RefKind.None)
        {
            TypeSyntax typeSyntax = type is null ? SyntaxFactory.IdentifierName("var") : type.ToCsharpTypeSyntax();
            typeSyntax = reference switch
            {
                // ref <type>
                RefKind.Ref => SyntaxFactory.RefType(typeSyntax),
                // ref readonly <type>
                RefKind.RefReadOnly => SyntaxFactory.RefType(
                    SyntaxFactory.Token(SyntaxKind.RefKeyword),
                    SyntaxFactory.Token(SyntaxKind.ReadOnlyKeyword),
                    typeSyntax
                ),
                _ => typeSyntax
            };

            var declarator = SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(name))
                .WithInitializer(SyntaxFactory.EqualsValueClause(value));
            return SyntaxFactory.LocalDeclarationStatement(
                SyntaxFactory.VariableDeclaration(typeSyntax, SyntaxFactory.SingletonSeparatedList(declarator))
            );
        }
    }
}
