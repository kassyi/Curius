using System.Diagnostics.CodeAnalysis;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

// A public entry point that takes several big numbers (views and results included) requires all of them to share one
// GpuWorkspace: each workspace has its own stream and memory pool, and nothing orders one stream against another, so
// an operand of another workspace would be read before it is ready or after its memory was reused, with a wrong value
// and no error. Every such entry point calls this check as its first statement, before it queues any work and before the
// CPU fallback branch, so that the refusal has one form on every path. The check is a reference compare; the message
// is built only when it throws.
internal static class WorkspaceChecks
{
    /// <summary>
    /// Throws when two operands belong to different workspaces. An operand without a workspace (<see langword="null"/>:
    /// an empty view, which holds no memory) matches any workspace.
    /// </summary>
    /// <exception cref="ArgumentException">The operands belong to different workspaces.</exception>
    internal static void ThrowIfDifferent(GpuWorkspace? first, string firstName, GpuWorkspace? second,
        string secondName)
    {
        if (Differs(first, second))
        {
            Throw(secondName, firstName, secondName);
        }
    }

    /// <inheritdoc cref="ThrowIfDifferent(GpuWorkspace, string, GpuWorkspace, string)"/>
    internal static void ThrowIfDifferent(GpuWorkspace? first, string firstName, GpuWorkspace? second,
        string secondName, GpuWorkspace? third, string thirdName)
    {
        var expected = first ?? second ?? third;
        if (Differs(expected, first) || Differs(expected, second) || Differs(expected, third))
        {
            var other = Differs(expected, first) ? firstName : Differs(expected, second) ? secondName : thirdName;
            Throw(other, firstName, secondName, thirdName);
        }
    }

    /// <inheritdoc cref="ThrowIfDifferent(GpuWorkspace, string, GpuWorkspace, string)"/>
    internal static void ThrowIfDifferent(GpuWorkspace? first, string firstName, GpuWorkspace? second,
        string secondName, GpuWorkspace? third, string thirdName, GpuWorkspace? fourth, string fourthName)
    {
        var expected = first ?? second ?? third ?? fourth;
        if (Differs(expected, first) || Differs(expected, second) || Differs(expected, third) ||
            Differs(expected, fourth))
        {
            var other = Differs(expected, first) ? firstName
                : Differs(expected, second) ? secondName
                : Differs(expected, third) ? thirdName
                : fourthName;
            Throw(other, firstName, secondName, thirdName, fourthName);
        }
    }

    /// <inheritdoc cref="ThrowIfDifferent(GpuWorkspace, string, GpuWorkspace, string)"/>
    internal static void ThrowIfDifferent(GpuWorkspace? first, string firstName, GpuWorkspace? second,
        string secondName, GpuWorkspace? third, string thirdName, GpuWorkspace? fourth, string fourthName,
        GpuWorkspace? fifth, string fifthName)
    {
        var expected = first ?? second ?? third ?? fourth ?? fifth;
        if (Differs(expected, first) || Differs(expected, second) || Differs(expected, third) ||
            Differs(expected, fourth) || Differs(expected, fifth))
        {
            var other = Differs(expected, first) ? firstName
                : Differs(expected, second) ? secondName
                : Differs(expected, third) ? thirdName
                : Differs(expected, fourth) ? fourthName
                : fifthName;
            Throw(other, firstName, secondName, thirdName, fourthName, fifthName);
        }
    }

    // Both workspaces exist and are not the same instance
    private static bool Differs(GpuWorkspace? expected, GpuWorkspace? actual) =>
        expected is not null && actual is not null && !ReferenceEquals(expected, actual);

    [DoesNotReturn]
    private static void Throw(string paramName, params string[] names) =>
        throw new ArgumentException(
            string.Join(", ", names) + " must belong to the same GpuWorkspace; the operands of one call cannot be " +
            "spread over several workspaces.",
            paramName);
}
