using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

// Each ref local stands for one of two references to the one before it: an analysis that walks the initializers again for
// each use doubles its work with every line
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static unsafe partial class RefLocalChainKernels
{
    [GpuDeviceFunction]
    public static int* PointerTo(in int x)
    {
        fixed (int* p = &x)
        {
            return p;
        }
    }

    [GpuKernel]
    public static void RefLocalChainKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int* outer = null;
        {
            int[] a = [1, 2];
            ref int r0 = ref a[0];
            ref int r1 = ref (t > 1 ? ref r0 : ref r0);
            ref int r2 = ref (t > 2 ? ref r1 : ref r1);
            ref int r3 = ref (t > 3 ? ref r2 : ref r2);
            ref int r4 = ref (t > 4 ? ref r3 : ref r3);
            ref int r5 = ref (t > 5 ? ref r4 : ref r4);
            ref int r6 = ref (t > 6 ? ref r5 : ref r5);
            ref int r7 = ref (t > 7 ? ref r6 : ref r6);
            ref int r8 = ref (t > 8 ? ref r7 : ref r7);
            ref int r9 = ref (t > 9 ? ref r8 : ref r8);
            ref int r10 = ref (t > 10 ? ref r9 : ref r9);
            ref int r11 = ref (t > 11 ? ref r10 : ref r10);
            ref int r12 = ref (t > 12 ? ref r11 : ref r11);
            ref int r13 = ref (t > 13 ? ref r12 : ref r12);
            ref int r14 = ref (t > 14 ? ref r13 : ref r13);
            ref int r15 = ref (t > 15 ? ref r14 : ref r14);
            ref int r16 = ref (t > 16 ? ref r15 : ref r15);
            ref int r17 = ref (t > 17 ? ref r16 : ref r16);
            ref int r18 = ref (t > 18 ? ref r17 : ref r17);
            ref int r19 = ref (t > 19 ? ref r18 : ref r18);
            ref int r20 = ref (t > 20 ? ref r19 : ref r19);
            ref int r21 = ref (t > 21 ? ref r20 : ref r20);
            ref int r22 = ref (t > 22 ? ref r21 : ref r21);
            ref int r23 = ref (t > 23 ? ref r22 : ref r22);
            ref int r24 = ref (t > 24 ? ref r23 : ref r23);
            ref int r25 = ref (t > 25 ? ref r24 : ref r24);
            ref int r26 = ref (t > 26 ? ref r25 : ref r25);
            ref int r27 = ref (t > 27 ? ref r26 : ref r26);
            ref int r28 = ref (t > 28 ? ref r27 : ref r27);
            ref int r29 = ref (t > 29 ? ref r28 : ref r28);
            ref int r30 = ref (t > 30 ? ref r29 : ref r29);
            ref int r31 = ref (t > 31 ? ref r30 : ref r30);
            ref int r32 = ref (t > 32 ? ref r31 : ref r31);
            ref int r33 = ref (t > 33 ? ref r32 : ref r32);
            ref int r34 = ref (t > 34 ? ref r33 : ref r33);
            ref int r35 = ref (t > 35 ? ref r34 : ref r34);
            ref int r36 = ref (t > 36 ? ref r35 : ref r35);
            ref int r37 = ref (t > 37 ? ref r36 : ref r36);
            ref int r38 = ref (t > 38 ? ref r37 : ref r37);
            ref int r39 = ref (t > 39 ? ref r38 : ref r38);
            ref int r40 = ref (t > 40 ? ref r39 : ref r39);
            outer = PointerTo(in r40);
        }

        output[t] = *outer;
    }
}
