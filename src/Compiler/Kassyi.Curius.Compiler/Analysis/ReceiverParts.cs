using Kassyi.Curius.Compiler.Layout;
using Kassyi.Curius.Compiler.Semantics;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The parts of the struct that a member (a method or an accessor) reads and may change when it runs on a variable. A
/// part is the names of the fields that lead to it (<c>P</c>, <c>X</c> for <c>this.P.X</c>); the empty path is the
/// whole struct.
/// </summary>
/// <param name="Reads">The parts that it reads.</param>
/// <param name="Changes">The parts that it may change.</param>
/// <remarks>
/// <para>
/// The members that the body calls on the same struct, or on a field of it, count too. A member whose body the
/// compilation does not have reads the whole struct and, unless it is <c>readonly</c>, changes it.
/// </para>
/// <para>
/// The answer is the union over every member that the walk reaches, so a member met again adds nothing. Only the answer
/// of the first member is complete, and only that one is cached.
/// </para>
/// </remarks>
internal sealed record ReceiverParts(
    ImmutableArray<ImmutableArray<string>> Reads,
    ImmutableArray<ImmutableArray<string>> Changes)
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, ReceiverParts> s_parts = new();

    private static readonly ReceiverParts s_none =
        new(ImmutableArray<ImmutableArray<string>>.Empty, ImmutableArray<ImmutableArray<string>>.Empty);

    /// <summary>The parts of the receiver that <paramref name="member"/> reads and changes.</summary>
    /// <param name="member">An instance method or accessor of a struct.</param>
    /// <param name="compilation">The compilation that calls it.</param>
    public static ReceiverParts Get(IMethodSymbol member, Compilation compilation)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(member);
        return s_parts.For(compilation).GetOrAdd(definition, m => new Walk(compilation).Run(m));
    }

    // The members still to read, each with the part of the first receiver that it runs on
    private sealed class Walk(Compilation compilation)
    {
        private const int MaxDepth = 64;

        private readonly Stack<(IMethodSymbol Member, ImmutableArray<string> Path, bool CanChange)> _pending = new();
        private readonly HashSet<(IMethodSymbol Member, string Path, bool CanChange)> _met = [];
        private readonly Dictionary<string, ImmutableArray<string>> _reads = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ImmutableArray<string>> _changes = new(StringComparer.Ordinal);

        public ReceiverParts Run(IMethodSymbol member)
        {
            Enqueue(member, ImmutableArray<string>.Empty, canChange: true);
            while (_pending.Count > 0)
            {
                var (next, path, canChange) = _pending.Pop();
                Read(next, path, canChange);
            }

            return new ReceiverParts(_reads.Values.ToImmutableArray(), _changes.Values.ToImmutableArray());
        }

        private void Enqueue(IMethodSymbol member, ImmutableArray<string> path, bool canChange)
        {
            // Only a struct that holds itself (CS0523) nests this deep
            if (path.Length > MaxDepth)
            {
                Add(ImmutableArray<string>.Empty, reads: true, canChange);
                return;
            }

            var definition = DeviceFunctionBodies.GetMethodWithBody(member);
            if (_met.Add((definition, string.Join(".", path), canChange)))
            {
                _pending.Push((definition, path, canChange));
            }
        }

        private void Read(IMethodSymbol member, ImmutableArray<string> path, bool canChange)
        {
            if (member.AssociatedSymbol is IPropertySymbol property && StructAbiMembers.IsAutoProperty(property))
            {
                Add(StructParts.IsPart(property) ? path.Add(property.Name) : path,
                    reads: member.MethodKind == MethodKind.PropertyGet,
                    changes: member.MethodKind != MethodKind.PropertyGet && canChange);
                return;
            }

            // The caller of a member marked [UnscopedRef] may write through the reference to the struct that it returns
            if (member.ContainingType is not { IsValueType: true, IsExtension: false } type ||
                PropertyAccessorCall.HasUnscopedRef(member) ||
                (member.AssociatedSymbol is { } associated && PropertyAccessorCall.HasUnscopedRef(associated)) ||
                !DeviceFunctionBodies.TryGetOperations(member, compilation, out var roots))
            {
                Add(path, reads: true, canChange);
                return;
            }

            foreach (var root in roots)
            {
                foreach (var operation in root.DescendantsAndSelf())
                {
                    if (operation is IInstanceReferenceOperation
                        {
                            ReferenceKind: InstanceReferenceKind.ContainingTypeInstance
                        })
                    {
                        AddUse(operation, path, canChange);
                    }
                    else if (IsPrimaryConstructorParameter(operation, type, out var name))
                    {
                        AddUse(operation, path.Add(name), canChange);
                    }
                }
            }
        }

        // What the body does with the struct, or with the field of it that the reference goes on to
        private void AddUse(IOperation reference, ImmutableArray<string> path, bool canChange)
        {
            var use = reference;
            while (use.Parent is IFieldReferenceOperation field && field.Instance == use &&
                   !IsReferenceField(use) && StructParts.IsPart(field.Field))
            {
                path = path.Add(field.Field.Name);
                use = field;
            }

            if (!IsReferenceField(use) && AddMemberUse(use, path, canChange))
            {
                return;
            }

            var isReplaced = use.Parent is ISimpleAssignmentOperation assignment && assignment.Target == use &&
                             (assignment.IsRef || !IsReferenceField(use));
            Add(path, reads: !isReplaced,
                canChange && VariableUses.Follow(reference, static _ => true, out _) != VariableUse.Read);
        }

        // A member that runs on the use; whether there is one
        private bool AddMemberUse(IOperation use, ImmutableArray<string> path, bool canChange)
        {
            canChange = canChange && !ReadOnlyReceivers.IsReadOnlyVariable(use);
            switch (use.Parent)
            {
                case IInvocationOperation call when call.Instance == use:
                    var method = call.TargetMethod;
                    Enqueue(method, path, canChange && VariableUses.MayWriteReceiver(use.Type, method));
                    return true;
                case IPropertyReferenceOperation property when property.Instance == use:
                    foreach (var accessor in GetAccessors(property))
                    {
                        Enqueue(accessor, path, canChange && VariableUses.MayWriteReceiver(use.Type, accessor));
                    }

                    return true;
                default:
                    return false;
            }
        }

        private void Add(ImmutableArray<string> path, bool reads, bool changes)
        {
            var key = string.Join(".", path);
            if (reads)
            {
                _reads[key] = path;
            }

            if (changes)
            {
                _changes[key] = path;
            }
        }
    }

    /// <summary>The accessors that <paramref name="reference"/> calls.</summary>
    private static ImmutableArray<IMethodSymbol> GetAccessors(IPropertyReferenceOperation reference)
    {
        var (reads, writes) = OperationCalls.GetAccessorUsage(reference);
        var accessors = ImmutableArray.CreateBuilder<IMethodSymbol>(2);
        if (reads && reference.Property.GetMethod is { } getter)
        {
            accessors.Add(getter);
        }

        if (writes && reference.Property.SetMethod is { } setter)
        {
            accessors.Add(setter);
        }

        return accessors.ToImmutable();
    }

    // What lies behind a ref field is not part of the struct
    private static bool IsReferenceField(IOperation use) =>
        use is IFieldReferenceOperation { Field.RefKind: not RefKind.None };

    // A parameter of the primary constructor that a member names is a field of the struct
    private static bool IsPrimaryConstructorParameter(IOperation operation, INamedTypeSymbol type, out string name)
    {
        name = "";
        if (operation is not IParameterReferenceOperation
            {
                Parameter: { ContainingSymbol: IMethodSymbol constructor } parameter
            } ||
            constructor.MethodKind != MethodKind.Constructor ||
            !constructor.ContainingType.OriginalDefinition.IsEqualTo(type.OriginalDefinition))
        {
            return false;
        }

        name = parameter.Name;
        return true;
    }

    /// <summary>
    /// The parts of <paramref name="receiver"/> that the member called on it reads and changes, or
    /// <see langword="null"/> when no member runs on it.
    /// </summary>
    public static ReceiverParts? OfCallOn(IOperation receiver, Compilation compilation)
    {
        switch (receiver.Parent)
        {
            case IInvocationOperation call when call.Instance == receiver:
                return s_none.With(receiver, call.TargetMethod, compilation);
            case IPropertyReferenceOperation property when property.Instance == receiver:
                var parts = s_none;
                foreach (var accessor in GetAccessors(property))
                {
                    parts = parts.With(receiver, accessor, compilation);
                }

                return parts;
            default:
                return null;
        }
    }

    private ReceiverParts With(IOperation receiver, IMethodSymbol member, Compilation compilation)
    {
        var parts = Get(member, compilation);
        return new ReceiverParts(
            Reads.AddRange(parts.Reads),
            VariableUses.MayWriteReceiver(receiver.Type, member) ? Changes.AddRange(parts.Changes) : Changes);
    }
}
