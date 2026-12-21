// The spellings of each step of an array field path: each a member chain (Items; Rest, Item1)
using FieldSteps = System.Collections.Immutable.ImmutableArray<
    System.Collections.Immutable.ImmutableArray<System.Collections.Immutable.ImmutableArray<string>>>;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// How a kernel takes a <c>ref</c> or <c>out</c> parameter of an array-like type (<c>T[]</c>, a span, a memory, a
/// segment, an <c>ImmutableArray&lt;T&gt;</c>, or a <c>Nullable</c> of one): a <c>ref</c> parameter that the kernel
/// never assigns, and through which it cannot see an assignment to another parameter, is passed as a value, as a
/// parameter without <c>ref</c> is; an <c>out</c> parameter, or a <c>ref</c> one that the kernel may assign or that may
/// be the caller's variable of another assigned parameter, is passed as the address of a slot that the launcher reads
/// back and resolves to one of the launch's arrays, as C# would have assigned it.
/// </summary>
/// <remarks>
/// The device signature, the launchers of both dialects and the parameter space check read this one decision, so they
/// cannot disagree on whether the kernel takes a value or a pointer. It reads only the syntax of the kernel's
/// declaration, by name, so that every caller (with or without a compilation, before or after lowering) gets the same
/// answer. A lambda or local function whose own parameter has the name hides the kernel's parameter in its body; a local
/// of the same name declared in one still counts as the parameter, which only passes a value that is never assigned
/// through a slot as well.
/// </remarks>
internal static class ArrayReferenceParameters
{
    // The path of an array field in a struct of type Root, each step under the spellings FieldSpellings gives it
    private readonly record struct FieldPath(ITypeSymbol Root, FieldSteps Steps)
    {
        public bool IsDefault => Steps.IsDefault;
    }

    /// <summary>
    /// Whether <paramref name="parameter"/> is an array-like <c>ref</c> or <c>out</c> parameter of a kernel that goes
    /// through a slot: an <c>out</c> parameter; a <c>ref</c> one that the kernel's body writes (an assignment, also in a
    /// deconstruction, a <c>ref</c> or <c>out</c> argument, or a <c>ref</c> taken of it, in lambdas and local functions
    /// as well); or a <c>ref</c> one beside such a parameter of the same type, for which the caller may pass the same
    /// variable.
    /// </summary>
    public static bool IsWritten(IParameterSymbol parameter) =>
        IsKernelArrayReference(parameter) &&
        (parameter.RefKind == RefKind.Out || BodyWrites(parameter) || MaySeeAnotherAssignment(parameter) ||
         MayBeStructField(parameter));

    /// <summary>
    /// Whether <paramref name="parameter"/> is an array-like <c>ref</c> parameter of a kernel that the device takes as a
    /// value: the kernel never assigns it, and no assigned parameter may be the same variable.
    /// </summary>
    public static bool IsPassedByValue(IParameterSymbol parameter) =>
        IsKernelArrayReference(parameter) && parameter.RefKind == RefKind.Ref && !BodyWrites(parameter) &&
        !MaySeeAnotherAssignment(parameter) && !MayBeStructField(parameter);

    /// <summary>
    /// The fields of the <c>ref</c>, <c>in</c> and <c>ref readonly</c> struct parameters of the kernel that the caller
    /// may pass for <paramref name="parameter"/>, a <c>ref</c> or <c>out</c> <c>T[]</c> parameter
    /// (<c>Launch(ref s, ref s.Items)</c>, <c>Launch(in s, ref s.Items)</c>, <c>Launch(ref s, out s.Items)</c>): each
    /// struct parameter's ordinal and the field (<see cref="ArrayFieldPaths"/>). A field of an <c>out</c> struct parameter
    /// is not matched yet (the launcher clears the struct before the launch, so the field passed as the array is cleared
    /// too); a by-value struct is a copy.
    /// </summary>
    public static ImmutableArray<(int Ordinal, ArrayFieldPath Field)> GetStructFieldPaths(IParameterSymbol parameter)
    {
        if (parameter is not
            {
                RefKind: RefKind.Ref or RefKind.Out, Type: IArrayTypeSymbol, ContainingSymbol: IMethodSymbol method
            } ||
            !method.HasAttribute(KnownAttributes.GpuKernel))
        {
            return [];
        }

        var fields = ImmutableArray.CreateBuilder<(int Ordinal, ArrayFieldPath Field)>();
        foreach (var other in method.Parameters)
        {
            if (other.RefKind is not (RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter) ||
                other.Ordinal == parameter.Ordinal)
            {
                continue;
            }

            // A field the kernel never writes shows the parameter's own value, so only one the body may write (the
            // field, a struct field on its path, the struct, a ref to one of them, or a method of one of them) needs
            // the field as the parameter's slot; a parameter that may see another parameter's assignment keeps it too,
            // since that parameter may be the field as well
            var readOnly = parameter.RefKind == RefKind.Ref && !BodyWrites(parameter) &&
                !MaySeeAnotherAssignment(parameter);
            foreach (var path in ArrayFieldPaths.Find(other.Type, parameter.Type, method.ContainingAssembly))
            {
                if (!readOnly || BodyWritesIntoAnySpelling(other, path.Path))
                {
                    fields.Add((other.Ordinal, path));
                }
            }
        }

        return fields.ToImmutable();
    }

    // [WHY] C# lets a caller pass a field of a ref, in or ref readonly struct argument for a ref array parameter beside it, and an assignment
    // through either is then what the other reads; only a slot that is the field in the struct's own copy shows it
    private static bool MayBeStructField(IParameterSymbol parameter) => GetStructFieldPaths(parameter).Length > 0;

    private static bool IsKernelArrayReference(IParameterSymbol parameter) =>
        parameter is { RefKind: RefKind.Ref or RefKind.Out, ContainingSymbol: IMethodSymbol method } &&
        method.HasAttribute(KnownAttributes.GpuKernel) &&
        (parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type).IsArrayLikeType();

    // [WHY] C# lets a caller pass one variable for two ref / out parameters of one type, and an assignment through one
    // is then what the other reads; only a slot shared by both (the launchers compare the two references) shows it, so
    // a parameter that may see such an assignment goes through a slot even when the kernel only reads it
    private static bool MaySeeAnotherAssignment(IParameterSymbol parameter) =>
        parameter.RefKind == RefKind.Ref && parameter.ContainingSymbol is IMethodSymbol method &&
        method.Parameters
            .AsStackEnumerable()
            .Any(parameter, static (other, p) => other.Ordinal != p.Ordinal &&
                other.RefKind is RefKind.Ref or RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(other.Type, p.Type) &&
                (other.RefKind == RefKind.Out || BodyWrites(other)));

    // [WHY] The syntax of a partial method's defining part has no body, and callers hold either part: the attribute may
    // be on both, and the members of a type are the defining parts
    private static IParameterSymbol InBody(IParameterSymbol parameter) =>
        parameter.ContainingSymbol is IMethodSymbol { PartialImplementationPart: { } implementation }
            ? implementation.Parameters[parameter.Ordinal]
            : parameter;

    // A kernel without syntax (from metadata) is never transpiled; it counts as written, the form that is always correct
    private static bool BodyWrites(IParameterSymbol parameter)
    {
        parameter = InBody(parameter);
        if (parameter.ContainingSymbol is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        return method.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(parameter.Name, static (reference, name) => ContainsWrite(reference.GetSyntax(), name));
    }

    // Whether a node below node writes the name, outside the lambdas and local functions whose own parameter hides it;
    // with a field path, a write to a member of it on that path (name.Inner or name.Inner.Items for Inner.Items) counts
    // as well
    private static bool ContainsWrite(SyntaxNode node, string name, FieldPath path = default)
    {
        foreach (var child in node.ChildNodes())
        {
            if (!DeclaresParameter(child, name) &&
                (WritesName(child, name, path) || ContainsWrite(child, name, path)))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the kernel's body writes struct parameter structParameter, or one of its fields on the path of the array
    // field (ArrayFieldPaths): a write to another field (s.Count++) leaves the array field as it was
    private static bool BodyWritesInto(IParameterSymbol structParameter, FieldPath path)
    {
        structParameter = InBody(structParameter);
        if (structParameter.ContainingSymbol is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        return method.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any((structParameter.Name, path),
                static (reference, state) => ContainsWrite(reference.GetSyntax(), state.Name, state.path));
    }

    private static IFieldSymbol? FindField(ITypeSymbol? type, string name)
    {
        if (type is null)
        {
            return null;
        }

        foreach (var member in type.GetMembers(name))
        {
            if (member is IFieldSymbol field)
            {
                return field;
            }
        }

        return null;
    }

    // Whether the body writes into the field at path under any of its spellings (FieldSpellings)
    private static bool BodyWritesIntoAnySpelling(IParameterSymbol structParameter, string path) =>
        BodyWritesInto(structParameter,
            new FieldPath(structParameter.Type, FieldSpellings(structParameter.Type, path)));

    // The member chains that each step of the field at path (ArrayFieldPaths, which spells a tuple element by its
    // ValueTuple field, Item1) may take in source: a tuple element may also be named by the name its tuple type gives
    // it, s.Items for Item1 of (int[] Items, int Count), and the body reads by syntax, so each step takes any of its
    // spellings on its own (IsOnPath matches a member chain step by step, which never lists the mixes). An element past
    // the seventh is one step that ArrayFieldPaths spells through Rest (Rest.Item1 for the eighth) and source may also
    // spell from any tuple on the way (s.Item8 or s.Eighth, s.Rest.Item1; s.Rest.Item9 for Rest.Rest.Item2)
    private static FieldSteps FieldSpellings(ITypeSymbol structType, string path)
    {
        var segments = SplitPath(path);
        var steps = ImmutableArray.CreateBuilder<ImmutableArray<ImmutableArray<string>>>();
        // At most one level per segment: the tuple that holds the element, then one per Rest below it
        var levels = new ITypeSymbol?[segments.Length];
        ITypeSymbol? type = structType;
        var index = 0;
        while (index < segments.Length)
        {
            // The tuples on the way to an element past the seventh: the one that holds it, then each Rest below it
            var levelCount = 1;
            levels[0] = type;
            while (index + levelCount < segments.Length && segments[index + levelCount - 1] == "Rest" &&
                   type is INamedTypeSymbol { IsTupleType: true })
            {
                type = FindField(type, "Rest")?.Type;
                levels[levelCount++] = type;
            }

            var rests = levelCount - 1;
            var segment = segments[index + rests];
            var name = segment.TrimStart('@');
            var spellings = ImmutableArray.CreateBuilder<ImmutableArray<string>>();
            spellings.Add(Spelling(rests, segment));
            if (TupleFieldPosition(name) is { } position)
            {
                for (var level = 0; level <= rests; level++)
                {
                    // The element is the (position + 7 * (rests - level))th of the tuple at this level
                    var element = position + 7 * (rests - level);
                    AddSpelling(spellings, level, $"Item{element}");
                    if (levels[level] is INamedTypeSymbol { IsTupleType: true } tuple &&
                        element <= tuple.TupleElements.Length)
                    {
                        AddSpelling(spellings, level, tuple.TupleElements[element - 1].Name.ToCSharpIdentifier());
                    }
                }
            }

            steps.Add(spellings.ToImmutable());
            type = FindField(type, name)?.Type;
            index += rests + 1;
        }

        return steps.ToImmutable();
    }

    // The member names of a dotted path (Inner.Items), one string per name
    private static string[] SplitPath(string path)
    {
        var count = 1;
        foreach (var c in path)
        {
            if (c == '.')
            {
                count++;
            }
        }

        var segments = new string[count];
        var rest = path.AsSpan();
        for (var i = 0; i < count; i++)
        {
            var dot = rest.IndexOf('.');
            segments[i] = (dot < 0 ? rest : rest[..dot]).ToString();
            rest = dot < 0 ? ReadOnlySpan<char>.Empty : rest[(dot + 1)..];
        }

        return segments;
    }

    // Rest repeated rests times, then name: the member chain that names an element from the tuple rests levels up
    private static ImmutableArray<string> Spelling(int rests, string name)
    {
        var segments = ImmutableArray.CreateBuilder<string>(rests + 1);
        for (var i = 0; i < rests; i++)
        {
            segments.Add("Rest");
        }

        segments.Add(name);
        return segments.MoveToImmutable();
    }

    private static void AddSpelling(ImmutableArray<ImmutableArray<string>>.Builder spellings, int rests, string name)
    {
        foreach (var other in spellings)
        {
            if (other.Length == rests + 1 && other[rests] == name)
            {
                return;
            }
        }

        spellings.Add(Spelling(rests, name));
    }

    // The position of a ValueTuple field Item1 to Item7 (null for any other name)
    private static int? TupleFieldPosition(string name) =>
        name is ['I', 't', 'e', 'm', >= '1' and <= '7'] ? name[4] - '0' : null;

    private static bool DeclaresParameter(SyntaxNode node, string name) => node switch
    {
        LocalFunctionStatementSyntax function => HasParameter(function.ParameterList, name),
        ParenthesizedLambdaExpressionSyntax lambda => HasParameter(lambda.ParameterList, name),
        SimpleLambdaExpressionSyntax lambda => lambda.Parameter.Identifier.ValueText == name,
        AnonymousMethodExpressionSyntax { ParameterList: { } parameters } => HasParameter(parameters, name),
        _ => false
    };

    private static bool HasParameter(ParameterListSyntax parameters, string name) =>
        parameters.Parameters
            .AsStackEnumerable()
            .Any(name, static (parameter, n) => parameter.Identifier.ValueText == n);

    private static bool WritesName(SyntaxNode node, string name, FieldPath path = default) => node switch
    {
        // (a, b) = name may call a Deconstruct method of the struct
        AssignmentExpressionSyntax assignment => TargetsName(assignment.Left, name, path) ||
            (!path.IsDefault && assignment.Left is TupleExpressionSyntax or DeclarationExpressionSyntax &&
                IsHolder(assignment.Right, name, path)),
        // A method of the struct or of a struct on the field's path may assign its fields; the syntax cannot tell, so
        // it counts
        InvocationExpressionSyntax
        {
            Expression: MemberAccessExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
            } method
        } when !path.IsDefault => TargetsName(method.Expression, name, path),
        ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
            TargetsName(argument.Expression, name, path),
        RefExpressionSyntax refExpression => TargetsName(refExpression.Expression, name, path),
        // A pointer to the variable writes it out of sight of the syntax (fixed (S* p = &s) p->Items = other)
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } address =>
            TargetsName(address.Operand, name, path),
        // An indexer and the GetEnumerator of a foreach run code of the struct as a method does
        ElementAccessExpressionSyntax element when !path.IsDefault => IsHolder(element.Expression, name, path),
        // So does a getter, read through a chain that is no target (TargetsName sees a target)
        MemberAccessExpressionSyntax
        {
            RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
        } member when !path.IsDefault => IsName(UnwrapMembers(member, members: true, out var chain), name) &&
            NamesMember(chain, path, written: false),
        ForEachVariableStatementSyntax forEach => TargetsName(forEach.Variable, name, path) ||
            (!path.IsDefault && IsHolder(forEach.Expression, name, path)),
        ForEachStatementSyntax forEach when !path.IsDefault => IsHolder(forEach.Expression, name, path),
        PrefixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
        } prefix => TargetsName(prefix.Operand, name, path),
        PostfixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
        } postfix => TargetsName(postfix.Operand, name, path),
        _ => false
    };

    // Whether target is the name, or a tuple that names it (a deconstruction assigns each of its elements); the
    // null-forgiving operator leaves a variable, which C# takes in a deconstruction, a ref / out argument and a ref.
    // With a field path, a member access chain on the name counts when it is the path or a struct field that holds it,
    // and when it names a property of the struct or of a struct on the path, whose setter may assign the field
    private static bool TargetsName(ExpressionSyntax target, string name, FieldPath path = default)
    {
        target = UnwrapMembers(target, !path.IsDefault, out var chain);
        if (target is TupleExpressionSyntax tuple)
        {
            return tuple.Arguments
                .AsStackEnumerable()
                .Any((name, path), static (argument, state) =>
                    TargetsName(argument.Expression, state.name, state.path));
        }

        return IsName(target, name) &&
            (path.IsDefault || IsOnPath(chain, path.Steps) || NamesMember(chain, path, written: true));
    }

    private static bool IsName(ExpressionSyntax expression, string name) =>
        expression is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == name;

    // The expression below the member accesses of name.Field, name.Inner.Field (through parentheses and ! at any link)
    // and their names, outermost last; without members, only the parentheses and ! are removed
    private static ExpressionSyntax UnwrapMembers(ExpressionSyntax target, bool members, out string[] chain)
    {
        // The walk runs twice when there are members: once to count them, then to write the names outermost last
        var result = WalkMembers(target, members, [], out var count);
        if (count == 0)
        {
            chain = [];
            return result;
        }

        chain = new string[count];
        return WalkMembers(target, members, chain, out _);
    }

    // One walk of UnwrapMembers: counts the member accesses and, when names has room for them, writes each name at the
    // place that puts the innermost first
    private static ExpressionSyntax WalkMembers(ExpressionSyntax target, bool members, string[] names, out int count)
    {
        target = target.UnwrapParentheses();
        count = 0;
        while (true)
        {
            if (members && target is MemberAccessExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
                } member)
            {
                if (names.Length > 0)
                {
                    names[names.Length - 1 - count] = member.Name.Identifier.ValueText.ToCSharpIdentifier();
                }

                count++;
                target = member.Expression.UnwrapParentheses();
            }
            else if (target is PostfixUnaryExpressionSyntax
                     {
                         RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                     } suppressed)
            {
                target = suppressed.Operand.UnwrapParentheses();
            }
            else
            {
                return target;
            }
        }
    }

    // Whether the member chain names a member that is no field, of the struct or of a struct on the path, and that may
    // assign a field of it (StructMemberWrites)
    private static bool NamesMember(string[] segments, FieldPath path, bool written)
    {
        if (segments.Length == 0)
        {
            return false;
        }

        var fields = StructMemberWrites.LeadingFields(path.Root, segments, out var holder, out var member);
        return fields < segments.Length && holder.TypeKind != TypeKind.Array &&
            (fields == 0 || IsOnPath(segments.AsSpan(0, fields).ToArray(), 0, path.Steps, 0)) &&
            (written ? StructMemberWrites.MayAssignOnWrite(member) : StructMemberWrites.MayAssignOnRead(member));
    }

    // Whether expression is the struct or a struct on the path, not the array at its end: an operation that runs a
    // member of it without naming one (an indexer, Deconstruct, GetEnumerator) may assign its fields
    private static bool IsHolder(ExpressionSyntax expression, string name, FieldPath path)
    {
        if (!IsName(UnwrapMembers(expression, members: true, out var segments), name))
        {
            return false;
        }

        if (segments.Length == 0)
        {
            return true;
        }

        return StructMemberWrites.LeadingFields(path.Root, segments, out var holder, out _) == segments.Length &&
            holder.TypeKind != TypeKind.Array && IsOnPath(segments, 0, path.Steps, 0);
    }

    // Whether the member chain (Inner) is empty, the field path (Inner.Items) or a struct field that holds it, each of its
    // steps under one of the spellings FieldSpellings gives that step of the path; a chain that ends inside a step's
    // spelling (s.Rest for Rest.Item1) is a struct that holds the field
    private static bool IsOnPath(string[] chain, FieldSteps path) =>
        chain.Length == 0 || IsOnPath(chain, 0, path, 0);

    // [WHY] No spelling of a step is a prefix of another (each is Rest repeated, then a name that is not Rest, which C#
    // disallows as a tuple element name), so at most one spelling goes on to the next step and the match is linear
    private static bool IsOnPath(string[] chain, int at, FieldSteps path, int step)
    {
        if (step == path.Length)
        {
            return false;
        }

        foreach (var spelling in path[step])
        {
            var matched = 0;
            while (matched < spelling.Length && at + matched < chain.Length && spelling[matched] == chain[at + matched])
            {
                matched++;
            }

            if (at + matched == chain.Length)
            {
                return true;
            }

            if (matched == spelling.Length)
            {
                return IsOnPath(chain, at + matched, path, step + 1);
            }
        }

        return false;
    }
}
