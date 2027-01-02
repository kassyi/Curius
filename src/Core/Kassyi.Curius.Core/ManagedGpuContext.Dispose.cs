using System.ComponentModel;

namespace Kassyi.Curius.Core;

public static partial class ManagedGpuContext
{
    /// <summary>
    /// Disposes a resource in place, as the end of a <c>using</c> does: runs its implementation of
    /// <see cref="IDisposable.Dispose"/>, an explicit one too, without boxing it. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the resource.</typeparam>
    /// <param name="resource">The variable that holds the resource.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_dispose_in_place<T>(ref T resource)
        where T : struct, IDisposable, allows ref struct =>
        resource.Dispose();
}
