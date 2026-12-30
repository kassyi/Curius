#nullable enable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// Checks where <see cref="HostAliasGroups"/> places overlapping arguments of different element types on the device
/// (<c>HostAliasPlacement</c>): a field that two of them share gets one address, and arguments for which there is no
/// such place throw. The addresses are plain numbers, and the layouts are written by hand.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public sealed class HostAliasPlacementTests
{
    private const byte InOut = HostAliasGroups.CopiesIn | HostAliasGroups.CopiesBack;
    private const nint Base = 0x10000;

    // Key 1, an array and an int: 16 bytes on the host (the array at 0, the int at 8), 24 on the device (the array at 8,
    // the int at 0)
    private const int Bag = 1;

    // Key 2, an int and a Bag: 24 bytes on the host (the Bag at 0, the int at 16), 32 on the device (the Bag at 8)
    private const int Outer = 2;

    // Key 3, two arrays: 16 bytes on the host, 32 on the device
    private const int Pair = 3;

    // Key 4, a float and a Vector2: 12 bytes on the host, 16 on the device, the vector at 8
    private const int Padded = 4;

    // Key 5, an array and a view of 8 bytes on the host, so that a Pair lies on fields of other types
    private const int OtherPair = 5;

    // Key 6, a string, which the device does not have, and an int: 16 bytes on the host, 4 on the device
    private const int Named = 6;

    // Key 7, a view: 16 bytes on both sides
    private const int View = 7;

    // Key 8, an int that takes 8 bytes on the device
    private const int Wide = 8;

    [StructLayout(LayoutKind.Sequential, Size = 12)]
    private struct Bytes12;

    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct Bytes16;

    [StructLayout(LayoutKind.Sequential, Size = 24)]
    private struct Bytes24;

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct Bytes32;

    private struct ReferenceValue
    {
#pragma warning disable CS0649 // Only the layout is read
        public int[]? Items;
        public int Tag;
#pragma warning restore CS0649
    }

    private static void Describe(int key, HostAliasLayout layout)
    {
        switch (key)
        {
            case Bag:
                layout.Of<Bytes16, Bytes24>();
                layout.AddArray<int[]>(0, 8);
                layout.Add(8, 0, 4);
                break;
            case Outer:
                layout.Of<Bytes24, Bytes32>();
                layout.Add(16, 0, 4);
                layout.AddArray<int[]>(0, 16);
                layout.Add(8, 8, 4);
                break;
            case Pair:
                layout.Of<Bytes16, Bytes32>();
                layout.AddArray<int[]>(0, 0);
                layout.AddArray<int[]>(8, 16);
                break;
            case Padded:
                layout.Of<Bytes12, Bytes16>();
                layout.Add(0, 0, 4);
                layout.Add(4, 8, 8);
                break;
            case OtherPair:
                layout.Of<Bytes16, Bytes32>();
                layout.AddArray<int[]>(0, 0);
                layout.AddArray<long[]>(8, 16);
                break;
            case Named:
                layout.Of<Bytes16, int>();
                layout.AddHostOnly<string>(0);
                layout.Add(8, 0, 4);
                break;
            case View:
                layout.Of<Bytes16, Bytes16>();
                layout.AddArray<Memory<int>>(0, 0);
                break;
            case Wide:
                layout.Of<int, long>();
                layout.Add(0, 0, 4);
                break;
        }
    }

    // (offset from Base, byte length, host size, device size, conversion) per argument
    private static HostAliasGroups? Find(params (nint Offset, nint Length, nint Host, nint Device, nint Key)[] arguments)
    {
        var ranges = new List<nint>();
        var traits = new byte[arguments.Length];
        var names = new string[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            var (offset, length, host, device, key) = arguments[i];
            ranges.AddRange([Base + offset, length, host, device, key == 0 ? 4 : 8, key]);
            traits[i] = InOut;
            names[i] = $"p{i}";
        }

        return HostAliasGroups.Find(ranges.ToArray(), traits, string.Join(",", names), Describe);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Find_FieldOfAnElement_AtTheFieldOfTheDeviceElement(int element)
    {
        var groups = Find((0, 64, 16, 24, Bag), ((element * 16) + 8, 4, 4, 4, 0));

        Assert.NotNull(groups);
        Assert.Equal(0, groups.GetDeviceOffset(0));
        Assert.Equal(element * 24, groups.GetDeviceOffset(1));
        Assert.Equal(new HostAliasConversion(0, 0, Bag, 4, true, true), groups.GetConversion(0));
        Assert.Equal(1, groups.ConversionCount);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_InnerStructAndItsField_EachAtItsFieldOfTheOuterElement()
    {
        // The order of the arguments must not matter: the longest is placed first
        var groups = Find((24 + 8, 4, 4, 4, 0), (24, 16, 16, 24, Bag), (0, 48, 24, 32, Outer));

        Assert.NotNull(groups);
        Assert.Equal(32 + 8, groups.GetDeviceOffset(0));
        Assert.Equal(32 + 8, groups.GetDeviceOffset(1));
        Assert.Equal(0, groups.GetDeviceOffset(2));
        Assert.Equal(1, groups.ConversionCount);
        Assert.Equal(2, groups.GetConversion(0).Member);
    }

    // Neither view covers the other, so both are converted
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_ViewsOneReferenceApart_SharedReferenceAtOneAddressAndTwoRuns()
    {
        var groups = Find((0, 16, 16, 32, Pair), (8, 16, 16, 32, Pair));

        Assert.NotNull(groups);
        Assert.Equal(0, groups.GetDeviceOffset(0));
        Assert.Equal(16, groups.GetDeviceOffset(1));
        Assert.Equal(2, groups.ConversionCount);
    }

    // A third view that reaches the first only through the second
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_ThreeViewsInAChain_OffsetsAddUp()
    {
        var groups = Find((0, 16, 16, 32, Pair), (16, 16, 16, 32, Pair), (8, 16, 16, 32, Pair));

        Assert.NotNull(groups);
        Assert.Equal(1, groups.GroupCount);
        Assert.Equal(0, groups.GetDeviceOffset(0));
        Assert.Equal(32, groups.GetDeviceOffset(1));
        Assert.Equal(16, groups.GetDeviceOffset(2));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    // The bytes of a reference
    [InlineData(Bag, 0, 8, "the bytes of an array or view field")]
    // The int and the reference of the next element
    [InlineData(Bag, 8, 16, "the bytes of an array or view field")]
    // Only the padding after the int
    [InlineData(Bag, 12, 4, "only the padding")]
    // A float and the vector after it, which the device moves by 4 bytes
    [InlineData(Padded, 0, 8, "no one address")]
    public void Find_BytesThatTheDeviceLaysOutOtherwise_ThrowsWithTheReason(int key, int offset, int length,
        string reason)
    {
        var (host, device) = key == Bag ? (16, 24) : (12, 16);

        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, host * 4, host, device, key), (offset, length, 4, 4, 0)));

        Assert.Contains("'p0', 'p1'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_ReferenceFieldsOfDifferentTypes_Throws()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 16, 16, 32, Pair), (0, 16, 16, 32, OtherPair)));

        Assert.Contains("a field of one lies on fields of another type", exception.Message, StringComparison.Ordinal);
    }

    // Two spans of one type that start one float apart: every shared float would need two addresses
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_ConvertedViewsOffElementBoundaries_Throws()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 24, 12, 16, Padded), (4, 24, 12, 16, Padded)));

        Assert.Contains("no one address", exception.Message, StringComparison.Ordinal);
    }

    // The vector lies on the padding after the int, which converting the Bag would clear
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_ConvertedFieldOverPadding_ThrowsWithTheReason()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 16, 16, 24, Bag), (8, 12, 12, 16, Padded)));

        Assert.Contains("or on no field", exception.Message, StringComparison.Ordinal);
    }

    // The bytes cover the int and the padding after it, where the device has the int of the next element
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_BytesThatMeetTheNextElementOnTheDevice_ThrowsWithTheReason()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 32, 16, 4, Named), (8, 8, 4, 4, 0)));

        Assert.Contains("no one address", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_ViewFieldsHalfAFieldApart_ThrowsWithTheReason()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 32, 16, 16, View), (8, 16, 16, 16, View)));

        Assert.Contains("a field of one lies on fields of another type", exception.Message, StringComparison.Ordinal);
    }

    // The first element fits; the second one lies 8 bytes on, the bytes only 4
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_BytesOverElementsThatTheDeviceSpreads_ThrowsWithTheReason()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 8, 4, 8, Wide), (0, 8, 4, 4, 0)));

        Assert.Contains("no one address", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(Pair, true)]
    [InlineData(OtherPair, false)]
    public void CanView_StorageOfOneElementType_OnlyWithTheSameFields(int storage, bool expected)
    {
        var layout = new HostAliasLayout();
        Describe(storage, layout);
        var pair = new HostAliasLayout();
        Describe(Pair, pair);
        HostAliasPlacedMember[] members = [new() { Layout = pair, HostLength = 16 }];

        Assert.Equal(expected, HostAliasPlacement.CanView(members, layout, pad: 0, length: 16));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_KeyWithoutALayout_Throws()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            Find((0, 64, 16, 24, Bag), (0, 16, 16, 24, HostAliasHeldArrays.HeldConversionKey)));

        Assert.Contains("converted between the host and device layouts", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddHasValue_ValueWithAndWithoutReferences_FindsTheFlagByte()
    {
        var plain = new HostAliasLayout();
        plain.Of<int?, Bytes16>();
        plain.AddHasValue<int>(0, 0);
        plain.Add(HostAliasLayout.ValueOffsetOf<int>(), 4, 4);

        var withReference = new HostAliasLayout();
        withReference.Of<ReferenceValue?, Bytes32>();
        withReference.AddHasValue<ReferenceValue>(0, 0);

        Assert.Equal(4, HostAliasLayout.ValueOffsetOf<int>());
        Assert.Equal(0, plain.ByHost[0].Host);

        // The flag of a value with references is the byte that differs between null and default
        ReferenceValue? none = null;
        ReferenceValue? some = default(ReferenceValue);
        var at = (int)withReference.ByHost[0].Host;
        Assert.Equal(0, Unsafe.Add(ref Unsafe.As<ReferenceValue?, byte>(ref none), at));
        Assert.Equal(1, Unsafe.Add(ref Unsafe.As<ReferenceValue?, byte>(ref some), at));
    }
}
