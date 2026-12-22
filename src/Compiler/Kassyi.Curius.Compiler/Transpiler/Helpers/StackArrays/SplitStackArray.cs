namespace Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;

using ResumeLocals = Kassyi.Curius.Compiler.Transpiler.Helpers.ResumeLocals.ResumeLocals;

/// <summary>A stack array local written as its storage and, where C# evaluates its initializer, the statement that fills it.</summary>
internal readonly struct SplitStackArray(ITypeSymbol elementType, ITypeSymbol localType, int length, SyntaxNode? elements,
    bool zeroed)
{
    private bool IsPointer => localType is IPointerTypeSymbol;

    public static bool TryCreate(VariableDeclaratorSyntax variable, SemanticModel model, out SplitStackArray array)
    {
        array = default;
        if (variable is not { Initializer.Value: { } value, Parent.Parent: LocalDeclarationStatementSyntax { UsingKeyword.RawKind: (int)SyntaxKind.None } } ||
            model.GetDeclaredSymbol<ILocalSymbol>(variable) is not { IsRef: false, IsConst: false } local)
        {
            return false;
        }

        if (local.Type is IPointerTypeSymbol pointer)
        {
            if (!ResumeLocals.ContainsStackAlloc(value) ||
                !ResumeLocals.TryGetStackAllocLength(value, model, out var pointerLength, out _))
            {
                return false;
            }

            InitializationSyntaxExtractor.TryGetArrayInitialization(value, out _, out _, out var pointerElements);
            array = new SplitStackArray(pointer.PointedAtType, pointer, pointerLength, pointerElements, model.AreLocalsZeroedAt(value));
            return true;
        }

        if (!InitializationSyntaxExtractor.TryGetArrayElementType(local.Type, out var elementType, out _) ||
            elementType is null ||
            GpuCodeConstraints.GetStackArrayShapeProblem(value, local.Type, model) is not null ||
            !InitializationSyntaxExtractor.TryGetArrayInitialization(value, out var count, out var size, out var elements))
        {
            return false;
        }

        // A spread element has no length the syntax gives: the ordinary path reports it
        if (elements is CollectionExpressionSyntax collection &&
            collection.Elements
                .AsStackEnumerable()
                .Any(static e => e is not ExpressionElementSyntax))
        {
            return false;
        }

        int length;
        if (count is { } c)
        {
            length = c;
        }
        else if (size != null && StackArrayLocals.TryGetConstantSize(size, model, out var constant))
        {
            length = constant;
        }
        else
        {
            return false;
        }

        array = new SplitStackArray(elementType, local.Type, length, elements,
            value is not StackAllocArrayCreationExpressionSyntax || model.AreLocalsZeroedAt(value));
        return true;
    }

    // <element> <name>[<length>]  |  <element> __curius_stack_<name>[<length>]; <element>* <name>
    public void WriteStorage(VariableDeclaratorSyntax variable, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var name = Name(variable, ref context);
        if (IsPointer || length == 0)
        {
            if (length > 0)
            {
                context.Emitter.Dialect.AppendType(ref context, elementType);
                writer.AppendLine($" {ResumeLocals.StackStorageName(name)}[{length}];");
            }

            context.Emitter.Dialect.AppendType(ref context, localType);
            writer.Append($" {name}");
            return;
        }

        context.Emitter.Dialect.AppendType(ref context, elementType);
        writer.Append($" {name}[{length}]");
    }

    // memset(<storage>,0,sizeof(<storage>))  |  <storage>[0]=<e0>,<storage>[1]=<e1>  and  <name>=<storage> for a pointer
    public void WriteFill(VariableDeclaratorSyntax variable, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var name = Name(variable, ref context);
        if (length == 0)
        {
            writer.Append($"{name}={{}}");
            return;
        }

        var storage = IsPointer ? ResumeLocals.StackStorageName(name) : name;
        var any = false;
        if (elements is InitializerExpressionSyntax initializer)
        {
            for (var i = 0; i < initializer.Expressions.Count; i++)
            {
                WriteElement(storage, i, initializer.Expressions[i], ref context);
            }

            any = true;
        }
        else if (elements is CollectionExpressionSyntax collection)
        {
            for (var i = 0; i < collection.Elements.Count; i++)
            {
                WriteElement(storage, i, ((ExpressionElementSyntax)collection.Elements[i]).Expression, ref context);
            }

            any = true;
        }
        else if (zeroed)
        {
            writer.Append($"memset({storage},0,sizeof({storage}))");
            any = true;
        }

        if (IsPointer)
        {
            writer.AppendIf(any, ",");
            writer.Append($"{name}={storage}");
        }
    }

    private static void WriteElement(string storage, int index, ExpressionSyntax element, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendIf(index > 0, ",");
        context.Emitter.Writer.Append($"{storage}[{index}]=");
        context.Visitor.Visit(element);
    }

    private static string Name(VariableDeclaratorSyntax variable, ref TranspileContext context) =>
        CppNameResolver.Resolve(variable, context.Query.SemanticModel, context.Emitter.Dialect).ToString();
}
