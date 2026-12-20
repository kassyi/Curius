#nullable enable
#pragma warning disable CS8656 // A getter that changes the struct, called from a readonly member: the copy of this is what the cases check
using System;
using Kassyi.Curius.Core;

namespace StructMemberForms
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

    // Forms that the copy of a Dispose writes: a private field, a private auto-property, a public property
    public struct FieldGuard : IDisposable
    {
        public int X;
        private int _scale;

        public void Dispose()
        {
            _scale += 2;
            (_scale, X) = (_scale + 1, X);
            var a = new MacroValue { V = X * _scale };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct AutoPropertyGuard : IDisposable
    {
        public int X;
        private int Tally { get; set; }

        public void Dispose()
        {
            Tally++;
            Tally += X;
            var a = new MacroValue { V = Tally };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct PrivateSetterGuard : IDisposable
    {
        public int X;
        public int Count { get; private set; }

        public void Dispose()
        {
            var a = new MacroValue { V = X + Count };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct OtherVariableGuard : IDisposable
    {
        public int X;
        private int Tally { get; set; }
        private int _scale;

        public void Dispose()
        {
            OtherVariableGuard other = default;
            other.Tally = X;
            other._scale = other.Tally + 1;
            var a = new MacroValue { V = other._scale };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    // Forms that the copy cannot write: each is reported (CURI0134), none reaches the generated file
    public struct FieldKeywordSetterGuard : IDisposable
    {
        public int X;
        private int Scaled { get; set => field = value * 2; }

        public void Dispose()
        {
            Scaled = 3;
            var a = new MacroValue { V = Scaled };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct FieldKeywordCompoundGuard : IDisposable
    {
        public int X;
        private int Scaled { get; set => field = value * 2; }

        public void Dispose()
        {
            Scaled += 1;
            var a = new MacroValue { V = X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct FieldKeywordGetterGuard : IDisposable
    {
        public int X;
        private int Bias { get => field + 100; set; }

        public void Dispose()
        {
            var a = new MacroValue { V = Bias };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct FieldKeywordGetterReadonlyDisposeGuard : IDisposable
    {
        public int X;
        private int Ticks { get => ++field; set; }

        public readonly void Dispose()
        {
            int t = Ticks;
            var a = new MacroValue { V = t };
            MacroValue c;
            c = a + a;
        }
    }

    public struct ComputedPropertyGuard : IDisposable
    {
        public int X;
        private int Twice => X * 2;

        public void Dispose()
        {
            var a = new MacroValue { V = Twice };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct StaticFieldGuard : IDisposable
    {
        public int X;
        private static int s_offset = 3;

        public void Dispose()
        {
            var a = new MacroValue { V = X + s_offset };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct StaticPropertyGuard : IDisposable
    {
        public int X;
        private static int Offset { get; set; }

        public void Dispose()
        {
            var a = new MacroValue { V = X + Offset };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct ConstGuard : IDisposable
    {
        public int X;
        private const int Offset = 3;

        public void Dispose()
        {
            var a = new MacroValue { V = X + Offset };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct IndexerGuard : IDisposable
    {
        public int X;
        private int this[int i] => X + i;

        public void Dispose()
        {
            var a = new MacroValue { V = this[1] };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct ConstructorGuard : IDisposable
    {
        public int X;

        private ConstructorGuard(int x) => X = x;

        public void Dispose()
        {
            var copy = new ConstructorGuard(X);
            var a = new MacroValue { V = copy.X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct RvalueReceiverGuard : IDisposable
    {
        public int X;
        private int Tally { get; set; }

        internal static RvalueReceiverGuard Make(int x) => new RvalueReceiverGuard { X = x, Tally = x };

        public void Dispose()
        {
            var a = new MacroValue { V = Make(X).Tally };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct RvalueFieldReceiverGuard : IDisposable
    {
        public int X;
        private int _scale;

        internal static RvalueFieldReceiverGuard Make(int x) => new RvalueFieldReceiverGuard { X = x, _scale = x };

        public void Dispose()
        {
            var a = new MacroValue { V = Make(X)._scale };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct WithInitializerGuard : IDisposable
    {
        public int X;
        private int Tally { get; set; }

        public void Dispose()
        {
            var other = this with { Tally = 9 };
            var a = new MacroValue { V = other.X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct ObjectInitializerGuard : IDisposable
    {
        public int X;
        private int _scale;

        public void Dispose()
        {
            var other = new ObjectInitializerGuard { _scale = 9 };
            var a = new MacroValue { V = other.X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct ConditionalAccessGuard : IDisposable
    {
        public int X;
        private int Tally { get; set; }

        public void Dispose()
        {
            ConditionalAccessGuard? other = this;
            var a = new MacroValue { V = other?.Tally ?? 0 };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct PrivateSetterWriteGuard : IDisposable
    {
        public int X;
        public int Count { get; private set; }

        public void Dispose()
        {
            Count++;
            var a = new MacroValue { V = X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public struct PrivateMethodGuard : IDisposable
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

    public struct PrivateEventGuard : IDisposable
    {
        public int X;
        private event Action? Done;

        public void Dispose()
        {
            Done?.Invoke();
            var a = new MacroValue { V = X };
            MacroValue c;
            c = a + a;
            X = c.V;
        }
    }

    public static partial class FieldKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new FieldGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class AutoPropertyKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new AutoPropertyGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class PrivateSetterKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new PrivateSetterGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class OtherVariableKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new OtherVariableGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class FieldKeywordSetterKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new FieldKeywordSetterGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class FieldKeywordCompoundKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new FieldKeywordCompoundGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class FieldKeywordGetterKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new FieldKeywordGetterGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class FieldKeywordGetterReadonlyDisposeKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new FieldKeywordGetterReadonlyDisposeGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class ComputedPropertyKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new ComputedPropertyGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class StaticFieldKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new StaticFieldGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class StaticPropertyKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new StaticPropertyGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class ConstKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new ConstGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class IndexerKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new IndexerGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class ConstructorKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new ConstructorGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class RvalueReceiverKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new RvalueReceiverGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class RvalueFieldReceiverKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new RvalueFieldReceiverGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class WithInitializerKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new WithInitializerGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class ObjectInitializerKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new ObjectInitializerGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class ConditionalAccessKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new ConditionalAccessGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class PrivateSetterWriteKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new PrivateSetterWriteGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class PrivateMethodKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new PrivateMethodGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }

    public static partial class PrivateEventKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            using var g = new PrivateEventGuard { X = data[ThreadIndex.X] };
            data[ThreadIndex.X] = g.X;
        }
    }
}
