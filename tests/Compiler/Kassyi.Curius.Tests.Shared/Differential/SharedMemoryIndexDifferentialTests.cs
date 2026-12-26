#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An index outside a <see cref="Kassyi.Curius.Core.SharedMemory{T}"/> throws <see cref="IndexOutOfRangeException"/> on
/// the CPU paths, whatever holds the handle, and an index inside it gives the element on every path (#718 (Array and
/// span bounds are not checked as in C#)).
/// </summary>
/// <remarks>
/// C# cannot run a shared memory by itself, so the expected values are written here. CUDA does not check the index: the
/// cases outside the memory run on the CPU paths.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.Boundary)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class SharedMemoryIndexDifferentialTests
{
    private const int Count = SharedMemoryIndexDifferentialKernels.Count;

    // Room for the memory of DynamicReadKernel and SmallerAgainKernel
    private const uint SharedMemBytes = 256;

    private static readonly DiffLaunch<int[], int[], int>[] s_launches =
    [
        SharedMemoryIndexDifferentialKernels.LaunchReadKernel,
        SharedMemoryIndexDifferentialKernels.LaunchDynamicReadKernel,
        SharedMemoryIndexDifferentialKernels.LaunchParameterReadKernel,
        SharedMemoryIndexDifferentialKernels.LaunchRefParameterReadKernel,
        SharedMemoryIndexDifferentialKernels.LaunchFieldReadKernel,
        SharedMemoryIndexDifferentialKernels.LaunchReturnedReadKernel,
        SharedMemoryIndexDifferentialKernels.LaunchRefElementKernel,
        SharedMemoryIndexDifferentialKernels.LaunchCompoundKernel,
        SharedMemoryIndexDifferentialKernels.LaunchStoreThenCallKernel,
        SharedMemoryIndexDifferentialKernels.LaunchSmallerAgainKernel,
    ];

    // 2^32 wraps to a valid index in a 32-bit address computation of 4-byte elements: 1 << 30
    private static readonly int[] s_indices = [0, Count - 1, Count, -1, 1 << 30, int.MinValue];

    internal static readonly DifferentialCase[] s_cases =
    [
        .. s_launches.SelectMany(static launch => s_indices.Select(index => Create(launch, index))),
    ];

    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => ShortName(c.Name))];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void SharedMemoryIndex_InsideAndOutside_GivesTheElementOrThrows(string caseName) =>
        DifferentialRunner.Run(s_cases.Single(c => ShortName(c.Name) == caseName));

    // SharedMemoryIndexDifferentialKernels.ReadKernel.4 -> ReadKernel.4
    private static string ShortName(string name) => name[(nameof(SharedMemoryIndexDifferentialKernels).Length + 1)..];

    private static DifferentialCase Create(DiffLaunch<int[], int[], int> launch, int index)
    {
        bool isInside = index is >= 0 and < Count;
        string kernel = launch.Method.Name["Launch".Length..];
        bool callsNote = kernel == nameof(SharedMemoryIndexDifferentialKernels.StoreThenCallKernel);
        return new DifferentialCase($"{nameof(SharedMemoryIndexDifferentialKernels)}.{kernel}.{index}")
        {
            SkippedPaths = isInside
                ? null
                : new Dictionary<DiffPath, string>
                {
                    [DiffPath.Cuda] = "CUDA does not check the index of a SharedMemory<T>",
                },
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0],
            ExpectedException = (_, _) => isInside ? null : ExceptionPolicy.For<IndexOutOfRangeException>(),
            Inputs = (_, _) => new DiffBuffers()
                .In("o", new[] { -1, -1 }, OutputPolicy.Exact)
                .In("index", new[] { index }, readOnly: true),
            Launch = (b, s) => launch(
                b.Get<int>("o"),
                b.Get<int>("index"),
                Count,
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, SharedMemBytes, default, default),
            Reference = (b, _) =>
            {
                if (isInside)
                {
                    b.Get<int>("o")[0] = callsNote ? 30 : (index + 1) * 10;
                    b.Get<int>("o")[1] = callsNote ? 7 : -1;
                }
            },
        };
    }
}
