using System;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.TestCases.Runtime;

// A raw pointer carries no length, so it must not become a kernel array argument without one (CS0029 on each line)
public static class ArrayProxyConversionCases
{
    public static CuriusArrayProxy FromPointer(IntPtr pointer)
    {
        CuriusArrayProxy proxy = pointer;
        return proxy;
    }

    public static CuriusArrayProxy FromZero() => IntPtr.Zero;
}
