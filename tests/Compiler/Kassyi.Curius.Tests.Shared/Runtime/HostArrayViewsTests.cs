#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kassyi.Curius.Runtime.Interop;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// <see cref="HostArrayViews.Pin{T}"/>: the address the CPU launch hands to the native kernel for a view, and the
/// handles the launcher frees after the launch, one case per kind of memory behind the view.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class HostArrayViewsTests
{
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Pin_DefaultView_ReturnsZeroAndRecordsNoHandle()
    {
        var handles = new List<IntPtr>();

        var address = HostArrayViews.Pin(default(ReadOnlyMemory<int>), handles);

        Assert.Equal(IntPtr.Zero, address);
        Assert.Empty(handles);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Pin_SliceOfAnArray_ReturnsTheAddressOfTheFirstElementOfTheSlice()
    {
        int[] array = [10, 20, 30, 40, 50];
        var handles = new List<IntPtr>();
        try
        {
            var address = HostArrayViews.Pin<int>(array.AsMemory(2, 2), handles);

            Assert.Single(handles);
            Assert.Equal(30, Marshal.ReadInt32(address));
            Assert.Equal(40, Marshal.ReadInt32(address, sizeof(int)));
        }
        finally
        {
            HostArrayViews.Free(handles);
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Pin_EmptySliceOfAnArray_ReturnsANonZeroAddress()
    {
        int[] array = [1, 2, 3];
        var handles = new List<IntPtr>();
        try
        {
            var address = HostArrayViews.Pin<int>(array.AsMemory(3, 0), handles);

            Assert.NotEqual(IntPtr.Zero, address);
            Assert.Single(handles);
        }
        finally
        {
            HostArrayViews.Free(handles);
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Pin_SliceOfAString_ReturnsTheAddressOfTheFirstCharacterOfTheSlice()
    {
        var handles = new List<IntPtr>();
        try
        {
            var address = HostArrayViews.Pin("hello world".AsMemory(2, 5), handles);

            Assert.Single(handles);
            Assert.Equal('l', (char)Marshal.ReadInt16(address));
            Assert.Equal('o', (char)Marshal.ReadInt16(address, 2 * sizeof(char)));
        }
        finally
        {
            HostArrayViews.Free(handles);
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Pin_MemoryOfAMemoryManager_ReturnsTheAddressItOwnsAndRecordsOneHandle()
    {
        int[] data = [7, 8, 9, 10];
        using var manager = new HostAliasMemoryManager<int>(data, sizeof(int), data.Length - 1);
        var handles = new List<IntPtr>();
        try
        {
            var address = HostArrayViews.Pin<int>(manager.Memory, handles);

            Assert.Single(handles);
            Assert.Equal(8, Marshal.ReadInt32(address));
        }
        finally
        {
            HostArrayViews.Free(handles);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Pin_NullHandleList_ThrowsArgumentNullException()
    {
        // Intentionally passing null to assert the ArgumentNullException guard
        Assert.Throws<ArgumentNullException>(() => HostArrayViews.Pin<int>(new int[1], null!));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(true)]
    [InlineData(false)]
    public void Free_MemoryOfAMemoryManager_LetsTheMemoryGoAtOnce(bool canPin)
    {
        var manager = new CountingManager([7, 8, 9], canPin);
        var handles = new List<IntPtr>();

        var address = HostArrayViews.Pin<int>(manager.Memory[1..], handles);
        GC.Collect();
        var first = Marshal.ReadInt32(address);
        var pinsBefore = manager.Pins;
        HostArrayViews.Free(handles);

        Assert.Equal(8, first);
        Assert.Equal(canPin ? 1 : 0, pinsBefore);
        Assert.Equal(0, manager.Pins);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Pin_ManagerThatCannotPin_CollectionsMoveTheMemory_AddressStaysOnTheElement()
    {
        var wrong = 0;
        for (var i = 0; i < 64; i++)
        {
            // The dropped array leaves a gap below the next one, so that a collection moves it
            _ = new int[64];
            int[] values = [i, i + 1, i + 2];
            var handles = new List<IntPtr>();

            // One collection per view, awaited before the next: a loop of blocking collections stops every other test of
            // the process (up to 100 s on the Linux CI runner)
            var duringPin = Task.Run(CompactYoungObjects);
            var address = HostArrayViews.Pin<int>(new CountingManager(values, false).Memory[1..], handles);

            // Moves the memory if nothing holds it
            CompactYoungObjects();
            values[1] = -i - 1;
            wrong += Marshal.ReadInt32(address) == -i - 1 ? 0 : 1;
            HostArrayViews.Free(handles);
            await duringPin;
        }

        Assert.Equal(0, wrong);
    }

    private static void CompactYoungObjects() =>
        GC.Collect(0, GCCollectionMode.Forced, blocking: true, compacting: true);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Pin_ManagerThatCannotPin_InterruptedThread_HoldsTheMemoryAndKeepsTheInterrupt()
    {
        var first = 0;
        var interrupted = false;
        var thread = new Thread(() =>
        {
            var handles = new List<IntPtr>();
            Thread.CurrentThread.Interrupt();
            first = Marshal.ReadInt32(HostArrayViews.Pin<int>(new CountingManager([7, 8], false).Memory, handles));
            try
            {
                Thread.CurrentThread.Join(1);
            }
            catch (ThreadInterruptedException)
            {
                interrupted = true;
            }

            HostArrayViews.Free(handles);
        });
        thread.Start();
        thread.Join();

        Assert.Equal(7, first);
        Assert.True(interrupted);
    }

    // The table of the arrays that the arguments hold (true), or the handles of the launch (false)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(true)]
    [InlineData(false)]
    public void Free_UnpinOfOneOwnerThrows_LetsTheOthersGoAndThrows(bool table)
    {
        var (thrown, held) = LaunchThreeViews(table, throws: true, interrupt: false);

        Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(0, CountHeld(held));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void Free_InterruptedThread_LetsEveryViewGoAndKeepsTheInterrupt(bool table)
    {
        WeakReference[] held = [];
        Exception? thrown = null;
        var interrupted = false;
        var thread = new Thread(() =>
        {
            (thrown, held) = LaunchThreeViews(table, throws: false, interrupt: true);
            try
            {
                Thread.CurrentThread.Join(1);
            }
            catch (ThreadInterruptedException)
            {
                interrupted = true;
            }
        });
        thread.Start();
        thread.Join();

        Assert.Null(thrown);
        Assert.True(interrupted);
        Assert.Equal(0, CountHeld(held));
    }

    // Pins and frees a view whose owner can pin it and two whose owners cannot; the weak references are to the memory of
    // the latter
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Exception? Thrown, WeakReference[] Held) LaunchThreeViews(bool table, bool throws, bool interrupt)
    {
        int[] second = [2], third = [3];
        ReadOnlyMemory<int>[] views =
        [
            new CountingManager([1], true) { UnpinThrows = throws }.Memory,
            new CountingManager(second, false).Memory,
            new CountingManager(third, false).Memory,
        ];
        var arrays = new HostAliasHeldArrays();
        var handles = new List<IntPtr>();
        foreach (var view in views)
        {
            if (table)
            {
                arrays.AddView(view, writable: false, sizeof(int));
            }
            else
            {
                HostArrayViews.Pin(view, handles);
            }
        }

        if (table)
        {
            arrays.Pin();
        }

        if (interrupt)
        {
            Thread.CurrentThread.Interrupt();
        }

        var thrown = Record.Exception(() =>
        {
            if (table)
            {
                arrays.Free();
            }
            else
            {
                HostArrayViews.Free(handles);
            }
        });
        return (thrown, [new WeakReference(second), new WeakReference(third)]);
    }

    private static int CountHeld(WeakReference[] memory)
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        return Array.FindAll(memory, static m => m.IsAlive).Length;
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Free_NullList_DoesNothing() => Assert.Null(Record.Exception(static () => HostArrayViews.Free(null)));

    private sealed class CountingManager(int[] values, bool canPin) : MemoryManager<int>
    {
        private readonly int _owner = Environment.CurrentManagedThreadId;
        private GCHandle _handle;

        public int Pins { get; private set; }

        public bool UnpinThrows { get; init; }

        // An owner may serve only the thread that launches
        public override Span<int> GetSpan() =>
            Environment.CurrentManagedThreadId == _owner
                ? values
                : throw new InvalidOperationException("another thread than the launching one took the span");

        public override unsafe MemoryHandle Pin(int elementIndex = 0)
        {
            if (!canPin)
            {
                throw new NotSupportedException("this memory cannot be pinned");
            }

            _handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            Pins++;
            return new MemoryHandle((int*)_handle.AddrOfPinnedObject() + elementIndex, default, this);
        }

        public override void Unpin()
        {
            _handle.Free();
            Pins--;
            if (UnpinThrows)
            {
                throw new InvalidOperationException("the owner cannot let the memory go");
            }
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}
