// ReSharper disable All
using System;
using Kassyi.Curius.Core;

namespace @event
{
    /// <summary>
    /// An exception type whose namespace is spelled like a C# keyword, so its CLR name is <c>event.Name</c>.
    /// </summary>
    public sealed class ThrowKeywordNamespaceException : Exception
    {
        public ThrowKeywordNamespaceException(string message)
            : base(message)
        {
        }
    }
}

namespace Kassyi.Curius.Tests.Shared.Core
{
    /// <summary>
    /// The kernel of <see cref="ThrowTests"/> that throws a type from a namespace named like a keyword.
    /// </summary>
    [SkipSnapshotConsistency(
        "Covered by ThrowTests; the exception type is declared here so that the file compiles alone")]
    public static partial class ThrowKeywordNamespaceKernels
    {
        [GpuKernel]
        public static void KeywordNamespaceTypeKernel(int[] outs, int fail)
        {
            outs[0] = 1;
            if (fail != 0)
            {
                throw new @event.ThrowKeywordNamespaceException("keyword namespace");
            }

            outs[1] = 2;
        }
    }
}
