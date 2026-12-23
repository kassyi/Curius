// --- C# integer division and remainder (both dialects; IntegerSemantics.cs decides where the transpiler calls them) ---

// x / y and x % y of an integer type throw DivideByZeroException in C# when y is 0 (C# spec section 12.10.3, section 12.10.4). C++
// leaves it undefined: x86 div and idiv raise a hardware exception that ends the native process, and PTX gives an
// unspecified value. Every build tests the divisor, the release CUDA build included (semantics charter sections 2 and 4); the
// failing thread stops (the native step ends; a CUDA thread records the error and exits on sm_70 and later).
// MinValue / -1 and MinValue % -1 are implementation-defined in an unchecked C# context (section 12.10.3); Curius follows the GPU,
// which gives MinValue and 0 without an error. x86 idiv raises a hardware exception for them, and nvcc treats the
// division as undefined behavior and folds a constant MinValue / -1 to 0, so every build tests -1 before it divides.
// The transpiler calls these only where the divisor may be 0 (or -1, for a dividend that may be MinValue). The place is
// the site of the kernel's error site table (unsigned int) or, in a device function, a message that names it.
// [WHY] On CUDA the failure is written inline (__curius_inline_trap, as for a null array read): a call of the noinline
// __curius_trap_site makes ptxas keep the caller's live registers across the call.
#if defined(__CUDACC__)
#define __CURIUS_DIVISOR_CHECK(divisor, site) \
    do { if ((divisor) == 0) { __curius_inline_trap(CuriusErrorCode::DivideByZero, __curius_inline_site(site)); } } \
    while (0)
#else
#define __CURIUS_DIVISOR_CHECK(divisor, site) \
    do { if ((divisor) == 0) { __curius_trap_abort(CuriusErrorCode::DivideByZero, site); } } while (0)
#endif

template <typename S>
__device__ __forceinline__ int __curius_div_i32(int a, int b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    if (b == -1) { return __curius_neg_i32(a); }
    return a / b;
}
template <typename S>
__device__ __forceinline__ int __curius_rem_i32(int a, int b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    if (b == -1) { return 0; }
    return a % b;
}
template <typename S>
__device__ __forceinline__ long long __curius_div_i64(long long a, long long b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    if (b == -1) { return __curius_neg_i64(a); }
    return a / b;
}
template <typename S>
__device__ __forceinline__ long long __curius_rem_i64(long long a, long long b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    if (b == -1) { return 0; }
    return a % b;
}
template <typename S>
__device__ __forceinline__ unsigned int __curius_div_u32(unsigned int a, unsigned int b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    return a / b;
}
template <typename S>
__device__ __forceinline__ unsigned int __curius_rem_u32(unsigned int a, unsigned int b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    return a % b;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_div_u64(unsigned long long a, unsigned long long b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    return a / b;
}
template <typename S>
__device__ __forceinline__ unsigned long long __curius_rem_u64(unsigned long long a, unsigned long long b, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    return a % b;
}

// Math.DivRem(a, b, out remainder) (Math.cs: the quotient a / b and the remainder a - (a / b) * b): the checks of / and %
// above. A zero divisor throws DivideByZeroException, and MinValue / -1 gives (MinValue, 0) as the GPU does where .NET
// throws OverflowException. The operands are taken by value, so the remainder may alias an operand (DivRem(x, y, out x)).
// The plain form is for a divisor that the range analysis proves neither 0 nor -1.
template <typename S>
__device__ __forceinline__ int __curius_divrem_out_i32(int a, int b, int* remainder, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    if (b == -1) { *remainder = 0; return __curius_neg_i32(a); }
    *remainder = a % b;
    return a / b;
}
template <typename S>
__device__ __forceinline__ long long __curius_divrem_out_i64(long long a, long long b, long long* remainder, S site) {
    __CURIUS_DIVISOR_CHECK(b, site);
    if (b == -1) { *remainder = 0; return __curius_neg_i64(a); }
    *remainder = a % b;
    return a / b;
}
template <typename T>
__device__ __forceinline__ T __curius_divrem_out_plain(T a, T b, T* remainder) {
    *remainder = a % b;
    return a / b;
}
#if defined(__CUDACC__)
// The remainder is a member of a packed struct at an address its alignment does not divide (UnalignedForms)
template <typename S>
__device__ __forceinline__ int __curius_divrem_out_i32(int a, int b, __curius_unaligned_ref<int> remainder, S site) {
    int value;
    int quotient = __curius_divrem_out_i32(a, b, &value, site);
    (*remainder).__curius_target = value;
    return quotient;
}
template <typename S>
__device__ __forceinline__ long long __curius_divrem_out_i64(long long a, long long b,
                                                             __curius_unaligned_ref<long long> remainder, S site) {
    long long value;
    long long quotient = __curius_divrem_out_i64(a, b, &value, site);
    (*remainder).__curius_target = value;
    return quotient;
}
template <typename T>
__device__ __forceinline__ T __curius_divrem_out_plain(T a, T b, __curius_unaligned_ref<T> remainder) {
    T value;
    T quotient = __curius_divrem_out_plain<T>(a, b, &value);
    (*remainder).__curius_target = value;
    return quotient;
}
#endif

// Math.Sign of a float or double throws ArithmeticException for NaN in C# (Math.cs). The CPU paths (native and managed)
// and the checked CUDA build (CURIUS_CHECKED, defined for CUDA only) throw it; the release CUDA build does not test
// (semantics charter section 3) and the NaN falls through to 0. The site is the one that records the exception type and
// text of the throw (CuriusErrorCode::Throw), so the host builds ArithmeticException from it.
#if !defined(__CUDACC__)
#define __CURIUS_SIGN_NAN_CHECK(cond, site) \
    do { if (cond) { __curius_trap_abort(CuriusErrorCode::Throw, site); } } while (0)
#elif defined(CURIUS_CHECKED)
#define __CURIUS_SIGN_NAN_CHECK(cond, site) \
    do { if (cond) { __curius_inline_trap(CuriusErrorCode::Throw, __curius_inline_site(site)); } } while (0)
#else
#define __CURIUS_SIGN_NAN_CHECK(cond, site) do { (void)(site); } while (0)
#endif

template <typename S>
__device__ __forceinline__ int __curius_sign_f32(float x, S site) {
    if (x > 0) { return 1; }
    if (x < 0) { return -1; }
    __CURIUS_SIGN_NAN_CHECK(x != x, site);
    return 0;
}
template <typename S>
__device__ __forceinline__ int __curius_sign_f64(double x, S site) {
    if (x > 0) { return 1; }
    if (x < 0) { return -1; }
    __CURIUS_SIGN_NAN_CHECK(x != x, site);
    return 0;
}

#undef __CURIUS_SIGN_NAN_CHECK

// Math.Abs of a signed integer throws OverflowException for the minimum value in C# (#947); C++ abs of it is undefined
// and CUDA gives the minimum back. Every build tests the value, as the divisor check above does, and the failing thread
// stops. The place is the site of the kernel's error site table or, in a device function, a message that names it.
#if defined(__CUDACC__)
#define __CURIUS_ABS_CHECK(cond, site) \
    do { if (cond) { __curius_inline_trap(CuriusErrorCode::Overflow, __curius_inline_site(site)); } } while (0)
#else
#define __CURIUS_ABS_CHECK(cond, site) \
    do { if (cond) { __curius_trap_abort(CuriusErrorCode::Overflow, site); } } while (0)
#endif

template <typename S>
__device__ __forceinline__ int __curius_abs_i32(int a, S site) {
    __CURIUS_ABS_CHECK(a == (-2147483647 - 1), site);
    return a < 0 ? -a : a;
}
template <typename S>
__device__ __forceinline__ long long __curius_abs_i64(long long a, S site) {
    __CURIUS_ABS_CHECK(a == (-9223372036854775807LL - 1), site);
    return a < 0 ? -a : a;
}
template <typename S>
__device__ __forceinline__ short __curius_abs_i16(short a, S site) {
    __CURIUS_ABS_CHECK(a == -32768, site);
    return static_cast<short>(a < 0 ? -a : a);
}
template <typename S>
__device__ __forceinline__ signed char __curius_abs_i8(signed char a, S site) {
    __CURIUS_ABS_CHECK(a == -128, site);
    return static_cast<signed char>(a < 0 ? -a : a);
}

#undef __CURIUS_ABS_CHECK

#undef __CURIUS_DIVISOR_CHECK
