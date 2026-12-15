using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Diagnostics.Host;

/// <summary>
/// Reports the uses of a property or an indexer of a generic struct that declares <c>SharedMemory&lt;T&gt;</c> that
/// managed execution runs outside the type-key scope of their closed struct (CURI0128).
/// </summary>
/// <remarks>
/// [WHY] CUDA and the native CPU path emit such an accessor for each closed struct type, so its declarations are one
/// buffer per closed type. The managed path runs the one compiled accessor inside a type-key scope that it opens around
/// each use in a kernel or a device function body that it copies (<see cref="ManagedTypeKeyedMembers"/>, #543). The
/// other members of a struct run as the user wrote them, inside the scope of whatever called them: only an accessor or
/// a constructor of the same closed struct is in the right scope there. A use without <c>this.</c> in a copied device
/// function of the struct, and a deconstruction that writes members of two closed structs, have no scope either. The
/// warning stands only where the project builds the CPU paths: CUDA gives every use its own closed type's buffer.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class SharedMemoryTypeKeyScopeAnalyzer : DiagnosticAnalyzer
{
    private enum MemberKind
    {
        // A property or indexer accessor, or a constructor: it runs inside the scope of its own closed struct
        OwnScope,

        // A [GpuKernel] or [GpuDeviceFunction] method, whose body the managed path copies and scopes
        Copied,

        // Any other member, which runs as written inside the scope of its caller
        CallerScope
    }

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeStruct, SyntaxKind.StructDeclaration,
            SyntaxKind.RecordStructDeclaration);
        context.RegisterSyntaxNodeAction(AnalyzeDeconstruction, SyntaxKind.SimpleAssignmentExpression);
    }

    private static bool BuildsCpuPaths(SyntaxNodeAnalysisContext context) =>
        CpuBarrierModels.Read(context.Options.AnalyzerConfigOptionsProvider.GlobalOptions).BuildsCpuPaths;

    private static void AnalyzeStruct(SyntaxNodeAnalysisContext context)
    {
        var typeDecl = (TypeDeclarationSyntax)context.Node;
        var model = context.SemanticModel;
        if (model.GetDeclaredSymbol(typeDecl, context.CancellationToken) is not { } self || !BuildsCpuPaths(context))
        {
            return;
        }

        foreach (var member in typeDecl.Members)
        {
            if (member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            {
                continue;
            }

            var kind = Classify(member, model, context.CancellationToken);
            foreach (var node in member.DescendantNodes(static n => n is not AttributeListSyntax))
            {
                if (node is ExpressionSyntax use)
                {
                    AnalyzeUse(context, use, member, kind, self);
                }
            }
        }
    }

    private static void AnalyzeUse(SyntaxNodeAnalysisContext context, ExpressionSyntax use, MemberDeclarationSyntax member,
        MemberKind kind, INamedTypeSymbol self)
    {
        var model = context.SemanticModel;
        if (use is IdentifierNameSyntax identifier)
        {
            // The managed copy wraps a use with a receiver; a member named alone has none to wrap
            if (IsBareMemberUse(identifier) &&
                model.GetSymbol(identifier, context.CancellationToken) is IPropertySymbol property &&
                !IsAutoProperty(property) &&
                ManagedTypeKeyedMembers.GetScopeStruct(property, model.Compilation) is { } closedStruct &&
                !IsInOwnScope(kind, closedStruct, self))
            {
                Report(context, identifier, $"use of '{property.Name}'", closedStruct, kind == MemberKind.Copied
                    ? "a member named without 'this.' in a device function of the struct is not given a scope"
                    : GetCallerScopeReason(member, model, context.CancellationToken));
            }

            return;
        }

        // The copied bodies are scoped by the managed rewrite; a deconstruction of two closed structs has no scope
        // anywhere (AnalyzeDeconstruction)
        if (kind == MemberKind.Copied ||
            ManagedTypeKeyedMembers.FindScopeStruct(use, model) is not { } scopeStruct ||
            IsInOwnScope(kind, scopeStruct, self))
        {
            return;
        }

        string? label = null;
        if (use is AssignmentExpressionSyntax { Left: TupleExpressionSyntax })
        {
            label = "deconstruction";
        }
        else if (ManagedTypeKeyedMembers.GetAccessTarget(use) is { } target &&
                 model.GetSymbol(target, context.CancellationToken) is IPropertySymbol used &&
                 !IsAutoProperty(used))
        {
            label = $"use of '{used.Name}'";
        }

        if (label is not null)
        {
            Report(context, use, label, scopeStruct, GetCallerScopeReason(member, model, context.CancellationToken));
        }
    }

    // A deconstruction that writes members of two closed structs stays without a scope (ManagedTypeKeyedMembers)
    private static void AnalyzeDeconstruction(SyntaxNodeAnalysisContext context)
    {
        var assignment = (AssignmentExpressionSyntax)context.Node;
        if (assignment.Left is not TupleExpressionSyntax ||
            !ManagedTypeKeyedMembers.IsMixedDeconstruction(assignment, context.SemanticModel, out var first,
                out var other) ||
            !IsInDeviceBody(assignment, context.SemanticModel, context.CancellationToken) ||
            !BuildsCpuPaths(context))
        {
            return;
        }

        context.ReportDiagnostic(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope, assignment, "deconstruction",
            first.GetFullyQualifiedCsharpName(),
            $"it also writes a member of '{other.GetFullyQualifiedCsharpName()}', and one scope serves one closed type");
    }

    private static void Report(SyntaxNodeAnalysisContext context, ExpressionSyntax use, string label,
        INamedTypeSymbol closedStruct, string reason) =>
        context.ReportDiagnostic(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope, use, label,
            closedStruct.GetFullyQualifiedCsharpName(), reason);

    private static string GetCallerScopeReason(MemberDeclarationSyntax member, SemanticModel model,
        CancellationToken cancellationToken)
    {
        var name = GetMemberSymbol(member, model, cancellationToken)?.Name ?? "the member";
        return $"'{name}' runs as written there, inside the scope of whatever called it";
    }

    // Only an accessor or a constructor of the same closed struct runs inside its scope
    private static bool IsInOwnScope(MemberKind kind, INamedTypeSymbol closedStruct, INamedTypeSymbol self) =>
        kind == MemberKind.OwnScope && SymbolEqualityComparer.Default.Equals(closedStruct, self);

    private static MemberKind Classify(MemberDeclarationSyntax member, SemanticModel model,
        CancellationToken cancellationToken) =>
        member switch
        {
            BasePropertyDeclarationSyntax => MemberKind.OwnScope,
            ConstructorDeclarationSyntax constructor when !constructor.Modifiers.Any(SyntaxKind.StaticKeyword) =>
                MemberKind.OwnScope,
            // A field initializer runs in a constructor
            FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                              !field.Modifiers.Any(SyntaxKind.ConstKeyword) => MemberKind.OwnScope,
            MethodDeclarationSyntax method
                when model.GetDeclaredSymbol(method, cancellationToken) is { } symbol && IsCopied(symbol) =>
                MemberKind.Copied,
            _ => MemberKind.CallerScope
        };

    private static bool IsCopied(IMethodSymbol method) =>
        method.HasDeviceFunctionAttribute() || method.HasAttribute(KnownAttributes.GpuKernel);

    private static ISymbol? GetMemberSymbol(MemberDeclarationSyntax member, SemanticModel model,
        CancellationToken cancellationToken) =>
        member is BaseFieldDeclarationSyntax { Declaration.Variables: [var variable, ..] }
            ? model.GetDeclaredSymbol(variable, cancellationToken)
            : model.GetDeclaredSymbol(member, cancellationToken);

    // A name that stands for a member of the type around it: not the name after a dot, not a member initializer and
    // not an argument of nameof
    private static bool IsBareMemberUse(IdentifierNameSyntax identifier) =>
        identifier.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == identifier => false,
            MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax or QualifiedNameSyntax => false,
            AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment
                when assignment.Left == identifier => false,
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } => !IsNameof(invocation),
            _ => true
        };

    // An auto-property runs no code, so it reaches no declaration whichever scope it runs in
    private static bool IsAutoProperty(IPropertySymbol property)
    {
        foreach (var syntaxRef in property.OriginalDefinition.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax() is not PropertyDeclarationSyntax { ExpressionBody: null, AccessorList: { } accessors })
            {
                return false;
            }

            foreach (var accessor in accessors.Accessors)
            {
                if (accessor.Body is not null || accessor.ExpressionBody is not null)
                {
                    return false;
                }
            }
        }

        return property.OriginalDefinition.DeclaringSyntaxReferences.Length > 0;
    }

    private static bool IsNameof(InvocationExpressionSyntax invocation) =>
        invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" };

    // A kernel or a device function body that the managed path copies, or a member of a struct
    private static bool IsInDeviceBody(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case MethodDeclarationSyntax method
                    when model.GetDeclaredSymbol(method, cancellationToken) is { } symbol && IsCopied(symbol):
                    return true;
                case StructDeclarationSyntax:
                case RecordDeclarationSyntax record when record.IsKind(SyntaxKind.RecordStructDeclaration):
                    return true;
                case BaseTypeDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }
}
