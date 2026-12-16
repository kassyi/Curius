#nullable enable
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// Unit tests for <see cref="DeviceArrayRegions"/> covering shared view registration
/// (<see cref="DeviceArrayRegions.AddSharedView"/>), lookup (<see cref="DeviceArrayRegions.TryGetViewRegion{T}"/>),
/// and cleanup in <see cref="DeviceArrayRegions.Free"/>.
/// </summary>
public class DeviceArrayRegionsTests
{
    private sealed class ReferenceHolder
    {
        public int Value;
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void TryGetViewRegion_MatchingAddressAndByteLength_ReturnsTrueWithRegion()
    {
        int[] backing = [1, 2, 3, 4];
        var regions = new DeviceArrayRegions();
        var expected = new IntPtr(0x20000);
        fixed (int* ptr = backing)
        {
            regions.AddSharedView((IntPtr)ptr, 4 * sizeof(int), expected);

            Assert.True(regions.TryGetViewRegion<int>(backing.AsSpan(), out var actual));
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void TryGetViewRegion_SameAddressDifferentLength_ReturnsFalse()
    {
        int[] backing = [1, 2, 3, 4];
        var regions = new DeviceArrayRegions();
        fixed (int* ptr = backing)
        {
            regions.AddSharedView((IntPtr)ptr, 4 * sizeof(int), new IntPtr(0x20000));

            Assert.False(regions.TryGetViewRegion<int>(backing.AsSpan(0, 2), out var actual));
            Assert.Equal(IntPtr.Zero, actual);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void TryGetViewRegion_SameLengthDifferentAddress_ReturnsFalse()
    {
        int[] backing = [1, 2, 3, 4];
        var regions = new DeviceArrayRegions();
        fixed (int* ptr = backing)
        {
            regions.AddSharedView((IntPtr)ptr, 2 * sizeof(int), new IntPtr(0x20000));

            Assert.False(regions.TryGetViewRegion<int>(backing.AsSpan(1, 2), out var actual));
            Assert.Equal(IntPtr.Zero, actual);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void TryGetViewRegion_EmptyOrDefaultSpan_ReturnsFalse()
    {
        int[] backing = [1, 2];
        var regions = new DeviceArrayRegions();
        fixed (int* ptr = backing)
        {
            regions.AddSharedView((IntPtr)ptr, 0, new IntPtr(0x20000));
        }

        Assert.False(regions.TryGetViewRegion(ReadOnlySpan<int>.Empty, out var emptyRegion));
        Assert.Equal(IntPtr.Zero, emptyRegion);
        Assert.False(regions.TryGetViewRegion<int>(backing.AsSpan(0, 0), out var zeroSliceRegion));
        Assert.Equal(IntPtr.Zero, zeroSliceRegion);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void TryGetViewRegion_ReferenceContainingElement_ReturnsFalse()
    {
        var regions = new DeviceArrayRegions();
        regions.AddSharedView(new IntPtr(0x1234), 8, new IntPtr(0x20000));
        ReferenceHolder?[] items = [new ReferenceHolder { Value = 1 }];

        Assert.False(regions.TryGetViewRegion<ReferenceHolder?>(items, out var region));
        Assert.Equal(IntPtr.Zero, region);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void Free_WhenOnlySharedEntriesExist_ClearsArraysAndViewsWithoutOwnedRegions()
    {
        int[] backing = [1, 2, 3, 4];
        var regions = new DeviceArrayRegions();
        fixed (int* ptr = backing)
        {
            regions.AddShared(backing, new IntPtr(0x10000));
            regions.AddSharedView((IntPtr)ptr, 4 * sizeof(int), new IntPtr(0x20000));

            Assert.True(regions.TryGetRegion(backing, out _));
            Assert.True(regions.TryGetViewRegion<int>(backing.AsSpan(), out _));

            regions.Free(IntPtr.Zero);

            Assert.False(regions.TryGetRegion(backing, out _));
            Assert.False(regions.TryGetViewRegion<int>(backing.AsSpan(), out _));
        }
    }

    // The first holder of an empty array gives it its address; every later holder of that array gets the same address, a
    // distinct empty array keeps its own, and the lookups of the launch (TryGetData) see the shared address
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void ShareEmptyArray_SameArrayTwice_GivesTheFirstAddress()
    {
        var empty = new int[0];
        var other = new int[0];
        var regions = new DeviceArrayRegions();
        var first = new IntPtr(0x30000);

        Assert.Equal(first, regions.ShareEmptyArray(empty, first));
        Assert.Equal(first, regions.ShareEmptyArray(empty, CuriusArrayProxy.EmptyArrayData));
        var otherAddress = regions.ShareEmptyArray(other, CuriusArrayProxy.EmptyArrayData);
        Assert.NotEqual(first, otherAddress);
        Assert.NotEqual(CuriusArrayProxy.EmptyArrayData, otherAddress);
        Assert.True(regions.TryGetData(empty, IntPtr.Zero, out var data));
        Assert.Equal(first, data);
    }

    // Two empty arrays that struct fields hold (the plain address) get two addresses, past those of the parameters, and
    // a later holder of either gets its address: the kernel compares them as C# does, and the launcher finds the one the
    // kernel assigned by its address, also when an argument that is the second array comes after them
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void ShareEmptyArray_TwoHeldEmptyArrays_GetAddressesOfTheirOwn()
    {
        var e1 = new int[0];
        var e2 = new int[0];
        var regions = new DeviceArrayRegions();
        var argument = CuriusArrayProxy.EmptyArrayData + CuriusArrayProxy.EmptyArrayDataStride * 3;

        var first = regions.ShareEmptyArray(e1, CuriusArrayProxy.EmptyArrayData);
        var second = regions.ShareEmptyArray(e2, CuriusArrayProxy.EmptyArrayData);
        Assert.NotEqual(first, second);
        Assert.Equal(second, regions.ShareEmptyArray(e2, argument));
        foreach (var address in (IntPtr[])[first, second])
        {
            Assert.True(address > CuriusArrayProxy.EmptyArrayData + CuriusArrayProxy.EmptyArrayDataStride * 32_765,
                "The address lies among those of the parameters.");
            Assert.Equal(0, address % 256);
        }

        Assert.True(regions.TryFindArray<int>(new CuriusArrayProxy(first, 0), sizeof(int), out var found, out _));
        Assert.Same(e1, found);
        Assert.True(regions.TryFindWhole<int>(new CuriusArrayProxy(second, 0), out var whole));
        Assert.Same(e2, whole);
    }

    // Past the limit the plain address is handed out, which the arrays then share; Free starts the count again
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void ShareEmptyArray_PastTheLimit_GivesThePlainAddressUntilFree()
    {
        var regions = new DeviceArrayRegions();
        var last = IntPtr.Zero;
        for (var i = 0; i < DeviceArrayRegions.EmptyArrayLimit; i++)
        {
            last = regions.ShareEmptyArray(new int[0], CuriusArrayProxy.EmptyArrayData);
        }

        Assert.True(last < 17 * 1024 * 1024, "The last address is not below 17 MiB.");
        Assert.Equal(CuriusArrayProxy.EmptyArrayData, regions.ShareEmptyArray(new int[0], CuriusArrayProxy.EmptyArrayData));
        regions.Free(IntPtr.Zero);
        Assert.NotEqual(CuriusArrayProxy.EmptyArrayData, regions.ShareEmptyArray(new int[0], CuriusArrayProxy.EmptyArrayData));
    }

    // A table used again after Free reports nothing that the launch before it left unresolved
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void Free_AfterAnUnresolvedField_ForgetsIt()
    {
        var regions = new DeviceArrayRegions();
        regions.MarkUnresolved("S.F");
        Assert.Throws<InvalidOperationException>(() => regions.ThrowIfUnresolved("K.M"));

        regions.Free(IntPtr.Zero);
        regions.ThrowIfUnresolved("K.M");
    }
}
