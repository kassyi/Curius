// A native module as Curius builds it with clang-cl: OpenMP, a dynamic initializer (it runs in the C runtime start, after
// the CPU level guard), and one export per property of the flags that the test reads back.
#include <vector>
#include <cstdint>
#include <cpuid.h>
#include <omp.h>

static std::vector<int> s_table = [] {
    std::vector<int> v(1024);
    for (int i = 0; i < 1024; i++) v[i] = i * 3;
    return v;
}();

extern "C" __declspec(dllexport) int64_t CuriusOpenMpSum(int n)
{
    int64_t total = 0;
#pragma omp parallel for reduction(+ : total) schedule(dynamic)
    for (int i = 0; i < n; i++)
    {
        total += s_table[i & 1023] + (int64_t)i;
    }
    return total;
}

// a * b + c in one expression: an FMA would round once; -ffp-contract=off keeps two roundings
extern "C" __declspec(dllexport) double CuriusMulAdd(double a, double b, double c)
{
    return a * b + c;
}

extern "C" __declspec(dllexport) int CuriusCompiledWithAvx2()
{
#if defined(__AVX2__)
    return 1;
#else
    return 0;
#endif
}

extern "C" __declspec(dllexport) int CuriusCompiledWithAvx512()
{
#if defined(__AVX512F__) && defined(__AVX512VL__) && defined(__AVX512BW__)
    return 1;
#else
    return 0;
#endif
}

// The raw CPU words as the module sees them: CPUID leaf 1 ECX, leaf 7 EBX, leaf 0x80000001 ECX, then XCR0 as two words
// (low, high). The test compares them with what the managed check reads.
extern "C" __declspec(dllexport) void CuriusCpuidWords(uint32_t* out)
{
    unsigned int eax, ebx, ecx, edx;
    __cpuid(1, eax, ebx, ecx, edx);
    out[0] = ecx;
    __cpuid_count(7, 0, eax, ebx, ecx, edx);
    out[1] = ebx;
    __cpuid(0x80000001u, eax, ebx, ecx, edx);
    out[2] = ecx;
    uint32_t low, high;
    __asm__ volatile("xgetbv" : "=a"(low), "=d"(high) : "c"(0));
    out[3] = low;
    out[4] = high;
}
