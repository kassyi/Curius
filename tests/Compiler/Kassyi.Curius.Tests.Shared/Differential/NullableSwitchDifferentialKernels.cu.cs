#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential
{
    /// <summary>
    /// Differential kernels for the switch statement on a <c>Nullable&lt;T&gt;</c>: a null goes to <c>case null</c>,
    /// else to <c>default</c>, else past the switch.
    /// </summary>
    public static partial class NullableSwitchDifferentialKernels
    {
        [GpuKernel]
        public static void CasesAndDefaultKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result;
            switch (subject)
            {
                case 1:
                    result = 10;
                    break;
                case 2:
                    result = 20;
                    break;
                case 0:
                    result = 5;
                    break;
                default:
                    result = -1;
                    break;
            }

            dst[t] = result;
        }

        [GpuKernel]
        public static void CaseNullKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result;
            switch (subject)
            {
                case null:
                    result = -100;
                    break;
                case 1:
                    result = 10;
                    break;
                default:
                    result = 7;
                    break;
            }

            dst[t] = result;
        }

        [GpuKernel]
        public static void NeitherDefaultNorNullKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result = -5;
            switch (subject)
            {
                case 1:
                    result = 10;
                    break;
                case 2:
                    result = 20;
                    break;
            }

            dst[t] = result;
        }

        [GpuKernel]
        public static void GotoCaseNullKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result = 0;
            switch (subject)
            {
                case 1:
                    result = 10;
                    goto case null;
                case null:
                    result += 1;
                    break;
                case 2:
                    result = 30;
                    goto default;
                default:
                    result += 99;
                    break;
            }

            dst[t] = result;
        }

        // case null shares a section with a value, and a bool? and a long? subject
        [GpuKernel]
        public static void SharedSectionsKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            bool? flag = (x & 2) == 0 ? null : (x & 4) != 0;
            long? wide = (x & 8) == 0 ? null : (x >> 4) % 3;
            int shared;
            switch (subject)
            {
                case null:
                case 2:
                    shared = 3;
                    break;
                default:
                    shared = 4;
                    break;
            }

            int boolean;
            switch (flag)
            {
                case true:
                    boolean = 1;
                    break;
                case false:
                    boolean = 0;
                    break;
                case null:
                    boolean = 2;
                    break;
                default:
                    boolean = 9;
                    break;
            }

            int wideResult = -1;
            switch (wide)
            {
                case 0:
                    wideResult = 100;
                    break;
                case 1:
                    wideResult = 101;
                    break;
                case null:
                    wideResult = 102;
                    break;
            }

            int col = t * 3;
            dst[col + 0] = shared;
            dst[col + 1] = boolean;
            dst[col + 2] = wideResult;
        }

        /// <summary>A struct that a switch on a nullable value of it can only test against null.</summary>
        public struct SwitchCell
        {
            public int Field;
        }

        [GpuDeviceFunction]
        public static SwitchCell MakeCell(int field)
        {
            SwitchCell cell = default;
            cell.Field = field;
            return cell;
        }

        // The value is not an integer, char, bool or enum: only case null and default can name it, and a C++ switch
        // cannot take it
        [GpuKernel]
        public static void NonIntegerSubjectKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            SwitchCell? cell = (x & 1) == 0 ? null : MakeCell(x);
            double? real = (x & 2) == 0 ? null : x * 0.5;
            float? single = (x & 4) == 0 ? null : x * 0.25f;

            int structResult;
            switch (cell)
            {
                case null:
                    structResult = -100;
                    break;
                default:
                    structResult = 7;
                    break;
            }

            int doubleResult = 3;
            switch (real)
            {
                case null:
                    doubleResult = -200;
                    break;
            }

            int singleResult = 4;
            switch (single)
            {
                default:
                    singleResult = 9;
                    break;
            }

            int col = t * 3;
            dst[col + 0] = structResult;
            dst[col + 1] = doubleResult;
            dst[col + 2] = singleResult;
        }

        // A Nullable struct subject switches on the type its user-defined conversion gives: an int (never null, and
        // case 2 is reached) or an int? (null for a negative value, else its value)
        [GpuKernel]
        public static void ConvertedSubjectKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int value = (x >> 1) % 4 - 1;
            SwitchToInt? toInt = (x & 1) == 0 ? null : new SwitchToInt { Value = value };
            int first;
            switch (toInt)
            {
                case -1:
                    first = 1;
                    break;
                case 2:
                    first = 2;
                    break;
                default:
                    first = 3;
                    break;
            }

            SwitchToNullableInt? toNullable = (x & 1) == 0 ? null : new SwitchToNullableInt { Value = value };
            int second;
            switch (toNullable)
            {
                case 2:
                    second = 20;
                    break;
                case null:
                    second = 30;
                    break;
                default:
                    second = 40;
                    break;
            }

            dst[t * 2] = first;
            dst[t * 2 + 1] = second;
        }

        // The loop variable selects the section, so that every thread of a block reaches the same barrier
        [GpuKernel]
        public static void ConvertedSubjectAcrossABarrierKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            int result = t < n ? a[t] & 0xFF : 0;
            for (int k = 0; k < 5; k++)
            {
                SwitchToInt? subject = k == 0 ? null : new SwitchToInt { Value = k };
                switch (subject)
                {
                    case -1:
                        Gpu.SyncThreads();
                        result = result * 5 + 1;
                        break;
                    case 2:
                        result = result * 5 + 2;
                        Gpu.SyncThreads();
                        break;
                    case 3:
                        result = result * 5 + 3;
                        break;
                    default:
                        Gpu.SyncThreads();
                        result = result * 5 + 4;
                        break;
                }
            }

            if (t < n)
            {
                dst[t] = result;
            }
        }
    }

    /// <summary>A struct that a switch converts to its int governing type with a user-defined operator.</summary>
    public struct SwitchToInt
    {
        public int Value;

        public static implicit operator int(SwitchToInt? source) => source.HasValue ? source.Value.Value : -1;
    }

    /// <summary>A struct that a switch converts to its int? governing type with a user-defined operator.</summary>
    public struct SwitchToNullableInt
    {
        public int Value;

        public static implicit operator int?(SwitchToNullableInt? source) =>
            source.HasValue && source.Value.Value >= 0 ? source.Value.Value : null;
    }
}
