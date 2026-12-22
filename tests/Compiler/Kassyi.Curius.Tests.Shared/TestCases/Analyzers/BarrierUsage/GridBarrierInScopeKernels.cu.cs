using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

// Gpu.SyncGrid in a using or fixed statement and in the scope of a using declaration, which the CPU state machine does
// not split (CURI0062); the same call where it is split or reported elsewhere (no CURI0062)
public static unsafe partial class GridBarrierInScopeKernels
{
    public struct Scope : IDisposable
    {
        public int Tag;

        public void Dispose()
        {
        }
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void UsingStatementKernel(int[] data)
    {
        using (Scope scope = new Scope { Tag = 1 })
        {
            Gpu.SyncGrid();
            data[ThreadIndex.X] = scope.Tag;
        }
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void UsingDeclarationKernel(int[] data)
    {
        using Scope scope = new Scope { Tag = 1 };
        Gpu.SyncGrid();
        data[ThreadIndex.X] = scope.Tag;
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void FixedStatementKernel(int[] data)
    {
        fixed (int* p = data)
        {
            Gpu.SyncGrid();
            data[ThreadIndex.X] = 2;
        }
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void FastModeInUsingKernel(int[] data)
    {
        using (Scope scope = new Scope { Tag = 1 })
        {
            Gpu.SyncGrid(GridSyncMode.Fast);
            data[ThreadIndex.X] = scope.Tag;
        }
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void BodyInUsingKernel(int[] data)
    {
        using (Scope scope = new Scope { Tag = 1 })
        {
            Gpu.SyncGrid(() => { data[0] = scope.Tag; });
        }
    }

    // A nested block moves its statements into the enclosing block, so a using declaration after the call is in scope
    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void NestedBlockUsingDeclarationKernel(int[] data)
    {
        {
            Gpu.SyncGrid();
            using Scope scope = new Scope { Tag = 1 };
            data[ThreadIndex.X] = scope.Tag;
        }
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Happy Path")]
    public static void BeforeUsingDeclarationKernel(int[] data)
    {
        Gpu.SyncGrid();
        using Scope scope = new Scope { Tag = 1 };
        data[ThreadIndex.X] = scope.Tag;
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Happy Path")]
    public static void AfterUsingStatementKernel(int[] data)
    {
        using (Scope scope = new Scope { Tag = 1 })
        {
            data[ThreadIndex.X] = scope.Tag;
        }

        Gpu.SyncGrid();
        data[ThreadIndex.X] += 1;
    }

    // The barrier is the call itself, outside the body, so the using declaration of the body does not hold it
    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Happy Path")]
    public static void UsingInBodyKernel(int[] data)
    {
        Gpu.SyncGrid(() =>
        {
            using Scope scope = new Scope { Tag = 1 };
            data[0] = scope.Tag;
        });
    }

    // A jump back across the barrier runs correctly on every path
    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Happy Path")]
    public static void GotoAcrossBarrierKernel(int[] data, int n)
    {
        int i = 0;
    again:
        data[ThreadIndex.X] += i;
        Gpu.SyncGrid();
        if (++i < n)
        {
            goto again;
        }
    }

    // A barrier in a lambda is CURI0037, which is not repeated for the using that holds the lambda
    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void LambdaInUsingKernel(int[] data)
    {
        using (Scope scope = new Scope { Tag = 1 })
        {
            Action barrier = () => Gpu.SyncGrid();
            barrier();
            data[ThreadIndex.X] = scope.Tag;
        }
    }

    // A device function that reaches the barrier is CURI0003 in a using, as before
    [GpuDeviceFunction]
    public static void GridBarrier() => Gpu.SyncGrid();

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void DeviceFunctionInUsingKernel(int[] data)
    {
        using (Scope scope = new Scope { Tag = 1 })
        {
            GridBarrier();
            data[ThreadIndex.X] = scope.Tag;
        }
    }

    [GpuDeviceFunction]
    public static void UsingInDeviceFunction(int[] data)
    {
        using Scope scope = new Scope { Tag = 1 };
        Gpu.SyncGrid();
        data[ThreadIndex.X] = scope.Tag;
    }

    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CallsDeviceFunctionKernel(int[] data)
    {
        UsingInDeviceFunction(data);
    }

    // The scope is in the lambda or local function with the barrier: CURI0037 alone, as for the scope around it
    [GpuKernel(Cooperative = true)]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ScopesInLambdaKernel(int[] data)
    {
        Action statement = () =>
        {
            using (Scope scope = new Scope { Tag = 1 })
            {
                Gpu.SyncGrid();
            }
        };
        Action declaration = () =>
        {
            using Scope scope = new Scope { Tag = 1 };
            Gpu.SyncGrid();
        };
        statement();
        declaration();
        Local();

        void Local()
        {
            using Scope scope = new Scope { Tag = 1 };
            Gpu.SyncGrid();
        }
    }
}
