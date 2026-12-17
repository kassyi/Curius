using System;
using Kassyi.GSharp.Core;

namespace StructMemberRepro
{
    public struct MacroValue
    {
        public int V;

        [GpuOperatorMacro(typeof(MacroOps), nameof(MacroOps.Add))]
        public static MacroValue operator +(MacroValue left, MacroValue right) => throw new GpuOnlyException();
    }

    public static partial class MacroOps
    {
        [GpuDeviceFunction]
        public static void Add(out MacroValue result, MacroValue left, MacroValue right)
        {
            result = new MacroValue { V = left.V + right.V };
        }
    }

    file struct LocalGuard : IDisposable
    {
        public int X;

        public void Dispose()
        {
            var a = new MacroValue { V = X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct WritableGuard : IDisposable
    {
        public int X;

        public void Dispose()
        {
            var a = new MacroValue { V = X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct PrivateCallGuard : IDisposable
    {
        public int X;

        private void Reset() => X = 0;

        public void Dispose()
        {
            Reset();
            var a = new MacroValue { V = X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct PlainGuard : IDisposable
    {
        public int X;

        public void Dispose()
        {
            X = 0;
        }
    }

    public static partial class FileLocalKernels
    {
        [GpuKernel]
        public static void Run(int[] data)
        {
            using var g = new LocalGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }

        [GpuKernel]
        public static void RunStatement(int[] data)
        {
            using (var g = new LocalGuard { X = data[ThreadIndex.X] })
            {
                data[ThreadIndex.X] = g.X;
            }
        }

        [GpuKernel]
        public static void RunExplicit(int[] data)
        {
            var g = new LocalGuard { X = data[ThreadIndex.X] };
            g.Dispose();
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class WritableKernels
    {
        [GpuKernel]
        public static void Run(int[] data)
        {
            using var g = new WritableGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }

        [GpuKernel]
        public static void RunOnValue(int[] data)
        {
            Make(data[ThreadIndex.X]).Dispose();
        }

        [GpuDeviceFunction]
        private static WritableGuard Make(int x) => new WritableGuard { X = x };
    }

    public static partial class PrivateCallKernels
    {
        [GpuKernel]
        public static void Run(int[] data)
        {
            using var g = new PrivateCallGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class PlainKernels
    {
        [GpuKernel]
        public static void Run(int[] data)
        {
            using var g = new PlainGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }
}
