// --- C# checked arithmetic (both dialects; CheckedIntegerSemantics.cs decides where the transpiler calls them) ---

// Integer arithmetic and conversions in a checked context (a checked expression or block, or a project built with
// CheckForOverflowUnderflow, C# spec section 12.8.20) throw OverflowException when the result does not fit its type. C++
// leaves signed overflow undefined and wraps unsigned; these functions test it. Every build tests, the release CUDA build
// included: the user wrote the marker that asks for the check, and unchecked(...) is the way to give it up (semantics
// charter section 3). The failing thread stops (the native step ends; a CUDA thread records the error and exits on sm_70 and
// later). The place is the site of the kernel's error site table (unsigned int) or, in a device function, a message that
// names it, as for IntegerDivision.hpp.
// [WHY] On CUDA the failure is written inline (__curius_inline_trap, as for a null array read): a call of the noinline
// __curius_trap_site makes ptxas keep the caller's live registers across the call. The test of an addition is the one
// that costs the fewest instructions in SASS (sm_86): an int sum is LOP3, ISETP and BRA after the IADD3, a uint sum is the
// carry of IADD3 and BRA.
#if defined(__CUDACC__)
#define __CURIUS_OVERFLOW_CHECK(cond, site) \
    do { if (cond) { __curius_inline_trap(CuriusErrorCode::Overflow, __curius_inline_site(site)); } } while (0)
#define __CURIUS_ZERO_CHECK(divisor, site) \
    do { if ((divisor) == 0) { __curius_inline_trap(CuriusErrorCode::DivideByZero, __curius_inline_site(site)); } } \
    while (0)
#else
#define __CURIUS_OVERFLOW_CHECK(cond, site) \
    do { if (cond) { __curius_trap_abort(CuriusErrorCode::Overflow, site); } } while (0)
#define __CURIUS_ZERO_CHECK(divisor, site) \
    do { if ((divisor) == 0) { __curius_trap_abort(CuriusErrorCode::DivideByZero, site); } } while (0)
#endif

// The sum, difference and product are computed in the unsigned type, whose arithmetic C++ defines, and converted back;
// the sign bits of the operands and the result tell whether the exact result fits
template <typename S>
__device__ __forceinline__ int __curius_add_checked_i32(int a, int b, S site) {
    const int s = (int)((unsigned int)a + (unsigned int)b);
    __CURIUS_OVERFLOW_CHECK(((a ^ s) & (b ^ s)) < 0, site);
    return s;
}
template <typename S>
__device__ __forceinline__ int __curius_sub_checked_i32(int a, int b, S site) {
    const int s = (int)((unsigned int)a - (unsigned int)b);
    __CURIUS_OVERFLOW_CHECK(((a ^ b) & (a ^ s)) < 0, site);
    return s;
}
template <typename S>
__device__ __forceinline__ long long __curius_add_checked_i64(long long a, long long b, S site) {
    const long long s = (long long)((unsigned long long)a + (unsigned long long)b);
    __CURIUS_OVERFLOW_CHECK(((a ^ s) & (b ^ s)) < 0, site);
    return s;
}
template <typename S>
__device__ __forceinline__ long long __curius_sub_checked_i64(long long a, long long b, S site) {
    const long long s = (long long)((unsigned long long)a - (unsigned long long)b);
    __CURIUS_OVERFLOW_CHECK(((a ^ b) & (a ^ s)) < 0, site);
    return s;
}
#if defined(__CUDACC__)
// The carry of the addition is one predicate output of IADD3
template <typename S>
__device__ __forceinline__ unsigned int __curius_add_checked_u32(unsigned int a, unsigned int b, S site) {
    unsigned int s, carry;
    asm("add.cc.u32 %0, %2, %3;\n\taddc.u32 %1, 0, 0;" : "=r"(s), "=r"(carry) : "r"(a), "r"(b));
    __CURIUS_OVERFLOW_CHECK(carry != 0u, site);
    return s;
}
#else
template <typename S>
__device__ __forceinline__ unsigned int __curius_add_checked_u32(unsigned int a, unsigned int b, S site) {
    const unsigned int s = a + b;
    __CURIUS_OVERFLOW_CHECK(s < a, site);
    return s;
}
#endif
template <typename S>
__device__ __forceinline__ unsigned int __curius_sub_checked_u32(unsigned int a, unsigned int b, S site) {
    __CURIUS_OVERFLOW_CHECK(a < b, site);
    return a - b;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_add_checked_u64(unsigned long long a, unsigned long long b,
    S site) {
    const unsigned long long s = a + b;
    __CURIUS_OVERFLOW_CHECK(s < a, site);
    return s;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_sub_checked_u64(unsigned long long a, unsigned long long b,
    S site) {
    __CURIUS_OVERFLOW_CHECK(a < b, site);
    return a - b;
}

// The 32-bit products are computed in 64 bits, where they cannot overflow
template <typename S>
__device__ __forceinline__ int __curius_mul_checked_i32(int a, int b, S site) {
    const long long p = (long long)a * (long long)b;
    __CURIUS_OVERFLOW_CHECK(p != (long long)(int)p, site);
    return (int)p;
}
template <typename S>
__device__ __forceinline__ unsigned int __curius_mul_checked_u32(unsigned int a, unsigned int b, S site) {
    const unsigned long long p = (unsigned long long)a * (unsigned long long)b;
    __CURIUS_OVERFLOW_CHECK((p >> 32) != 0ull, site);
    return (unsigned int)p;
}
// The 64-bit products compare the high word of the 128-bit product with the sign extension of the low word (signed) or
// with 0 (unsigned)
#if defined(__CUDACC__)
template <typename S>
__device__ __forceinline__ long long __curius_mul_checked_i64(long long a, long long b, S site) {
    const long long lo = (long long)((unsigned long long)a * (unsigned long long)b);
    __CURIUS_OVERFLOW_CHECK(__mul64hi(a, b) != (lo >> 63), site);
    return lo;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_mul_checked_u64(unsigned long long a, unsigned long long b,
    S site) {
    __CURIUS_OVERFLOW_CHECK(__umul64hi(a, b) != 0ull, site);
    return a * b;
}
#elif defined(__GNUC__) || defined(__clang__)
template <typename S>
__device__ __forceinline__ long long __curius_mul_checked_i64(long long a, long long b, S site) {
    long long p;
    __CURIUS_OVERFLOW_CHECK(__builtin_mul_overflow(a, b, &p), site);
    return p;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_mul_checked_u64(unsigned long long a, unsigned long long b,
    S site) {
    unsigned long long p;
    __CURIUS_OVERFLOW_CHECK(__builtin_mul_overflow(a, b, &p), site);
    return p;
}
#elif defined(_MSC_VER) && (defined(_M_ARM64) || defined(_M_ARM64EC))
template <typename S>
__device__ __forceinline__ long long __curius_mul_checked_i64(long long a, long long b, S site) {
    const long long lo = (long long)((unsigned long long)a * (unsigned long long)b);
    __CURIUS_OVERFLOW_CHECK(__mulh(a, b) != (lo >> 63), site);
    return lo;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_mul_checked_u64(unsigned long long a, unsigned long long b,
    S site) {
    __CURIUS_OVERFLOW_CHECK(__umulh(a, b) != 0ull, site);
    return a * b;
}
#else
template <typename S>
__device__ __forceinline__ long long __curius_mul_checked_i64(long long a, long long b, S site) {
    long long hi;
    const long long lo = _mul128(a, b, &hi);
    __CURIUS_OVERFLOW_CHECK(hi != (lo >> 63), site);
    return lo;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_mul_checked_u64(unsigned long long a, unsigned long long b,
    S site) {
    unsigned long long hi;
    const unsigned long long lo = _umul128(a, b, &hi);
    __CURIUS_OVERFLOW_CHECK(hi != 0ull, site);
    return lo;
}
#endif

// -MinValue does not fit
template <typename S>
__device__ __forceinline__ int __curius_neg_checked_i32(int a, S site) {
    __CURIUS_OVERFLOW_CHECK(a == (-2147483647 - 1), site);
    return -a;
}
template <typename S>
__device__ __forceinline__ long long __curius_neg_checked_i64(long long a, S site) {
    __CURIUS_OVERFLOW_CHECK(a == (-9223372036854775807LL - 1), site);
    return -a;
}

// x / y and x % y of a signed type in a checked context: MinValue / -1 and MinValue % -1 throw OverflowException (C#
// spec section 12.10.3; the unchecked forms of IntegerDivision.hpp give the GPU result instead). The divisor test comes first:
// a divisor of 0 is DivideByZeroException, as C# throws it, and the two cases cannot hold together. The div_checked and
// rem_checked forms test both and take both places (the divisor check, then the overflow); the div_overflow and
// rem_overflow forms are for a divisor that cannot be 0 (a constant or a range that excludes it) and take the place of
// the overflow only.
template <typename S>
__device__ __forceinline__ int __curius_div_checked_i32(int a, int b, S zeroSite, S overflowSite) {
    __CURIUS_ZERO_CHECK(b, zeroSite);
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-2147483647 - 1), overflowSite);
    return a / b;
}
template <typename S>
__device__ __forceinline__ int __curius_rem_checked_i32(int a, int b, S zeroSite, S overflowSite) {
    __CURIUS_ZERO_CHECK(b, zeroSite);
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-2147483647 - 1), overflowSite);
    return a % b;
}
template <typename S>
__device__ __forceinline__ int __curius_div_overflow_i32(int a, int b, S overflowSite) {
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-2147483647 - 1), overflowSite);
    return a / b;
}
template <typename S>
__device__ __forceinline__ int __curius_rem_overflow_i32(int a, int b, S overflowSite) {
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-2147483647 - 1), overflowSite);
    return a % b;
}
template <typename S>
__device__ __forceinline__ long long __curius_div_checked_i64(long long a, long long b, S zeroSite, S overflowSite) {
    __CURIUS_ZERO_CHECK(b, zeroSite);
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-9223372036854775807LL - 1), overflowSite);
    return a / b;
}
template <typename S>
__device__ __forceinline__ long long __curius_rem_checked_i64(long long a, long long b, S zeroSite, S overflowSite) {
    __CURIUS_ZERO_CHECK(b, zeroSite);
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-9223372036854775807LL - 1), overflowSite);
    return a % b;
}
template <typename S>
__device__ __forceinline__ long long __curius_div_overflow_i64(long long a, long long b, S overflowSite) {
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-9223372036854775807LL - 1), overflowSite);
    return a / b;
}
template <typename S>
__device__ __forceinline__ long long __curius_rem_overflow_i64(long long a, long long b, S overflowSite) {
    __CURIUS_OVERFLOW_CHECK(b == -1 && a == (-9223372036854775807LL - 1), overflowSite);
    return a % b;
}

// An integer converted to a type that does not hold its value (C# spec section 10.3.2): the value converted and converted back
// differs, or the value and the result are on different sides of 0 (an int -1 converted to uint comes back as -1)
template <typename X>
struct __curius_int_signed { static constexpr bool value = ((X)~(X)0) < ((X)1); };

template <typename T, typename V, typename S>
__device__ __forceinline__ T __curius_narrow_checked(V v, S site) {
    const T t = (T)v;
    bool bad = (V)t != v;
    if constexpr (__curius_int_signed<V>::value && !__curius_int_signed<T>::value) {
        bad = bad || v < (V)0;
    } else if constexpr (!__curius_int_signed<V>::value && __curius_int_signed<T>::value) {
        bad = bad || t < (T)0;
    }
    __CURIUS_OVERFLOW_CHECK(bad, site);
    return t;
}

// A float or double converted to an integer type is truncated toward zero first, then tested against the range (NaN
// fails every comparison, so it is an overflow, as C# throws for checked((int)float.NaN)). The open bounds are exact:
// one below the minimum and the maximum plus one are integers a float or a double holds up to 2^24 and 2^53, and the
// bounds of the 32-bit and 64-bit types that a float holds only as the minimum itself are tested inclusively. The
// result type is the integer type; the transpiler casts it to a char or an enum.
#define __CURIUS_TO_CHECKED(NAME, T, FLOAT_IN_RANGE, DOUBLE_IN_RANGE) \
    template <typename S> __device__ __forceinline__ T NAME(float x, S site) { \
        __CURIUS_OVERFLOW_CHECK(!(FLOAT_IN_RANGE), site); \
        return (T)x; \
    } \
    template <typename S> __device__ __forceinline__ T NAME(double x, S site) { \
        __CURIUS_OVERFLOW_CHECK(!(DOUBLE_IN_RANGE), site); \
        return (T)x; \
    }
__CURIUS_TO_CHECKED(__curius_to_checked_i8, signed char, x > -129.0f && x < 128.0f, x > -129.0 && x < 128.0)
__CURIUS_TO_CHECKED(__curius_to_checked_u8, unsigned char, x > -1.0f && x < 256.0f, x > -1.0 && x < 256.0)
__CURIUS_TO_CHECKED(__curius_to_checked_i16, short, x > -32769.0f && x < 32768.0f, x > -32769.0 && x < 32768.0)
__CURIUS_TO_CHECKED(__curius_to_checked_u16, unsigned short, x > -1.0f && x < 65536.0f, x > -1.0 && x < 65536.0)
__CURIUS_TO_CHECKED(__curius_to_checked_i32, int, x >= -2147483648.0f && x < 2147483648.0f,
    x > -2147483649.0 && x < 2147483648.0)
__CURIUS_TO_CHECKED(__curius_to_checked_u32, unsigned int, x > -1.0f && x < 4294967296.0f,
    x > -1.0 && x < 4294967296.0)
__CURIUS_TO_CHECKED(__curius_to_checked_i64, long long, x >= -9223372036854775808.0f && x < 9223372036854775808.0f,
    x >= -9223372036854775808.0 && x < 9223372036854775808.0)
__CURIUS_TO_CHECKED(__curius_to_checked_u64, unsigned long long, x > -1.0f && x < 18446744073709551616.0f,
    x > -1.0 && x < 18446744073709551616.0)
#undef __CURIUS_TO_CHECKED

// The macros stay defined for the files that follow (the Math.Abs check of IntegerDivision.hpp has its own)
