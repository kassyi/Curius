// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>A value whose operator macros take the operands by value (+) and by <c>in</c> (-).</summary>
public partial struct ThisPropertyValue
{
    public int V;

    [GpuOperatorMacro(typeof(ThisPropertyValue), nameof(Add))]
    public static ThisPropertyValue operator +(ThisPropertyValue left, ThisPropertyValue right) =>
        throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(ThisPropertyValue), nameof(AddAlias))]
    public static ThisPropertyValue operator -(ThisPropertyValue left, ThisPropertyValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref ThisPropertyValue result, ThisPropertyValue left, ThisPropertyValue right) =>
        result.V = left.V + right.V;

    // Reads left again after the result is written: the sum itself when both name one storage
    [GpuDeviceFunction]
    public static void AddAlias(ref ThisPropertyValue result, in ThisPropertyValue left, in ThisPropertyValue right)
    {
        result.V = left.V + right.V;
        result.V = result.V + left.V * 100;
    }
}

/// <summary>A struct whose auto-property is reached through a field of another struct.</summary>
public partial struct ThisPropertyHolder
{
    public ThisPropertyValue Sum { get; set; }
}

/// <summary>Device functions that assign an operator macro to an auto-property of <c>this</c>.</summary>
public partial struct ThisPropertyOwner
{
    private ThisPropertyHolder _holder;
    private ThisPropertyValue _field;
    private ThisPropertyValue Sum { get; set; }

    [GpuDeviceFunction]
    public int AssignProperty(ThisPropertyValue a)
    {
        Sum = a + a;
        return Sum.V;
    }

    [GpuDeviceFunction]
    public int AssignThroughThis(ThisPropertyValue a)
    {
        this.Sum = (a + a) + a;
        return this.Sum.V;
    }

    [GpuDeviceFunction]
    public int AssignThroughField(ThisPropertyValue a)
    {
        _holder.Sum = a + a;
        this._holder.Sum = _holder.Sum + a;
        return _holder.Sum.V;
    }

    // The property and the field are the result and the left operand at once
    [GpuDeviceFunction]
    public int AssignToOperand(ThisPropertyValue a)
    {
        Sum = a;
        Sum = Sum - a;
        _field = a;
        _field = _field - a;
        return Sum.V == _field.V ? Sum.V : -1;
    }
}

/// <summary>
/// Operator macros that write an auto-property of <c>this</c>, whose storage the target takes by reference.
/// <see cref="OperatorMacroThisPropertyTests"/> checks the values on the native target,
/// <c>OperatorMacroThisPropertyManagedTests</c> on the managed path.
/// </summary>
public static partial class OperatorMacroThisPropertyKernels
{
    [GpuKernel]
    public static void ThisPropertyKernel(int[] result)
    {
        ThisPropertyValue a = default;
        a.V = 3;
        ThisPropertyOwner owner = default;
        result[0] = owner.AssignProperty(a);
        result[1] = owner.AssignThroughThis(a);
        result[2] = owner.AssignThroughField(a);
        result[3] = owner.AssignToOperand(a);
    }
}
