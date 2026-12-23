namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Encapsulates the host-orchestrated Euclidean algorithm loop for modular inverse,
/// isolating the synchronous CPU-GPU control flow from the main advanced math handler.
/// </summary>
internal static class ModInverseHostLoopController
{
    public static void Execute(
        GpuWorkspace workspace,
        GpuBigUInt value,
        GpuBigUInt modulus,
        GpuBigUInt resultBuffer)
    {
        // Every residue modulo 1 is 0. The loop below starts from d = 1 without reducing it, so for value 1 it would
        // return 1. KernelAdvancedMathHandler.ModInverse sends odd moduli (1 included) to the binary GCD kernel, so
        // this guard is not reached through the public API today.
        if (modulus.IsOne())
        {
            resultBuffer.Clear();
            return;
        }

        var numWords = value.NumWords;
        using var i = workspace.RentTemp(numWords);
        using var a = workspace.RentTemp(numWords);
        using var v = workspace.RentTemp(numWords);
        using var d = workspace.RentTemp(numWords);
        using var t = workspace.RentTemp(numWords);
        using var rem = workspace.RentTemp(numWords);
        using var tx = workspace.RentTemp(numWords * 2);
        // RentTemp hands out zero-filled buffers: the upper words of modulus2X stay zero and v starts at 0.
        using var modulus2X = workspace.RentTemp(numWords * 2);

        workspace.Provider.CopyDeviceToDevice(modulus2X.DevicePointer, modulus.DevicePointer, numWords,
            workspace.OperationStream);

        using var txMod2X = workspace.RentTemp(numWords * 2);
        using var txMod = workspace.RentTemp(numWords);
        using var nextD = workspace.RentTemp(numWords);

        workspace.Provider.CopyDeviceToDevice(i.DevicePointer, modulus.DevicePointer, numWords, workspace.OperationStream);
        workspace.Provider.CopyDeviceToDevice(a.DevicePointer, value.DevicePointer, numWords, workspace.OperationStream);

        using var one = workspace.RentTemp(numWords);
        workspace.Provider.WriteWord(one.DevicePointer, 0, 1, workspace.OperationStream);
        workspace.Provider.CopyDeviceToDevice(d.DevicePointer, one.DevicePointer, numWords, workspace.OperationStream);

        while (true)
        {
            if (a.IsZero())
            {
                break;
            }

            GpuBigIntDivRem.DivRem(i, a, t, rem);
            workspace.Provider.CopyDeviceToDevice(i.DevicePointer, a.DevicePointer, numWords, workspace.OperationStream);
            workspace.Provider.CopyDeviceToDevice(a.DevicePointer, rem.DevicePointer, numWords, workspace.OperationStream);

            tx.Clear();
            GpuBigIntMath.Mul(t, d, tx);

            txMod2X.Clear();
            GpuBigIntDivRem.Mod(tx, modulus2X, txMod2X);
            workspace.Provider.CopyDeviceToDevice(txMod.DevicePointer, txMod2X.DevicePointer, numWords,
                workspace.OperationStream);

            var cmp = v.CompareTo(txMod);
            if (cmp >= 0)
            {
                GpuBigIntMath.Sub(v, txMod, nextD);
            }
            else
            {
                GpuBigIntMath.Sub(txMod, v, nextD);
                GpuBigIntMath.Sub(modulus, nextD, nextD);
            }

            workspace.Provider.CopyDeviceToDevice(v.DevicePointer, d.DevicePointer, numWords, workspace.OperationStream);
            workspace.Provider.CopyDeviceToDevice(d.DevicePointer, nextD.DevicePointer, numWords, workspace.OperationStream);
        }

        if (i.CompareTo(one) != 0)
        {
            throw new ArithmeticException("ModInverse failed: The two numbers are not coprime (GCD is not 1).");
        }

        workspace.Provider.CopyDeviceToDevice(resultBuffer.DevicePointer, v.DevicePointer, numWords, workspace.OperationStream);
    }
}
