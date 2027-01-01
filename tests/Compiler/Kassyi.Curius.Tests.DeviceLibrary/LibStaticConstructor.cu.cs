using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>Counts the initializations of <see cref="LibStaticConstructor"/> without starting one.</summary>
public static class LibStaticConstructorLog
{
    /// <summary>The number of times that the static constructor ran.</summary>
    public static int Count;

    /// <summary>The number of times that the static constructor of <see cref="LibBlockConstructor"/> ran.</summary>
    public static int BlockCount;
}

/// <summary>
/// A class with an explicit static constructor, whose device function kernels of another assembly call.
/// </summary>
public static partial class LibStaticConstructor
{
    static LibStaticConstructor() => LibStaticConstructorLog.Count++;

    /// <summary>Reads an element. The keyword as a parameter name must survive in the generated methods.</summary>
    [GpuDeviceFunction]
    public static int Load(int[] values, int @event) => values[@event] + 1;
}

/// <summary>Device functions in an extension block of a class without static initialization.</summary>
public static partial class LibBlockPlain
{
    extension(int)
    {
        /// <summary>Reads an element: a function with a managed version.</summary>
        [GpuDeviceFunction]
        public static int LoadPlain(int[] values, int index) => values[index] + 1;

        /// <summary>Waits at a barrier: a function with a stack form.</summary>
        [GpuDeviceFunction]
        public static int WaitPlain(int value)
        {
            Gpu.SyncThreads();
            return value + 1;
        }
    }
}

/// <summary>Device functions in an extension block of a class with a static field initializer only.</summary>
public static partial class LibBlockInitializer
{
    /// <summary>The value that the initialization of the class makes.</summary>
    public static readonly int[] Values = [1];

    extension(int)
    {
        /// <summary>Reads an element: a function with a managed version.</summary>
        [GpuDeviceFunction]
        public static int LoadInitializer(int[] values, int index) => values[index] + 2;

        /// <summary>Waits at a barrier: a function with a stack form.</summary>
        [GpuDeviceFunction]
        public static int WaitInitializer(int value)
        {
            Gpu.SyncThreads();
            return value + 2;
        }
    }
}

/// <summary>Device functions in an extension block of a class with an explicit static constructor.</summary>
public static partial class LibBlockConstructor
{
    static LibBlockConstructor() => LibStaticConstructorLog.BlockCount++;

    extension(int)
    {
        /// <summary>Reads an element: a function with a managed version.</summary>
        [GpuDeviceFunction]
        public static int LoadConstructor(int[] values, int index) => values[index] + 3;

        /// <summary>Waits at a barrier: a function with a stack form.</summary>
        [GpuDeviceFunction]
        public static int WaitConstructor(int value)
        {
            Gpu.SyncThreads();
            return value + 3;
        }
    }
}
