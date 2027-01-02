#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

public enum CrossAssemblyOrderForm
{
    KeptReferenceWritten,
    KeptReferenceRead,
    PickedReferenceWritten,
    OtherVariableOfThePick,
    ReadReference,
    SetReference,
    SetPointer,
    VolatileThenWrite,
    WriteThenVolatile,
    GetterByReferenceThenWrite,
    ReadThenWritingGetter,
    ReferenceFromForEach
}

/// <summary>Operands that call functions of another assembly, whose effects the compiler knows from their records.</summary>
public static unsafe partial class CrossAssemblyOrderKernels
{
    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;

    [GpuKernel]
    public static void CrossAssemblyOrderKernel(int[] o, int x, int form)
    {
        switch (form)
        {
            case (int)CrossAssemblyOrderForm.KeptReferenceWritten:
            {
                int v = x;
                ref int r = ref LibOrder.Keep(ref v);
                o[0] = Two(v, r = 9);
                o[1] = v;
                break;
            }
            case (int)CrossAssemblyOrderForm.KeptReferenceRead:
            {
                int v = x;
                ref int r = ref LibOrder.Keep(ref v);
                o[0] = Two(r, v = 9);
                o[1] = v;
                break;
            }
            case (int)CrossAssemblyOrderForm.PickedReferenceWritten:
            {
                int v = x;
                int u = 3;
                ref int r = ref LibOrder.Pick(ref u, ref v, x);
                o[0] = Two(v, r = 9);
                o[1] = v;
                break;
            }
            case (int)CrossAssemblyOrderForm.OtherVariableOfThePick:
            {
                int v = x;
                int u = 3;
                ref int r = ref LibOrder.Pick(ref v, ref u, x);
                o[0] = Two(u, r = 9);
                o[1] = v;
                break;
            }
            case (int)CrossAssemblyOrderForm.ReadReference:
            {
                int v = x;
                int t = LibOrder.Read(ref v);
                o[0] = Two(v, v = 9);
                o[1] = v + t;
                break;
            }
            case (int)CrossAssemblyOrderForm.SetReference:
            {
                int v = x;
                o[0] = Two(v, LibOrder.Set(ref v));
                o[1] = v;
                break;
            }
            case (int)CrossAssemblyOrderForm.SetPointer:
            {
                int v = x;
                o[0] = Two(v, LibOrder.SetPointer(&v));
                o[1] = v;
                break;
            }
            case (int)CrossAssemblyOrderForm.VolatileThenWrite:
            {
                OrderVolatile v = default;
                v.F = x;
                o[0] = Two(LibOrder.ReadVolatile(&v), v.F = 9);
                o[1] = v.F;
                break;
            }
            case (int)CrossAssemblyOrderForm.WriteThenVolatile:
            {
                OrderVolatile v = default;
                v.F = x;
                o[0] = Two(v.F = 9, LibOrder.ReadVolatile(&v));
                o[1] = v.F;
                break;
            }
            case (int)CrossAssemblyOrderForm.GetterByReferenceThenWrite:
            {
                OrderGetters g = default;
                g.F = x;
                o[0] = Two(g.ByReference, g.F = 9);
                o[1] = g.F;
                break;
            }
            case (int)CrossAssemblyOrderForm.ReadThenWritingGetter:
            {
                OrderGetters g = default;
                g.F = x;
                o[0] = Two(g.F, g.Writing);
                o[1] = g.F;
                break;
            }
            case (int)CrossAssemblyOrderForm.ReferenceFromForEach:
            {
                OrderArray b = default;
                b[0] = x;
                OrderArray c = default;
                int z = 1;
                ref readonly int r = ref LibOrder.First(ref b, ref z);
                o[0] = Two(r, (b = c)[1]);
                o[1] = b[0];
                break;
            }
        }
    }
}
