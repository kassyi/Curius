using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("Emission shapes checked line by line by EmissionShapeTests")]
public static partial class UnrollPragmaKernels
{
    [GpuDeviceFunction]
    public static bool TryNext(int[] data, out int value)
    {
        value = data[0];
        return value > 0;
    }

    // The label and the statements of the loop (the declaration of the out variable) come before the loop keyword
    [GpuKernel]
    public static void LabeledLoopsKernel(int[] data)
    {
        int acc = 0;
#pragma warning disable CURI0033 // Dynamic control flow inside Gpu.Hint.Unroll is the subject of this test
        Gpu.Hint.Unroll();
        outerFor:
        for (int i = 0; i < 4; i++)
        {
            if (i == 2) continue outerFor;
            acc += i;
        }

        Gpu.Hint.Unroll(2);
        outerWhile:
        while (acc < 20)
        {
            acc += 3;
            if (acc == 11) break outerWhile;
        }

        Gpu.Hint.Unroll();
        outerDo:
        do
        {
            acc--;
            if (acc == 5) break outerDo;
        } while (acc > 0);

        Gpu.Hint.Unroll();
        while (TryNext(data, out var next))
        {
            acc += next;
            if (acc > 100) break;
        }

        Gpu.Hint.Unroll(4);
        labeledWithPrelude:
        while (TryNext(data, out var again))
        {
            acc += again;
            if (acc > 200) break labeledWithPrelude;
        }
#pragma warning restore CURI0033

        data[1] = acc;
    }

    // The declarations of the out variables come before the loop keyword of a do and a for loop as well
    [GpuKernel]
    public static void PreludeLoopsKernel(int[] data)
    {
        int acc = 0;
#pragma warning disable CURI0033 // Dynamic control flow inside Gpu.Hint.Unroll is the subject of this test
        Gpu.Hint.Unroll(51);
        do
        {
            acc++;
        } while (TryNext(data, out var next) && next < acc);

        Gpu.Hint.Unroll(52);
        for (int i = 0; TryNext(data, out var value) && i < value; i++)
        {
            acc += value;
        }

        Gpu.Hint.Unroll(53);
        for (int i = 0; i < 4; TryNext(data, out var ignored), i++)
        {
            acc += i;
        }
#pragma warning restore CURI0033

        data[1] = acc;
    }

    // The statements of a switch section are written one by one, with the statements of the active mask between them
    [GpuKernel]
    public static void SwitchSectionKernel(int[] data, int k)
    {
        int acc = 0;
#pragma warning disable CURI0033 // Dynamic control flow inside Gpu.Hint.Unroll is the subject of this test
        switch (k)
        {
            case 1:
                Gpu.Hint.Unroll();
                sectionFor:
                for (int i = 0; i < 4; i++)
                {
                    if (i == 2) continue sectionFor;
                    acc += i;
                }

                break;
            case 2:
                Gpu.Hint.Unroll(2);
                while (TryNext(data, out var next))
                {
                    acc += next;
                    if (acc > 50) break;
                }

                break;
            default:
                break;
        }
#pragma warning restore CURI0033

        data[1] = acc;
    }

    // A local function with a block body, declared after the loop that calls it, is written in front of the loop; the
    // statements of its body must not drop the pragma of the loop
    [GpuKernel]
    public static void LocalFunctionAfterLoopKernel(int[] data)
    {
        int acc = 0;
        Gpu.Hint.Unroll(21);
        for (int i = 0; i < 4; i++)
        {
            acc += Twice(i);
        }

        data[0] = acc;

        int Twice(int x)
        {
            int y = x * 2;
            return y;
        }
    }

    // The same in a switch section, whose statements are written by their own loop
    [GpuKernel]
    public static void LocalFunctionInSwitchSectionKernel(int[] data, int k)
    {
        int acc = 0;
        switch (k)
        {
            case 1:
                Gpu.Hint.Unroll(22);
                for (int i = 0; i < 4; i++)
                {
                    acc += Thrice(i);
                }

                int Thrice(int x)
                {
                    int y = x * 3;
                    return y;
                }

                break;
        }

        data[0] = acc;
    }

    // The local functions that are written in front of the loop have hinted loops of their own, one inside the other;
    // each loop keeps the factor of its own hint
    [GpuKernel]
    public static void HintInLocalFunctionKernel(int[] data)
    {
        int acc = 0;
        Gpu.Hint.Unroll(31);
        for (int i = 0; i < 4; i++)
        {
            acc += SumTo(i);
        }

        data[0] = acc;

        int SumTo(int n)
        {
            int sum = 0;
            Gpu.Hint.Unroll(32);
            for (int j = 0; j < 5; j++)
            {
                sum += n + CountTo(j);
            }

            return sum;
        }

        int CountTo(int n)
        {
            int count = 0;
            Gpu.Hint.Unroll(33);
            for (int k = 0; k < 6; k++)
            {
                count += n;
            }

            return count;
        }
    }

    // The same in a switch section
    [GpuKernel]
    public static void HintInSwitchSectionLocalFunctionKernel(int[] data, int k)
    {
        int acc = 0;
        switch (k)
        {
            case 1:
                Gpu.Hint.Unroll(41);
                for (int i = 0; i < 4; i++)
                {
                    acc += SumTo(i);
                }

                int SumTo(int n)
                {
                    int sum = 0;
                    Gpu.Hint.Unroll(42);
                    for (int j = 0; j < 5; j++)
                    {
                        sum += n;
                    }

                    return sum;
                }

                break;
        }

        data[0] = acc;
    }
}
