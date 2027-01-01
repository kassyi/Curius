#nullable enable
using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Kassyi.Curius.Compiler;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared;

namespace Kassyi.Curius.Tests.Cpu.Transpiler.Managed;

[Category(TestCategory.Compiler)]
public class ManagedRoutingTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/ManagedVersionCases.cs")
    );

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsRoutedReference_DeviceFunctionWithAManagedVersion_IsTrue()
    {
        var method = GetMethod("Functions", "Direct");
        Assert.True(ManagedRouting.IsRoutedReference(method, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsRoutedReference_DeviceFunctionWithoutOne_IsFalse()
    {
        var method = GetMethod("Functions", "Plain");
        Assert.False(ManagedRouting.IsRoutedReference(method, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsRoutedReference_ReducedExtension_IsFalse()
    {
        var method = GetMethod("Functions", "CallsExtension");
        var model = s_compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);
        var invocation = method.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes()
            .OfType<InvocationExpressionSyntax>().First();
        var symbol = (IMethodSymbol?)model.GetSymbol(invocation) ??
            throw new InvalidOperationException("The call binds to no method.");

        Assert.NotNull(symbol.ReducedFrom);
        Assert.False(ManagedRouting.IsRoutedReference(symbol, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetBoundExtension_ReducedExtensionGroupWithAVersion_ReturnsTheDeclaredExtension()
    {
        var method = GetMethod("Functions", "PassesExtensionMethodGroup");
        var model = s_compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);
        var memberAccess = method.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .First(m => m.Name.Identifier.ValueText == "AddToIndex");
        var symbol = (IMethodSymbol?)model.GetSymbol(memberAccess) ??
            throw new InvalidOperationException("The member access binds to no method.");

        var expected = GetMethod("Extensions", "AddToIndex");
        var bound = ManagedRouting.GetBoundExtension(symbol, s_compilation);

        Assert.NotNull(bound);
        Assert.True(SymbolEqualityComparer.Default.Equals(expected, bound));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GetBoundExtension_NotReduced_ReturnsNull()
    {
        var method = GetMethod("Functions", "Direct");
        Assert.Null(ManagedRouting.GetBoundExtension(method, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetBoundExtension_ExtensionWithoutTheAttribute_ReturnsNull()
    {
        const string source = """
            namespace Test;
            public static class Extensions
            {
                public static void NonDeviceExt(this int[] x, int i) {}
            }
            public static class Caller
            {
                public static void Call(int[] x)
                {
                    System.Action<int> a = x.NonDeviceExt;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var caller = (compilation.GetTypeByMetadataName("Test.Caller") ??
            throw new InvalidOperationException("Test.Caller not found."))
            .GetMembers("Call").OfType<IMethodSymbol>().First();
        var model = compilation.GetSemanticModel(caller.DeclaringSyntaxReferences[0].SyntaxTree);
        var memberAccess = caller.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .First(m => m.Name.Identifier.ValueText == "NonDeviceExt");
        var symbol = (IMethodSymbol?)model.GetSymbol(memberAccess) ??
            throw new InvalidOperationException("The member access binds to no method.");

        Assert.NotNull(symbol.ReducedFrom);
        Assert.Null(ManagedRouting.GetBoundExtension(symbol, compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetRoutedExtensionCall_ReducedCallOfAFunctionWithAVersion_ReturnsTheExtension()
    {
        var method = GetMethod("Functions", "CallsExtension");
        var model = s_compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);
        var invocation = method.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes()
            .OfType<InvocationExpressionSyntax>().First();
        var symbol = (IMethodSymbol?)model.GetSymbol(invocation) ??
            throw new InvalidOperationException("The call binds to no method.");

        var expected = GetMethod("Extensions", "Doubled");
        var routed = ManagedRouting.GetRoutedExtensionCall(symbol, s_compilation);

        Assert.NotNull(routed);
        Assert.True(SymbolEqualityComparer.Default.Equals(expected, routed));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetMemberName_Routed_IsTheManagedVersionName()
    {
        var method = GetMethod("Functions", "Direct");
        var expectedRoutedName = GlobalCppNames.GetKernelDerivedName(
            CuriusInternalNames.ManagedVersion.MethodPrefix, method);

        Assert.Equal(expectedRoutedName, ManagedRouting.GetMemberName(method, routed: true));
        Assert.Equal("Direct", ManagedRouting.GetMemberName(method, routed: false));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetAccessorName_NotRouted_IsTheNameAsDeclared()
    {
        var method = GetMethod("Functions", "Plain");
        Assert.Equal("Plain", ManagedRouting.GetAccessorName(method, routed: false));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetBindTypeArguments_ReducedGroup_ListsReceiverParametersAndNoVoidReturn()
    {
        var method = GetMethod("Functions", "PassesExtensionMethodGroup");
        var model = s_compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);
        var memberAccess = method.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .First(m => m.Name.Identifier.ValueText == "AddToIndex");
        var symbol = (IMethodSymbol?)model.GetSymbol(memberAccess) ??
            throw new InvalidOperationException("The member access binds to no method.");
        var extension = symbol.ReducedFrom ??
            throw new InvalidOperationException("The method is not a reduced extension method.");

        var typeArguments = ManagedRouting.GetBindTypeArguments(symbol, extension);

        Assert.Equal(2, typeArguments.Length);
        Assert.True(typeArguments[0] is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Int32 });
        Assert.Equal(SpecialType.System_Int32, typeArguments[1].SpecialType);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetBindTypeArguments_GenericReducedGroup_UsesTheInferredReceiver()
    {
        var method = GetMethod("Functions", "PassesGenericExtensionMethodGroup");
        var model = s_compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);
        var memberAccess = method.DeclaringSyntaxReferences[0].GetSyntax().DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .First(m => m.Name.Identifier.ValueText == "AddGeneric");
        var symbol = (IMethodSymbol?)model.GetSymbol(memberAccess) ??
            throw new InvalidOperationException("The member access binds to no method.");
        var extension = symbol.ReducedFrom ??
            throw new InvalidOperationException("The method is not a reduced extension method.");

        var typeArguments = ManagedRouting.GetBindTypeArguments(symbol, extension);

        Assert.Equal(2, typeArguments.Length);
        Assert.True(typeArguments[0] is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Int32 });
        Assert.Equal(SpecialType.System_Int32, typeArguments[1].SpecialType);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void SpellCallee_ReceiverImplicitThisAndStatic_SpellsExpectedSyntax()
    {
        const string source = """
            using Kassyi.Curius.Core;

            namespace SpellCalleeCases;

            public partial struct S
            {
                [GpuDeviceFunction]
                public int Inst() => 1;

                [GpuDeviceFunction]
                public int InstGen<T>() => 2;

                [GpuDeviceFunction]
                public static int Stat() => 3;
            }

            public static partial class C
            {
                public static int Seen;

                static C() => Seen = 1;

                [GpuDeviceFunction]
                public static int Stat() => 4;
            }

            public static partial class I
            {
                public static readonly int[] Values = new int[1];

                [GpuDeviceFunction]
                public static int Stat() => 5;
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var type = compilation.GetTypeByMetadataName("SpellCalleeCases.S")
            ?? throw new InvalidOperationException("SpellCalleeCases.S not found.");
        var inst = type.GetMembers("Inst").OfType<IMethodSymbol>().Single();
        var instGen = type.GetMembers("InstGen").OfType<IMethodSymbol>().Single();
        var stat = type.GetMembers("Stat").OfType<IMethodSymbol>().Single();
        var withConstructor = compilation.GetTypeByMetadataName("SpellCalleeCases.C")
            ?? throw new InvalidOperationException("SpellCalleeCases.C not found.");
        var constructorStat = withConstructor.GetMembers("Stat").OfType<IMethodSymbol>().Single();

        var withInitializer = compilation.GetTypeByMetadataName("SpellCalleeCases.I")
            ?? throw new InvalidOperationException("SpellCalleeCases.I not found.");
        var initializerStat = withInitializer.GetMembers("Stat").OfType<IMethodSymbol>().Single();

        const string prefix = CuriusInternalNames.ManagedVersion.MethodPrefix;
        var expectedInstName = GlobalCppNames.GetKernelDerivedName(prefix, inst);
        var expectedInstGenName = GlobalCppNames.GetKernelDerivedName(prefix, instGen);
        var expectedStatName = GlobalCppNames.GetKernelDerivedName(prefix, stat);
        var expectedConstructorStatName = GlobalCppNames.GetKernelDerivedName(prefix, constructorStat);

        var receiverExpr = SyntaxFactory.ParseExpression("s");
        var explicitReceiver = ManagedExecutionRewriter.SpellCallee(inst, null, prefix, type, receiverExpr);
        SyntaxAssert.Equivalent($"s.{expectedInstName}", explicitReceiver);

        var typeArgs = SyntaxFactory.TypeArgumentList(
            SyntaxFactory.SingletonSeparatedList<TypeSyntax>(
                SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.IntKeyword))));
        var pointerReceiver = ManagedExecutionRewriter.SpellCallee(
            instGen,
            typeArgs,
            prefix,
            type,
            SyntaxFactory.ParseExpression("p"),
            SyntaxKind.PointerMemberAccessExpression);
        SyntaxAssert.Equivalent($"p->{expectedInstGenName}<int>", pointerReceiver);

        var implicitThis = ManagedExecutionRewriter.SpellCallee(inst, null, prefix, type, receiver: null);
        SyntaxAssert.Equivalent(expectedInstName, implicitThis);

        // The copy of a static method of a type without static initialization is a member of the type
        var staticCallee = ManagedExecutionRewriter.SpellCallee(stat, null, prefix, type, receiver: receiverExpr);
        SyntaxAssert.Equivalent($"global::SpellCalleeCases.S.{expectedStatName}", staticCallee);

        // A type with static initializers only: the copy is a member of the holder, for the code of every type
        var expectedInitializerStatName = GlobalCppNames.GetKernelDerivedName(prefix, initializerStat);
        var expectedInitializerStat =
            $"global::SpellCalleeCases.I.__curius_holder_public.{expectedInitializerStatName}";
        SyntaxAssert.Equivalent(expectedInitializerStat,
            ManagedExecutionRewriter.SpellCallee(initializerStat, null, prefix, withInitializer, receiver: null));
        SyntaxAssert.Equivalent(expectedInitializerStat,
            ManagedExecutionRewriter.SpellCallee(initializerStat, null, prefix, type, receiver: null));

        // A type with a static constructor: its own code calls the copy in the holder, the code of another type calls
        // the forwarding method of the type, which starts the type's initialization as a call of the user's method does
        var constructorFromItself =
            ManagedExecutionRewriter.SpellCallee(constructorStat, null, prefix, withConstructor, receiver: null);
        SyntaxAssert.Equivalent($"global::SpellCalleeCases.C.__curius_holder_public.{expectedConstructorStatName}",
            constructorFromItself);
        var constructorFromOtherType =
            ManagedExecutionRewriter.SpellCallee(constructorStat, null, prefix, type, receiver: null);
        SyntaxAssert.Equivalent($"global::SpellCalleeCases.C.{expectedConstructorStatName}", constructorFromOtherType);
    }

    // A project reference in an IDE is a compilation: the library's types have declarations there, and the tables that
    // its generated code declares look like static initializers. The members that the library emitted decide
    [Theory]
    [InlineData("", true)]
    [InlineData("__curius_holder_public.", false)]
    [Scenario(TestScenario.Boundary)]
    public void SpellCallee_StaticFunctionOfAReferencedCompilation_NamesTheCopyWhereTheLibraryEmittedIt(
        string expectedHolder, bool isMemberOfTheType)
    {
        const string prefix = CuriusInternalNames.ManagedVersion.MethodPrefix;
        const string librarySource = """
            using Kassyi.Curius.Core;

            namespace ReferencedLibrary;

            public static partial class L
            {
                [GpuDeviceFunction]
                public static int Stat() => 4;
            }
            """;
        var userLibrary = RoslynTestUtility.CreateCompilation(librarySource);
        var name = GlobalCppNames.GetKernelDerivedName(prefix, GetStat(userLibrary));
        var copy = $"public static int {name}() => s_sites.Length; private static readonly int[] s_sites = new int[1];";
        var generated = isMemberOfTheType
            ? copy
            : $"public static partial class __curius_holder_public {{ {copy} }}";
        var library = userLibrary
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                $"namespace ReferencedLibrary; public static partial class L {{ {generated} }}",
                (CSharpParseOptions)userLibrary.SyntaxTrees[0].Options))
            .WithAssemblyName("ReferencedLibrary");
        var consumer = RoslynTestUtility.CreateCompilation("public static class Consumer { }")
            .AddReferences(library.ToMetadataReference());
        var within = consumer.GetTypeByMetadataName("Consumer")
            ?? throw new InvalidOperationException("Consumer not found.");
        var stat = GetStat(consumer);
        Assert.NotEmpty(stat.DeclaringSyntaxReferences);

        SyntaxAssert.Equivalent($"global::ReferencedLibrary.L.{expectedHolder}{name}",
            ManagedExecutionRewriter.SpellCallee(stat, null, prefix, within, receiver: null));

        static IMethodSymbol GetStat(Compilation compilation) =>
            compilation.GetTypeByMetadataName("ReferencedLibrary.L")?.GetMembers("Stat")
                .OfType<IMethodSymbol>().Single()
            ?? throw new InvalidOperationException("ReferencedLibrary.L.Stat not found.");
    }

    // Only a type that runs code to initialize itself has a holder: every other type keeps its copies as members
    [Theory]
    [InlineData("Constructor", true)]
    [InlineData("Field", true)]
    [InlineData("Property", true)]
    [InlineData("OtherDeclaration", true)]
    [InlineData("None", false)]
    [InlineData("WithoutInitializer", false)]
    [Scenario(TestScenario.HappyPath)]
    public void IsHeld_StaticFunction_IsTrueWhenItsTypeHasStaticInitialization(string type, bool expected)
    {
        const string source = """
            using Kassyi.Curius.Core;

            namespace InitializationCases;

            public static partial class Constructor
            {
                static Constructor() { }

                [GpuDeviceFunction]
                public static int Next(int x) => x + 1;
            }

            public static partial class Field
            {
                private static readonly int[] s_values = new int[1];

                [GpuDeviceFunction]
                public static int Next(int x) => x + 1;
            }

            public static partial class Property
            {
                public static int[] Values { get; } = new int[1];

                [GpuDeviceFunction]
                public static int Next(int x) => x + 1;
            }

            public static partial class OtherDeclaration
            {
                [GpuDeviceFunction]
                public static int Next(int x) => x + 1;
            }

            public static partial class OtherDeclaration
            {
                private static readonly int[] s_values = new int[1];
            }

            public static partial class None
            {
                [GpuDeviceFunction]
                public static int Next(int x) => x + 1;
            }

            public static partial class WithoutInitializer
            {
                public const int Count = 4;

                public static int Total;

                [GpuDeviceFunction]
                public static int Next(int x) => x + 1;
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var declaring = compilation.GetTypeByMetadataName("InitializationCases." + type)
            ?? throw new InvalidOperationException($"{type} not found.");
        var method = declaring.GetMembers("Next").OfType<IMethodSymbol>().Single();

        Assert.Equal(expected, ManagedHolder.IsHeld(method));
    }

    // A member of an extension block is a static method of the class around the block: that class decides where its
    // copies are, in this compilation and in a library, whose copies stay members of the class here
    [Theory]
    [InlineData("static Host() { }", true, true)]
    [InlineData("private static readonly int[] s_values = new int[1];", true, false)]
    [InlineData("", false, false)]
    [Scenario(TestScenario.Boundary)]
    public void Holds_StaticFunctionOfAnExtensionBlock_FollowsTheClassAroundTheBlock(string member, bool isHeld,
        bool hasForwarder)
    {
        const string prefix = CuriusInternalNames.ManagedVersion.MethodPrefix;
        var source = $$"""
            using Kassyi.Curius.Core;

            namespace BlockCases;

            public static partial class Host
            {
                {{member}}

                extension(int)
                {
                    [GpuDeviceFunction]
                    public static int Next(int x) => x + 1;
                }
            }

            public static class Other { }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var method = GetNext(compilation);

        Assert.Equal(isHeld, ManagedHolder.IsHeld(method));
        Assert.Equal(hasForwarder, ManagedHolder.HasForwarder(method));
        // The code of the block is code of the class around it
        Assert.Equal(isHeld, ManagedHolder.Holds(method, prefix, method.ContainingType));
        Assert.Equal(isHeld, ManagedHolder.Holds(method, prefix, GetType(compilation, "BlockCases.Host")));
        Assert.Equal(isHeld && !hasForwarder,
            ManagedHolder.Holds(method, prefix, GetType(compilation, "BlockCases.Other")));

        var library = compilation
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                "namespace BlockCases; public static partial class Host { public static int " +
                $"{GlobalCppNames.GetKernelDerivedName(prefix, method)}(int x) => x + 1; }}",
                (CSharpParseOptions)compilation.SyntaxTrees[0].Options))
            .WithAssemblyName("BlockLibrary");
        var consumer = RoslynTestUtility.CreateCompilation("public static class Consumer { }")
            .AddReferences(library.ToMetadataReference());
        Assert.False(ManagedHolder.Holds(GetNext(consumer), prefix, GetType(consumer, "Consumer")));

        static INamedTypeSymbol GetType(Compilation compilation, string name) =>
            compilation.GetTypeByMetadataName(name) ?? throw new InvalidOperationException($"{name} not found.");

        static IMethodSymbol GetNext(Compilation compilation) =>
            GetType(compilation, "BlockCases.Host").GetTypeMembers()
                .Single(static type => type.TypeKind == TypeKind.Extension)
                .GetMembers("Next").OfType<IMethodSymbol>().Single();
    }

    // An interface with a variant type parameter cannot declare a class (CS8427), so it has no holder
    [Theory]
    [InlineData("IProducer`1", false)]
    [InlineData("IPlain`1", true)]
    [Scenario(TestScenario.Boundary)]
    public void IsHeld_StaticFunctionOfAnInterfaceWithAStaticConstructor_IsFalseWhenATypeParameterIsVariant(
        string type, bool expected)
    {
        const string source = """
            using Kassyi.Curius.Core;

            namespace VariantCases;

            public partial interface IProducer<out T>
            {
                static IProducer() { }

                [GpuDeviceFunction]
                static int Next(int x) => x + 1;
            }

            public partial interface IPlain<T>
            {
                static IPlain() { }

                [GpuDeviceFunction]
                static int Next(int x) => x + 1;
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var declaring = compilation.GetTypeByMetadataName("VariantCases." + type)
            ?? throw new InvalidOperationException($"{type} not found.");
        var method = declaring.GetMembers("Next").OfType<IMethodSymbol>().Single();

        Assert.Equal(expected, ManagedHolder.IsHeld(method));
    }

    private static IMethodSymbol GetMethod(string type, string name) =>
        (s_compilation.GetTypeByMetadataName($"ManagedVersionCases.{type}") ??
         throw new InvalidOperationException($"Type '{type}' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();
}
