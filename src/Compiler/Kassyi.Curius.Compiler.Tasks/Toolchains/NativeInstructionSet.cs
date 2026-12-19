namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// The x86-64 level (psABI micro-architecture level) that the native CPU module may assume
/// (<c>CuriusNativeInstructionSet</c>).
/// </summary>
public enum NativeInstructionSet
{
    /// <summary>The x64 baseline, <c>x86-64</c>.</summary>
    X8664,

    /// <summary>AVX2, FMA, BMI1, BMI2, LZCNT and MOVBE, <c>x86-64-v3</c>.</summary>
    X8664V3,

    /// <summary>AVX-512 (F, BW, CD, DQ, VL) on top of v3, <c>x86-64-v4</c>.</summary>
    X8664V4
}
