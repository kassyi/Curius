#nullable enable
#pragma warning disable CA1822, CS9113, SA1402, SA1600, SA1611, SA1615 // One file goes into each case; its public types stand for documented ones of Curius
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;

// The kernels of a case as plain C#, without Curius: this file declares the few types a case needs. A type or member it
// does not declare is an error of the C# compiler, so a kernel that needs more has no expected value, never a wrong one.
namespace Kassyi.Curius.Runtime
{
}

namespace Kassyi.Curius.Core
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GpuKernelAttribute : Attribute;

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GpuDeviceFunctionAttribute : Attribute;

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GpuInlineAttribute : Attribute;

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GpuNoInlineAttribute : Attribute;

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GpuOperatorMacroAttribute(Type targetType, string targetMethod) : Attribute;

    /// <summary>Ends a kernel whose result plain C# does not give.</summary>
    public sealed class CSharpExecutionUnsupportedException(string message) : InvalidOperationException(message);

    public static class ThreadIndex
    {
        public static int X => OracleBlock.Lane.Thread.X;

        public static int Y => OracleBlock.Lane.Thread.Y;

        public static int Z => OracleBlock.Lane.Thread.Z;
    }

    public static class BlockIndex
    {
        public static int X => OracleBlock.Lane.Block.Index.X;

        public static int Y => OracleBlock.Lane.Block.Index.Y;

        public static int Z => OracleBlock.Lane.Block.Index.Z;
    }

    public static class BlockDimension
    {
        public static int X => OracleBlock.Lane.Block.Size.X;

        public static int Y => OracleBlock.Lane.Block.Size.Y;

        public static int Z => OracleBlock.Lane.Block.Size.Z;
    }

    public static class GridDimension
    {
        public static int X => OracleBlock.Lane.Block.Grid.X;

        public static int Y => OracleBlock.Lane.Block.Grid.Y;

        public static int Z => OracleBlock.Lane.Block.Grid.Z;
    }

    public static class Gpu
    {
        public static void SyncThreads() => OracleBlock.Lane.Meet(warp: -1, mask: 0, call: string.Empty, value: null);
    }

    public static class Warp
    {
        private static readonly bool s_isOptimized =
            typeof(Warp).Assembly.GetCustomAttribute<DebuggableAttribute>() is not { IsJITOptimizerDisabled: true };

        // C# does not say which threads run together
        public static uint ActiveMask() => throw OracleBlock.Unsupported("Warp.ActiveMask has no value in C#");

        public static int ShuffleSync(uint mask, int value, int lane) => Shuffle(mask, value, lane);

        public static uint ShuffleSync(uint mask, uint value, int lane) => Shuffle(mask, value, lane);

        public static float ShuffleSync(uint mask, float value, int lane) => Shuffle(mask, value, lane);

        private static T Shuffle<T>(uint mask, T value, int lane)
            where T : struct
        {
            var values = Exchange(mask, value);
            return lane is >= 0 and < 32 && values[lane] is T result
                ? result
                : throw OracleBlock.Unsupported(lane is >= 0 and < 32 && (mask >> lane & 1) != 0
                    ? $"the lane {lane} has ended or is not in the block"
                    : $"the lane {lane} is not in the mask 0x{mask:X8}");
        }

        private static object?[] Exchange(uint mask, object value)
        {
            var lane = OracleBlock.Lane;
            return (mask >> (lane.Number % 32) & 1) != 0
                ? lane.Meet(lane.Number / 32, mask, PlaceOfCall(), value)
                : throw OracleBlock.Unsupported($"the calling lane is not in the mask 0x{mask:X8}");
        }

        // The lanes of a mask meet only in the same call of the source, reached through the same calls. A line number
        // does not tell two calls on one line apart. Optimized code changes while it runs (tiers, inlining): lanes at the
        // same call would then have different stacks
        private static string PlaceOfCall()
        {
            if (s_isOptimized)
            {
                throw OracleBlock.Unsupported("the C# run needs a build with <Optimize>false</Optimize>");
            }

            var place = new System.Text.StringBuilder();
            foreach (var frame in new StackTrace().GetFrames())
            {
                place.Append(CultureInfo.InvariantCulture, $"{frame.GetMethod()?.MetadataToken}:{frame.GetILOffset()} ");
            }

            return place.ToString();
        }
    }

    /// <summary>
    /// Runs the threads of one block in turn: one thread runs until it waits or ends, then the next one. The threads meet
    /// at a barrier or a warp operation when nothing else can run.
    /// </summary>
    public sealed class OracleBlock((int X, int Y, int Z) index, (int X, int Y, int Z) size, (int X, int Y, int Z) grid)
    {
        [ThreadStatic]
        private static OracleLane? t_lane;

        private readonly SemaphoreSlim _turnEnded = new(0);

        /// <summary>Whether the threads take their turns from the last one to the first.</summary>
        public static bool Reverse { get; set; }

        /// <summary>Why the last run has no result, even when the case caught the exception.</summary>
        public static string? Reason { get; set; }

        /// <summary>The number of launches, the refused ones included.</summary>
        public static int Launches { get; set; }

        public static OracleLane Lane => t_lane ?? throw Unsupported("a kernel API was called outside a kernel");

        public (int X, int Y, int Z) Index => index;

        public (int X, int Y, int Z) Size => size;

        public (int X, int Y, int Z) Grid => grid;

        public bool IsStopped { get; private set; }

        public static CSharpExecutionUnsupportedException Unsupported(string reason)
        {
            Reason ??= reason;
            return new CSharpExecutionUnsupportedException(reason);
        }

        /// <summary>Runs the kernel for every thread of the grid, one block after another, also after a block failed.</summary>
        public static void Launch(Action kernel, (long X, long Y, long Z) grid, (long X, long Y, long Z) size)
        {
            Launches++;

            // The limits of every GPU, which the runtime checks before any launch
            var blockCount = Dimensions(grid, (int.MaxValue, 65535, 65535));
            var blockSize = Dimensions(size, (1024, 1024, 64));
            if (blockSize.X * blockSize.Y * blockSize.Z > 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(size), "A block has at most 1024 threads.");
            }

            long blocks = (long)blockCount.X * blockCount.Y * blockCount.Z;
            Exception? error = null;
            for (long i = 0; i < blocks; i++)
            {
                long block = Reverse ? blocks - 1 - i : i;
                long row = block / blockCount.X;
                var index = ((int)(block % blockCount.X), (int)(row % blockCount.Y), (int)(row / blockCount.Y));
                if (new OracleBlock(index, blockSize, blockCount).Run(kernel) is { } thrown)
                {
                    error = First(error, thrown);
                }
            }

            if (error is not null)
            {
                ExceptionDispatchInfo.Throw(error);
            }
        }

        public void EndTurn() => _turnEnded.Release();

        private static (int X, int Y, int Z) Dimensions((long X, long Y, long Z) size, (int X, int Y, int Z) limit) =>
            size is { X: > 0, Y: > 0, Z: > 0 } && size.X <= limit.X && size.Y <= limit.Y && size.Z <= limit.Z
                ? ((int)size.X, (int)size.Y, (int)size.Z)
                : throw new ArgumentOutOfRangeException(nameof(size));

        // Which of several failing threads a launch reports is not fixed
        private static Exception First(Exception? error, Exception thrown) =>
            error is null || error.GetType() == thrown.GetType()
                ? error ?? thrown
                : throw Unsupported("the threads throw different exceptions");

        private Exception? Run(Action kernel)
        {
            int count = size.X * size.Y * size.Z;
            var lanes = new OracleLane[count];
            for (int i = 0; i < count; i++)
            {
                var lane = new OracleLane(this, i, (i % size.X, i / size.X % size.Y, i / size.X / size.Y));
                lanes[i] = lane;
                new Thread(() =>
                {
                    t_lane = lane;
                    lane.Run(kernel);
                })
                { IsBackground = true }.Start();
            }

            try
            {
                var error = RunTurns(lanes);
                return Reason is { } reason ? throw Unsupported(reason) : error;
            }
            finally
            {
                // The threads that still wait end here, so that none outlives its launch
                IsStopped = true;
                foreach (var lane in lanes)
                {
                    if (!lane.IsDone)
                    {
                        TakeTurn(lane);
                    }
                }
            }
        }

        private Exception? RunTurns(OracleLane[] lanes)
        {
            do
            {
                for (int i = 0; i < lanes.Length; i++)
                {
                    var lane = lanes[Reverse ? lanes.Length - 1 - i : i];
                    if (lane is { IsDone: false, IsWaiting: false })
                    {
                        TakeTurn(lane);
                    }
                }
            }
            while (LetMeet(lanes));

            Exception? error = null;
            bool isWaiting = false;
            foreach (var lane in lanes)
            {
                isWaiting |= !lane.IsDone;
                if (lane.Error is { } thrown)
                {
                    error = First(error, thrown);
                }
            }

            return isWaiting ? throw Unsupported("the threads do not all reach the same barrier") : error;
        }

        private void TakeTurn(OracleLane lane)
        {
            lane.Turn.Release();
            _turnEnded.Wait();
        }

        // Every thread waits or has ended. A block barrier does not count the threads that an exception ended
        private static bool LetMeet(OracleLane[] lanes)
        {
            bool isAnyFree = false;
            int failed = 0;
            foreach (var lane in lanes)
            {
                failed += lane.Error is null ? 0 : 1;
            }

            foreach (var first in lanes)
            {
                if (!first.IsWaiting)
                {
                    continue;
                }

                var group = new List<OracleLane>();
                foreach (var lane in lanes)
                {
                    if (lane.IsWaiting && lane.Place == first.Place)
                    {
                        group.Add(lane);
                    }
                }

                var (warp, mask, _) = first.Place;
                if (group.Count != (warp < 0 ? lanes.Length - failed : CountLeft(lanes, warp, mask)))
                {
                    continue;
                }

                var values = new object?[32];
                foreach (var lane in group)
                {
                    values[lane.Number % 32] = lane.Value;
                }

                foreach (var lane in group)
                {
                    lane.Leave(values);
                }

                isAnyFree = true;
            }

            return isAnyFree;
        }

        // A mask may name lanes that the block does not have or that have ended: nobody waits for them
        private static int CountLeft(OracleLane[] lanes, int warp, uint mask)
        {
            int count = 0;
            for (int i = warp * 32; i < lanes.Length && i < (warp + 1) * 32; i++)
            {
                count += !lanes[i].IsDone && (mask >> (i % 32) & 1) != 0 ? 1 : 0;
            }

            return count;
        }
    }

    /// <summary>One GPU thread.</summary>
    public sealed class OracleLane(OracleBlock block, int number, (int X, int Y, int Z) thread)
    {
        private object?[] _values = [];

        public OracleBlock Block => block;

        public int Number => number;

        public (int X, int Y, int Z) Thread => thread;

        public SemaphoreSlim Turn { get; } = new(0);

        public bool IsDone { get; private set; }

        public bool IsWaiting { get; private set; }

        public (int Warp, uint Mask, string Call) Place { get; private set; }

        public object? Value { get; private set; }

        public Exception? Error { get; private set; }

        public void Run(Action kernel)
        {
            Turn.Wait();
            try
            {
                if (!block.IsStopped)
                {
                    kernel();
                }
            }
            catch (OperationCanceledException) when (block.IsStopped)
            {
                // Another thread ended the launch
            }
            catch (Exception ex)
            {
                Error = ex;
            }

            IsDone = true;
            block.EndTurn();
        }

        /// <summary>
        /// Waits for the threads of <paramref name="mask"/> in the same <paramref name="call"/>, or for those of the block
        /// when <paramref name="warp"/> is -1.
        /// </summary>
        public object?[] Meet(int warp, uint mask, string call, object? value)
        {
            if (block.IsStopped)
            {
                throw new OperationCanceledException();
            }

            Place = (warp, mask, call);
            Value = value;
            IsWaiting = true;
            block.EndTurn();
            Turn.Wait();
            return block.IsStopped ? throw new OperationCanceledException() : _values;
        }

        public void Leave(object?[] values)
        {
            _values = values;
            IsWaiting = false;
        }
    }
}
