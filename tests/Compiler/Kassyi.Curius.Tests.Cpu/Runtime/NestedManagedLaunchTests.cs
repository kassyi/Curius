#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// A launch gives the host thread back its GPU thread context as it found it. A static constructor that a GPU thread
/// triggers can launch a kernel on the host thread that steps the GPU thread; before, that launch left the coordinates
/// of its own and <c>IsActive</c> false behind, so the next <c>ThreadIndex.X</c> of the outer launch threw
/// <see cref="GpuOnlyException"/>. Each kernel test uses a class of its own, because a static constructor runs once.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public sealed class NestedManagedLaunchTests
{
    private static readonly GpuThreadContext s_caller = new(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12);

    private static readonly GpuThreadContext s_launch = new(21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32);

    // The first launch of the kernel class whose static field initializer launches the kernel again: the initializer
    // runs while the first GPU thread of the outer launch is stepped
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StaticFieldInitializerOfTheKernelClassLaunches_BothLaunchesGiveTheirValues()
    {
        var values = new int[NestedSameClassKernels.Count];

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedSameClassKernels.LaunchCountKernel(values, blockDimX: NestedSameClassKernels.Count);
        }

        int[] expected = [1, 2, 3, 4];
        Assert.Equal(expected, values);
        Assert.Equal(expected, NestedSameClassKernels.FromInitializer);
    }

    // The inner launch has another grid and block size, shared memory and a barrier; the outer kernel reads its shared
    // memory, passes a barrier and reads every coordinate after the call
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StaticConstructorLaunchesAnotherGrid_OuterKernelKeepsItsSharedMemoryAndCoordinates()
    {
        var values = new int[8];

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedOuterKernels.LaunchSharedMemoryOuterKernel(values, gridDimX: 2, blockDimX: 4);
        }

        Assert.Equal([4201, 4202, 4203, 4200, 4211, 4212, 4213, 4210], values);
        var inner = new int[24];
        for (int block = 0; block < 3; block++)
        {
            for (int tid = 0; tid < 8; tid++)
            {
                inner[(block * 8) + tid] = 1000 + ((tid + 1) % 8);
            }
        }

        Assert.Equal(inner, NestedLaunchingHelper.InnerValues);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_InnerKernelThrowsAndTheConstructorCatchesIt_OuterLaunchStillGivesItsValues()
    {
        var values = new int[8];

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedOuterKernels.LaunchThrowingOuterKernel(values, gridDimX: 2, blockDimX: 4);
        }

        Assert.Equal([4200, 4200, 4200, 4200, 4210, 4210, 4210, 4210], values);
        Assert.IsType<DivideByZeroException>(NestedThrowingHelper.Caught);
    }

    // The shared memory of a generic struct is found by a key that holds its type argument. The static constructor runs
    // in the middle of such a constructor, so the key must come back for the region to be found again
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StaticConstructorRunsInsideAGenericConstructor_OuterKernelFindsItsSharedMemory()
    {
        var values = new int[2];

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedOuterKernels.LaunchSaltOuterKernel(values, 1, blockDimX: 1);
        }

        Assert.Equal([77, 11], values);
        Assert.Equal([1001, 1002, 1003, 1004, 1005, 1006, 1007, 1000], NestedSaltHelper.InnerValues);
    }

    // A launch whose grid cannot be set up never reaches EndGrid, so InitializeGrid must leave the context as it was
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void InitializeGrid_FailsInsideAGenericConstructor_OuterKernelFindsItsSharedMemory()
    {
        var values = new int[2];

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedOuterKernels.LaunchSaltOuterKernel(values, 2, blockDimX: 1);
        }

        Assert.Equal([77, 11], values);
        Assert.IsType<ArgumentOutOfRangeException>(NestedFailingGridHelper.Caught);
    }

    // The outer launch runs the C# body of the kernel one GPU thread at a time; the inner launch is a managed one,
    // whose warp mask has eight lanes. The outer kernel finishes with its own values
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_ManagedLaunchInsideCSharpExecution_InnerLaunchSeesEightActiveLanes()
    {
        var values = new int[8];

        using (GpuExecution.Use(KernelExecution.CSharp))
        {
            NestedOuterKernels.LaunchMaskOuterKernel(values, gridDimX: 2, blockDimX: 4);
        }

        Assert.Equal([4200, 4200, 4200, 4200, 4210, 4210, 4210, 4210], values);
        uint[] fullMask = [255, 255, 255, 255, 255, 255, 255, 255];
        Assert.Equal(fullMask, NestedMaskHelper.Masks);
        Assert.False(ManagedThreadContext.IsCSharpExecution);
    }

    // The explicit static constructor of the kernel's class launches the kernel: only the thread that runs the
    // constructor can enter the class before it ends, so the C# body must run on that thread
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StaticConstructorOfTheKernelClassUnderCSharp_BothLaunchesGiveTheirValues()
    {
        var values = new int[NestedCSharpConstructorKernels.Count];

        using (GpuExecution.Use(KernelExecution.CSharp))
        {
            NestedCSharpConstructorKernels.LaunchCountKernel(
                values, blockDimX: NestedCSharpConstructorKernels.Count);
        }

        int[] expected = [1, 2, 3, 4];
        Assert.Equal(expected, values);
        Assert.Equal(expected, NestedCSharpConstructorKernels.FromConstructor);
    }

    // The C# execution runs on the thread of the caller and gives back its coordinates and requests, also when the
    // kernel throws
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CSharpRun_InsideAnotherContext_GivesBackEveryMemberOfTheCaller(bool throws)
    {
        ManagedThreadContext.Set(s_caller);
        ManagedGpuContext.GridSyncRequested = true;
        ManagedGpuContext.BlockBarrierRequested = true;
        var requestedInside = true;
        try
        {
            void Run() => CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, _ =>
            {
                requestedInside = ManagedGpuContext.GridSyncRequested || ManagedGpuContext.BlockBarrierRequested;
                if (throws)
                {
                    throw new InvalidOperationException("kernel");
                }
            });

            if (throws)
            {
                Assert.Throws<InvalidOperationException>(Run);
            }
            else
            {
                Run();
            }

            Assert.False(requestedInside);
            Assert.Equal((true, s_caller, true, true), ReadContext());
            Assert.False(ManagedThreadContext.IsCSharpExecution);
        }
        finally
        {
            ResetContext();
        }
    }

    // The mode of the caller comes back too: after the inner run the outer one is still a C# execution of its own kind,
    // which only the error message tells apart
    // mutant: EndCSharpExecution leaves IsCSharpExecution off (shared memory no longer throws)
    // mutant: EndCSharpExecution leaves RunsAsManagedFallback off (the message of the other kind)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CSharpRun_InsideAnotherCSharpExecution_GivesItsModeBack(bool outerIsFallback)
    {
        string before = "";
        string inside = "";
        string after = "";

        void Outer(long _)
        {
            before = ReadSharedMemoryError();
            if (outerIsFallback)
            {
                CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, _ => inside = ReadSharedMemoryError());
            }
            else
            {
                CSharpKernelRunner.RunAsManagedFallback(1, 1, 1, 1, 1, 1, _ => inside = ReadSharedMemoryError());
            }

            after = ReadSharedMemoryError();
        }

        if (outerIsFallback)
        {
            CSharpKernelRunner.RunAsManagedFallback(1, 1, 1, 1, 1, 1, Outer);
        }
        else
        {
            CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, Outer);
        }

        Assert.Equal(outerIsFallback, before.Contains("file-local", StringComparison.Ordinal));
        Assert.Equal(!outerIsFallback, inside.Contains("file-local", StringComparison.Ordinal));
        Assert.Equal(before, after);
    }

    // The type argument of the generic constructor that the caller is in is part of the key of its shared memory
    // mutant: BeginCSharpExecution keeps the salt of the caller; EndCSharpExecution does not give it back
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CSharpRun_InsideATypeKeyScope_HasNoSaltAndGivesTheOuterOneBack()
    {
        var previous = ManagedGpuContext.BeginTypeKeyScope<int>();
        try
        {
            var outer = ReadTypeKeySalt();
            var inside = ulong.MaxValue;

            CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, _ => inside = ReadTypeKeySalt());

            Assert.NotEqual(0ul, outer);
            Assert.Equal(0ul, inside);
            Assert.Equal(outer, ReadTypeKeySalt());
        }
        finally
        {
            ManagedGpuContext.EndTypeKeyScope(previous, 0);
        }
    }

    // The salt is internal to the runtime: entering a scope returns the one it replaces
    private static ulong ReadTypeKeySalt()
    {
        var salt = ManagedGpuContext.BeginTypeKeyScope<int>();
        return ManagedGpuContext.EndTypeKeyScope(salt, salt);
    }

    // The block state holds the shared memory of the interrupted launch: the C# execution must not see it, and the
    // launch must find it again
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CSharpRun_InsideALaunchWithABlockState_HasItsOwnAndGivesTheOuterOneBack()
    {
        var outer = ManagedStackRunner.BlockStateOfThisThread;
        object? inside = null;

        CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, _ => inside = ManagedStackRunner.BlockStateOfThisThread);

        Assert.NotNull(inside);
        Assert.NotSame(outer, inside);
        Assert.Same(outer, ManagedStackRunner.BlockStateOfThisThread);
    }

    // Inside the C# execution the stack thread of the outer launch is out of reach, so a barrier fails there instead of
    // waiting for the outer block. After it the barrier of the outer launch works
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CSharpRun_InsideAStackThread_BarrierFailsInsideAndWaitsForTheBlockAfterwards()
    {
        const int threads = 2;
        var failures = new Exception?[threads];
        var arrived = new bool[threads];
        var sawEveryThread = new bool[threads];

        ManagedStackRunner.Run(1, 1, 1, threads, 1, 1, 0, "Test.CSharpInsideStack", reachesWarpCollective: false, tid =>
        {
            CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, _ =>
                failures[tid] = Record.Exception(
                    static () => ManagedGpuContext.__curius_stack_block_barrier("Test(1,1)")));
            arrived[tid] = true;
            ManagedGpuContext.__curius_stack_block_barrier("Test(2,1)");
            sawEveryThread[tid] = arrived[0] && arrived[1];
        });

        Assert.All(failures, static failure => Assert.IsType<InvalidOperationException>(failure));
        Assert.Equal([true, true], sawEveryThread);
    }

    // Shared memory throws in a C# execution. The inner launch is a managed one and declares shared memory in a generic
    // constructor, so it fails if the mode of the outer launch is still on
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_InnerLaunchDeclaresSharedMemoryInsideCSharpExecution_InnerLaunchGivesItsValues()
    {
        var values = new int[8];

        using (GpuExecution.Use(KernelExecution.CSharp))
        {
            NestedOuterKernels.LaunchModeOuterKernel(values, gridDimX: 2, blockDimX: 4);
        }

        Assert.Equal([77, 11], NestedModeHelper.Salted);
        Assert.Equal([4200, 4200, 4200, 4200, 4210, 4210, 4210, 4210], values);
    }

    // Three launches, each inside the one before and with a grid of its own. The host has no context after the first
    // one: an inner launch must not replace what the outer launch saved
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_ThreeLevelsDeep_EachLevelKeepsItsCoordinatesAndTheHostHasNone()
    {
        ResetContext();
        var values = new int[8];

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            NestedOuterKernels.LaunchFirstLevelKernel(values, gridDimX: 2, blockDimX: 4);
        }

        var contextAfter = ReadContext();
        ResetContext();
        Assert.Equal([4200, 4200, 4200, 4200, 4210, 4210, 4210, 4210], values);
        Assert.Equal([2300, 2300, 2310, 2310, 2320, 2320], NestedSecondLevelHelper.Values);
        Assert.Equal([1001, 1002, 1003, 1004, 1005, 1006, 1007, 1000], NestedThirdLevelHelper.InnerValues);
        Assert.Equal((false, default(GpuThreadContext), false, false), contextAfter);
    }

    // A launch is not a C# execution, whatever the launch it interrupted was: the C# execution of the caller is off for
    // the grid and comes back with the rest of the context
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Grid_BeginsInsideCSharpExecution_IsNotOneAndGivesTheModeBack()
    {
        bool before = false;
        bool during = true;
        bool after = false;
        bool activeAfter = false;

        CSharpKernelRunner.Run(1, 1, 1, 1, 1, 1, _ =>
        {
            before = ManagedThreadContext.IsCSharpExecution;
            ManagedGpuContext.InitializeGrid(1);
            during = ManagedThreadContext.IsCSharpExecution;
            ManagedGpuContext.EndGrid();
            after = ManagedThreadContext.IsCSharpExecution;
            activeAfter = ManagedGpuContext.IsActive;
        });

        Assert.True(before);
        Assert.False(during);
        Assert.True(after);
        Assert.True(activeAfter);
    }

    // The managed path runs a kernel it cannot generate as C#. Only the error message tells that mode from a C#
    // execution the user asked for, so the message shows whether the mode came back
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Grid_BeginsInsideAManagedFallback_GivesTheFallbackModeBack()
    {
        string before = "";
        string after = "";

        CSharpKernelRunner.RunAsManagedFallback(1, 1, 1, 1, 1, 1, _ =>
        {
            before = ReadSharedMemoryError();
            ManagedGpuContext.InitializeGrid(1);
            ManagedGpuContext.EndGrid();
            after = ReadSharedMemoryError();
        });

        Assert.Contains("file-local", before, StringComparison.Ordinal);
        Assert.Equal(before, after);
    }

    // Without a kernel: a launch that changes every member of the context gives each one back
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void EndGrid_AfterAGridThatChangedTheContext_GivesBackEveryMemberOfTheCaller()
    {
        ManagedThreadContext.Set(s_caller);
        ManagedGpuContext.GridSyncRequested = true;
        ManagedGpuContext.BlockBarrierRequested = true;
        try
        {
            ManagedGpuContext.InitializeGrid(1);
            ManagedThreadContext.Set(s_launch);
            ManagedGpuContext.GridSyncRequested = false;
            ManagedGpuContext.BlockBarrierRequested = false;
            ManagedGpuContext.EndGrid();

            Assert.Equal((true, s_caller, true, true), ReadContext());
        }
        finally
        {
            ResetContext();
        }
    }

    // A caller with no context (the usual launch) has none afterwards, whatever the grid left behind
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void EndGrid_CallerWithoutContext_LeavesTheThreadInactive()
    {
        ResetContext();
        try
        {
            ManagedGpuContext.InitializeGrid(1);
            ManagedThreadContext.Set(s_launch);
            ManagedGpuContext.GridSyncRequested = true;
            ManagedGpuContext.BlockBarrierRequested = true;
            ManagedGpuContext.EndGrid();

            Assert.Equal((false, default(GpuThreadContext), false, false), ReadContext());
        }
        finally
        {
            ResetContext();
        }
    }

    // The scheduler of the stack launcher takes the block dimensions for the warp rendezvous and ends the grid, which
    // gives the context of the caller back; the launcher no longer clears it after that
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_LaunchReachesAWarpCollective_GivesBackEveryMemberOfTheCaller()
    {
        ManagedThreadContext.Set(s_caller);
        ManagedGpuContext.GridSyncRequested = true;
        ManagedGpuContext.BlockBarrierRequested = true;
        try
        {
            ManagedStackRunner.Run(1, 1, 1, 2, 1, 1, 0, "Test.NestedWarp", reachesWarpCollective: true, _ =>
            {
                ManagedGpuContext.__curius_stack_warp_begin(2);
                ManagedGpuContext.__curius_stack_warp_syncwarp(0, 0, "Test(1,1)", 0, 0x3u);
            });

            Assert.Equal((true, s_caller, true, true), ReadContext());
        }
        finally
        {
            ResetContext();
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_CallerWithoutContext_LeavesTheThreadInactive()
    {
        ResetContext();
        try
        {
            ManagedStackRunner.Run(1, 1, 1, 2, 1, 1, 0, "Test.NestedWarpClean", reachesWarpCollective: true, _ =>
            {
                ManagedGpuContext.__curius_stack_warp_begin(2);
                ManagedGpuContext.__curius_stack_warp_syncwarp(0, 0, "Test(1,1)", 0, 0x3u);
            });

            Assert.Equal((false, default(GpuThreadContext), false, false), ReadContext());
        }
        finally
        {
            ResetContext();
        }
    }

    private static string ReadSharedMemoryError() =>
        Assert.Throws<CSharpExecutionUnsupportedException>(static () => { _ = new SharedMemory<int>(1); }).Message;

    private static (bool IsActive, GpuThreadContext Coordinates, bool GridSync, bool BlockBarrier) ReadContext() => (
        ManagedGpuContext.IsActive,
        new GpuThreadContext(
            ManagedGpuContext.ThreadIdxX, ManagedGpuContext.ThreadIdxY, ManagedGpuContext.ThreadIdxZ,
            ManagedGpuContext.BlockIdxX, ManagedGpuContext.BlockIdxY, ManagedGpuContext.BlockIdxZ,
            ManagedGpuContext.BlockDimX, ManagedGpuContext.BlockDimY, ManagedGpuContext.BlockDimZ,
            ManagedGpuContext.GridDimX, ManagedGpuContext.GridDimY, ManagedGpuContext.GridDimZ),
        ManagedGpuContext.GridSyncRequested,
        ManagedGpuContext.BlockBarrierRequested);

    private static void ResetContext()
    {
        ManagedThreadContext.Set(default);
        ManagedThreadContext.Clear();
        ManagedGpuContext.GridSyncRequested = false;
        ManagedGpuContext.BlockBarrierRequested = false;
    }
}
