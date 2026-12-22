// Host products of the divstep gcd, written by hand (the native task reads line 2 of every source it builds)
// curius:native-stacks false
//
// The low words of a * b for little-endian 64-bit words, with the AVX-512 IFMA instructions (vpmadd52luq /
// vpmadd52huq) on 52-bit limbs. A freestanding module: no C runtime, no system header, so
// that it builds without a Visual Studio environment. It is built for the x86-64 baseline; only the kernel and the
// helpers it calls carry the target attribute, so the module loads on every x86-64 CPU. The caller (HostProducts.cs)
// checks the CPU before it calls curius_host_mul.
//
// Layout of the scratch (64-bit words), as curius_host_mul_scratch counts it:
//   A    ma words        the limbs of a
//   pad  32 words        zeros before B
//   B    mb words        the limbs of b
//   pad  32 words        zeros after B
//   col  cmaxp words     the low sums of every 32-column block, then the limbs of the product
//   high cmaxp words     the high sums
// ma and mb are the 52-bit limb counts of a and b, cmax is the number of columns computed and cmaxp is cmax rounded up
// to 32.
#include <stdint.h>
// immintrin.h pulls in mm_malloc.h, whose _mm_malloc calls malloc: GCC does not declare malloc under -ffreestanding.
// The module never uses _mm_malloc, so the header is marked as already read (GCC's guard, then clang's).
#define _MM_MALLOC_H_INCLUDED
#define __MM_MALLOC_H
#include <immintrin.h>

typedef unsigned long long u64;
typedef long long i64;
typedef int i32;

static const u64 Mask52 = (1ULL << 52) - 1;

// The sums of one column hold at most min(ma, mb) terms below 2^52 each, from the low halves and from the high halves
// of the column before, so 2 * min(ma, mb) * 2^52 must stay below 2^64. Above this size the baseline loop runs.
static const i64 MaxLimbsOfTheShorterOperand = 2047;

#if defined(_WIN32)
#define CURIUS_EXPORT extern "C" __declspec(dllexport)
#else
#define CURIUS_EXPORT extern "C" __attribute__((visibility("default")))
#endif

// The compiler may call memset and memcpy, also for a module built with -ffreestanding. They are written with the
// string instructions, which no compiler turns back into a call to the function that holds them.
extern "C" void* memset(void* destination, int value, __SIZE_TYPE__ count) {
    void* result = destination;
    __asm__ volatile("rep stosb" : "+D"(destination), "+c"(count) : "a"(value) : "memory");
    return result;
}

extern "C" void* memcpy(void* destination, const void* source, __SIZE_TYPE__ count) {
    void* result = destination;
    __asm__ volatile("rep movsb" : "+D"(destination), "+S"(source), "+c"(count) : : "memory");
    return result;
}

static inline i64 LimbCount(i32 words) { return ((i64)words * 64 + 51) / 52; }

static inline i64 ColumnCount(i64 ma, i64 mb) { return ma + mb; }

static inline i64 RoundUp32(i64 value) { return (value + 31) & ~(i64)31; }

static void ZeroWords(u64* destination, i64 count) {
    for (i64 i = 0; i < count; i++) {
        destination[i] = 0;
    }
}

__attribute__((target("avx512f,avx512ifma,avx512vl")))
static i64 ToLimbs(u64* limbs, const u64* words, i32 count) {
    i64 m = LimbCount(count);
    for (i64 k = 0; k < m; k++) {
        i64 bit = 52 * k, w = bit >> 6;
        int o = (int)(bit & 63);
        u64 v = words[w] >> o;
        if (o > 12 && w + 1 < count) {
            v |= words[w + 1] << (64 - o);
        }
        limbs[k] = v & Mask52;
    }
    return m;
}

// Writes the low `count` words of the number whose 52-bit limbs are s[0 .. m); the words above its limbs are zero.
__attribute__((target("avx512f,avx512ifma,avx512vl")))
static void FromLimbs(u64* words, i32 count, const u64* s, i64 m) {
    for (i32 i = 0; i < count; i++) {
        words[i] = 0;
    }
    for (i64 k = 0; k < m; k++) {
        i64 bit = 52 * k, w = bit >> 6;
        int o = (int)(bit & 63);
        if (w < count) {
            words[w] |= s[k] << o;
        }
        if (o > 12 && w + 1 < count) {
            words[w + 1] |= s[k] >> (64 - o);
        }
    }
}

// r = the low rn words of a * b, with an, bn, rn > 0 and both limb counts at most MaxLimbsOfTheShorterOperand or more
// than it: this loop works for every size.
static void MultiplyBaseline(u64* r, i32 rn, const u64* a, i32 an, const u64* b, i32 bn) {
    ZeroWords(r, rn);
    for (i32 i = 0; i < an && i < rn; i++) {
        u64 carry = 0, ai = a[i];
        for (i32 j = 0; j < bn && i + j < rn; j++) {
            unsigned __int128 t = (unsigned __int128)ai * b[j] + r[i + j] + carry;
            r[i + j] = (u64)t;
            carry = (u64)(t >> 64);
        }
        if (i + bn < rn) {
            r[i + bn] = carry;
        }
    }
}

// Column k of the product holds the low halves of a_i * b_(k - i) and the high halves of a_i * b_(k - 1 - i). A block
// of 32 columns keeps its eight sums (four low, four high) in registers while it runs over the limbs of a.
__attribute__((target("avx512f,avx512ifma,avx512vl")))
static void MultiplyIfma(u64* r, i32 rn, const u64* a, i32 an, const u64* b, i32 bn, u64* scratch) {
    i64 ma = LimbCount(an), mb = LimbCount(bn);
    // The columns that reach the low 64 * rn bits, or all of them when the product is shorter
    i64 cmax = (i64)((i64)rn * 64 + 51) / 52;
    if (cmax > ColumnCount(ma, mb)) {
        cmax = ColumnCount(ma, mb);
    }
    i64 cmaxp = RoundUp32(cmax);
    u64* A = scratch;
    u64* B = A + ma + 32;
    u64* col = B + mb + 32;
    ToLimbs(A, a, an);
    ToLimbs(B, b, bn);
    for (i64 k = 1; k <= 32; k++) {
        B[-k] = 0;
    }
    for (i64 k = 0; k < 32; k++) {
        B[mb + k] = 0;
    }
    // The block of a column range past cmax reads only what the block writes, so col and high need cmaxp words each
    u64* high = col + cmaxp;
    for (i64 k = 0; k < cmaxp; k += 32) {
        __m512i l0 = _mm512_setzero_si512(), l1 = l0, l2 = l0, l3 = l0, h0 = l0, h1 = l0, h2 = l0, h3 = l0;
        i64 i0 = k - (mb - 1);
        if (i0 < 0) {
            i0 = 0;
        }
        i64 i1 = k + 31;
        if (i1 > ma - 1) {
            i1 = ma - 1;
        }
        for (i64 i = i0; i <= i1; i++) {
            __m512i ai = _mm512_set1_epi64((long long)A[i]);
            const u64* bp = B + k - i;
            __m512i b0 = _mm512_loadu_si512((const void*)bp);
            __m512i b1 = _mm512_loadu_si512((const void*)(bp + 8));
            __m512i b2 = _mm512_loadu_si512((const void*)(bp + 16));
            __m512i b3 = _mm512_loadu_si512((const void*)(bp + 24));
            l0 = _mm512_madd52lo_epu64(l0, ai, b0);
            h0 = _mm512_madd52hi_epu64(h0, ai, b0);
            l1 = _mm512_madd52lo_epu64(l1, ai, b1);
            h1 = _mm512_madd52hi_epu64(h1, ai, b1);
            l2 = _mm512_madd52lo_epu64(l2, ai, b2);
            h2 = _mm512_madd52hi_epu64(h2, ai, b2);
            l3 = _mm512_madd52lo_epu64(l3, ai, b3);
            h3 = _mm512_madd52hi_epu64(h3, ai, b3);
        }
        _mm512_storeu_si512((void*)(col + k), l0);
        _mm512_storeu_si512((void*)(col + k + 8), l1);
        _mm512_storeu_si512((void*)(col + k + 16), l2);
        _mm512_storeu_si512((void*)(col + k + 24), l3);
        _mm512_storeu_si512((void*)(high + k), h0);
        _mm512_storeu_si512((void*)(high + k + 8), h1);
        _mm512_storeu_si512((void*)(high + k + 16), h2);
        _mm512_storeu_si512((void*)(high + k + 24), h3);
    }
    // Carry pass: limb c = low sum c + high sum (c - 1) + the carry of the column before, in base 2^52
    u64 carry = 0;
    for (i64 c = 0; c < cmax; c++) {
        u64 v = col[c] + (c > 0 ? high[c - 1] : 0) + carry;
        col[c] = v & Mask52;
        carry = v >> 52;
    }
    FromLimbs(r, rn, col, cmax);
}

CURIUS_EXPORT i32 curius_host_abi_version(void) { return 1; }

// The scratch words curius_host_mul needs for an an x bn product of any rn, with no instruction of the CPU used
CURIUS_EXPORT i32 curius_host_mul_scratch(i32 an, i32 bn) {
    if (an <= 0 || bn <= 0) {
        return 0;
    }
    i64 ma = LimbCount(an), mb = LimbCount(bn);
    return (i32)(ma + 32 + mb + 32 + 2 * RoundUp32(ColumnCount(ma, mb)));
}

// r = the low rn words of a * b, zero above the product. an, bn, rn >= 0. r overlaps neither a, b nor scratch.
// Needs AVX-512 F, VL and IFMA: the caller checks the CPU.
CURIUS_EXPORT void curius_host_mul(
    u64* r, i32 rn, const u64* a, i32 an, const u64* b, i32 bn, u64* scratch) {
    if (rn <= 0) {
        return;
    }
    if (an <= 0 || bn <= 0) {
        ZeroWords(r, rn);
        return;
    }
    i64 ma = LimbCount(an), mb = LimbCount(bn);
    if ((ma < mb ? ma : mb) > MaxLimbsOfTheShorterOperand) {
        MultiplyBaseline(r, rn, a, an, b, bn);
        return;
    }
    MultiplyIfma(r, rn, a, an, b, bn, scratch);
}
