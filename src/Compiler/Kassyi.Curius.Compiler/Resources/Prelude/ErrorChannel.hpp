// --- Runtime Error Channel (CPU Dialect) ---
inline thread_local uint3 threadIdx;
inline thread_local uint3 blockIdx;
inline thread_local dim3 blockDim;
inline thread_local dim3 gridDim;

// CuriusErrorCode and __curius_trap are declared in Types.hpp so CuriusArray<T>::CopyTo can report Argument errors.

struct CuriusErrorSlot {
    std::atomic<int32_t> code{0};
    uint32_t site_id{0};
    uint32_t thread_linear{0};
    uint32_t block_x{0};
    uint32_t block_yz{0};
    const char* message{nullptr};
    // The first report's message, copied: a message formatted at run time (with the place and the values) does not
    // outlive the function that formats it. Reset keeps the text, so a message just consumed stays readable. The text is
    // UTF-8 (the host reads it so); a longer message is cut before the character that does not fit, never inside one.
    // 512 bytes hold the longest message of the prelude (a missing shuffle lane, with its place and hint)
    char text[512]{};

    static inline thread_local const CuriusErrorSlot* current_launch_slot = nullptr;

    inline CuriusErrorSlot() noexcept {
        current_launch_slot = this;
    }

    inline ~CuriusErrorSlot() noexcept {
        if (current_launch_slot == this) {
            current_launch_slot = nullptr;
        }
    }

    inline void Reset() noexcept {
        site_id = 0;
        thread_linear = 0;
        block_x = 0;
        block_yz = 0;
        message = nullptr;
        current_launch_slot = nullptr;
        code.store(0, std::memory_order_release);
    }

    inline bool HasError() const noexcept {
        return code.load(std::memory_order_acquire) != 0;
    }

    inline void CaptureCoordinates() noexcept {
        thread_linear = (threadIdx.x & 0x3FFu) | ((threadIdx.y & 0x3FFu) << 10) | ((threadIdx.z & 0x3FFu) << 20);
        block_x = blockIdx.x;
        block_yz = (blockIdx.y & 0xFFFFu) | ((blockIdx.z & 0xFFFFu) << 16);
    }

    // Records the error when the slot has none yet (the first report of a launch wins); true when it did
    inline bool Report(CuriusErrorCode errCode, const char* msg, uint32_t siteId = 0) noexcept {
        int32_t expected = 0;
        if (!code.compare_exchange_strong(expected, static_cast<int32_t>(errCode),
                                          std::memory_order_acq_rel,
                                          std::memory_order_relaxed)) {
            return false;
        }
        if (current_launch_slot != nullptr && current_launch_slot != this && current_launch_slot->HasError()) {
            site_id = current_launch_slot->site_id;
            thread_linear = current_launch_slot->thread_linear;
            block_x = current_launch_slot->block_x;
            block_yz = current_launch_slot->block_yz;
        } else {
            site_id = siteId;
            CaptureCoordinates();
        }
        CopyMessage(msg);
        return true;
    }

    // Records the error with the given coordinates instead of those of the calling thread, when the slot has none yet. For
    // a report that the launcher makes about a block after the blocks ran: the calling thread then is whichever thread
    // ran last, and its coordinates would name another block than the message does
    inline bool ReportAt(CuriusErrorCode errCode, const char* msg, uint32_t tx, uint32_t ty, uint32_t tz,
                         uint32_t bx, uint32_t by, uint32_t bz) noexcept {
        int32_t expected = 0;
        if (!code.compare_exchange_strong(expected, static_cast<int32_t>(errCode),
                                          std::memory_order_acq_rel,
                                          std::memory_order_relaxed)) {
            return false;
        }
        site_id = 0;
        thread_linear = (tx & 0x3FFu) | ((ty & 0x3FFu) << 10) | ((tz & 0x3FFu) << 20);
        block_x = bx;
        block_yz = (by & 0xFFFFu) | ((bz & 0xFFFFu) << 16);
        CopyMessage(msg);
        return true;
    }

    // Replaces the error that the calling thread reported before: the failure of a Dispose that runs while an earlier
    // failure of the same thread leaves the using, as C# replaces the exception (__curius_using_enter)
    inline void Replace(CuriusErrorCode errCode, const char* msg, uint32_t siteId) noexcept {
        site_id = siteId;
        CaptureCoordinates();
        CopyMessage(msg);
        code.store(static_cast<int32_t>(errCode), std::memory_order_release);
    }

private:
    inline void CopyMessage(const char* msg) noexcept {
        if (msg == nullptr) {
            message = nullptr;
            return;
        }
        size_t length = std::strlen(msg);
        if (length >= sizeof(text)) {
            length = sizeof(text) - 1;
            // msg[length] is the first byte left out; while it continues a UTF-8 character, leave that character out
            while (length > 0 && (static_cast<unsigned char>(msg[length]) & 0xC0u) == 0x80u) {
                --length;
            }
        }
        std::memcpy(text, msg, length);
        text[length] = '\0';
        message = text;
    }
};

inline thread_local CuriusErrorSlot __curius_host_last_error;
inline thread_local CuriusErrorSlot* __curius_active_error_slot = nullptr;

extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE int32_t __curius_consume_last_error(const char** outMessage) {
    int32_t c = __curius_host_last_error.code.load(std::memory_order_acquire);
    if (c != 0) {
        if (outMessage != nullptr) {
            *outMessage = __curius_host_last_error.message;
        }
        __curius_host_last_error.Reset();
    }
    return c;
}

extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE int32_t __curius_consume_last_error_details(
    const char** outMessage,
    uint32_t* outSiteId,
    uint32_t* outThreadLinear,
    uint32_t* outBlockX,
    uint32_t* outBlockYZ) {
    int32_t c = __curius_host_last_error.code.load(std::memory_order_acquire);
    if (c != 0) {
        if (outMessage != nullptr) {
            *outMessage = __curius_host_last_error.message;
        }
        if (outSiteId != nullptr) {
            *outSiteId = __curius_host_last_error.site_id;
        }
        if (outThreadLinear != nullptr) {
            *outThreadLinear = __curius_host_last_error.thread_linear;
        }
        if (outBlockX != nullptr) {
            *outBlockX = __curius_host_last_error.block_x;
        }
        if (outBlockYZ != nullptr) {
            *outBlockYZ = __curius_host_last_error.block_yz;
        }
        __curius_host_last_error.Reset();
    }
    return c;
}

// Thrown by a failed check (__curius_trap and the functions below) to end the kernel step of the calling thread there,
// as the thread of the GPU exits: the launcher catches it around the step, and the thread does not run again while the
// other threads of the launch run on. The failure was recorded before the throw
struct __curius_step_abort {};

// The depth of the comparisons of MemoryExtensions.Sort that the thread is running (Sort.hpp).
inline thread_local int __curius_sort_compare_depth = 0;
// Whether the last failure the calling OpenMP thread recorded is the one its launch reports: a using that disposes its
// resource while a failure leaves the using (__curius_using_enter) reads it
inline thread_local bool __curius_failure_reported = false;
// Set while such a Dispose runs after a failure of this thread that its launch reports: a failure of the Dispose then
// replaces it, as C# replaces the exception
inline thread_local bool __curius_failure_replaces = false;

// Records a failure of the calling thread into the slot of its launch (the host slot outside a launch). The first
// failure of a launch wins across OpenMP threads; the managed launch wrapper inspects the slot and throws.
inline void __curius_record_failure(CuriusErrorCode code, const char* message, uint32_t site_id) noexcept
{
    CuriusErrorSlot& slot =
        __curius_active_error_slot != nullptr ? *__curius_active_error_slot : __curius_host_last_error;
    if (__curius_failure_replaces) {
        slot.Replace(code, message, site_id);
        return;
    }
    __curius_failure_reported = slot.Report(code, message, site_id);
}

// [WHY] .NET wraps an exception thrown by the comparison of a sort: IndexOutOfRangeException becomes ArgumentException
// (the comparer is inconsistent) and any other InvalidOperationException (ArraySortHelper.Sort).
inline void __curius_translate_sort_failure(CuriusErrorCode& code, const char*& message) noexcept
{
    if (__curius_sort_compare_depth <= 0) {
        return;
    }
    if (code == CuriusErrorCode::IndexOutOfRange) {
        code = CuriusErrorCode::Argument;
        message = "Unable to sort because the IComparer.Compare() method returns inconsistent results.";
    } else {
        code = CuriusErrorCode::InvalidOperation;
        message = "Failed to compare two elements in the array.";
    }
}

// A construct the CPU dialect cannot execute (e.g. Gpu.InlinePtx): fails with NotSupportedException
[[noreturn]] __CURIUS_COLD inline void __curius_unsupported(const char* message)
{
    __curius_record_failure(CuriusErrorCode::NotSupported, message, 0u);
    throw __curius_step_abort{};
}

// A failed check (e.g. an empty sequence or an index out of range in StackLinq): records the failure and ends the step.
// Declared in Types.hpp, so that CuriusArray<T> can report its argument errors.
[[noreturn]] __CURIUS_COLD inline void __curius_trap(CuriusErrorCode code, const char* message)
{
    __curius_translate_sort_failure(code, message);
    __curius_record_failure(code, message, 0u);
    throw __curius_step_abort{};
}

// The same, with the place of the check in the kernel's error site table
[[noreturn]] __CURIUS_COLD inline void __curius_trap_site(CuriusErrorCode code, uint32_t site_id)
{
    const char* message = nullptr;
    __curius_translate_sort_failure(code, message);
    __curius_record_failure(code, message, site_id);
    throw __curius_step_abort{};
}

[[noreturn]] inline void __curius_trap(CuriusErrorCode code, uint32_t site_id)
{
    __curius_trap_site(code, site_id);
}

// A failure after which the step cannot go on (a shared memory placement that fails, no arm of a switch expression
// matches, a null array read). Every failed check ends the step, so this is __curius_trap under the name that the CUDA
// prelude shares
[[noreturn]] inline void __curius_trap_abort(CuriusErrorCode code, const char* message)
{
    __curius_trap(code, message);
}

[[noreturn]] inline void __curius_trap_abort(CuriusErrorCode code, uint32_t site_id)
{
    __curius_trap_site(code, site_id);
}

// --- The stack of the running GPU thread (a function that can call itself checks it, RecursionCycles) ---
// C# fails a call that finds the stack exhausted (StackOverflowException, which a program cannot catch); Curius fails it with
// InsufficientExecutionStackException from the place of the function, as RuntimeHelpers.EnsureSufficientExecutionStack
// does, before the stack is gone.

// The lowest address that the stack of the running GPU thread may reach before a call of a recursive device function
// fails: the low end of the stack plus a margin for one more frame, its calls that do not recurse and the unwinding of
// the failure (CoreCLR keeps 128 KiB for TryEnsureSufficientExecutionStack). 0 until the calling OS thread has asked; the
// stack model sets it to the stack of each GPU thread it resumes (StackThreads.hpp)
inline thread_local uintptr_t __curius_stack_floor = 0;

// [WHY] A check asks for the large frames that run until the next one (__curius_ensure_stack_check); the margin holds
// the rest. Raising the failure takes stack of its own below the last frame: on Windows x64 the C++ throw dispatches
// through RaiseException and runs the catch before the stack is unwound, and the OS keeps its own guard pages above the
// low end of the stack. With a margin of 64 KiB, a frame of 40 KiB ended the process there instead of failing the call
inline constexpr uintptr_t __curius_stack_margin_bytes = 128u * 1024u;

inline uintptr_t __curius_stack_floor_of(uintptr_t low, uintptr_t high) noexcept
{
    const uintptr_t half = (high - low) / 2;
    return low + (half < __curius_stack_margin_bytes ? half : __curius_stack_margin_bytes);
}

#if defined(_WIN32)
extern "C" {
__declspec(dllimport) void __stdcall GetCurrentThreadStackLimits(unsigned long long* low, unsigned long long* high);
}
#elif defined(__linux__)
#include <pthread.h>
#endif

// The floor of the stack that the calling thread (or fiber) runs on; 1 (never reached, no check) when the platform does
// not say where the stack is, and 0 when a Linux lookup fails, so that the next recursive call asks the OS again rather
// than caching a floor that turns the check off for the rest of the thread's life
inline uintptr_t __curius_os_stack_floor() noexcept
{
#if defined(_WIN32)
    unsigned long long low = 0;
    unsigned long long high = 0;
    GetCurrentThreadStackLimits(&low, &high);
    return high > low ? __curius_stack_floor_of(static_cast<uintptr_t>(low), static_cast<uintptr_t>(high)) : 1u;
#elif defined(__linux__)
    pthread_attr_t attributes;
    if (pthread_getattr_np(pthread_self(), &attributes) != 0) {
        return 0u;
    }
    void* low = nullptr;
    size_t size = 0;
    const int result = pthread_attr_getstack(&attributes, &low, &size);
    pthread_attr_destroy(&attributes);
    if (result != 0 || size == 0) {
        return 0u;
    }
    const uintptr_t bottom = reinterpret_cast<uintptr_t>(low);
    return __curius_stack_floor_of(bottom, bottom + size);
#else
    return 1u;
#endif
}

[[noreturn]] __CURIUS_COLD inline void __curius_stack_exhausted(uint32_t site_id)
{
    __curius_trap_site(CuriusErrorCode::InsufficientExecutionStack, site_id);
}

[[noreturn]] __CURIUS_COLD inline void __curius_stack_exhausted(const char* message)
{
    __curius_trap(CuriusErrorCode::InsufficientExecutionStack, message);
}

// The first statement of a device function, struct member or local function that can call itself (RecursionCycles). The
// site is the error site of the function (uint32_t) or a message that names it (const char*). <reserve> is what the
// function uses until the next check beyond the margin, when that is large (RecursionStackReserve): the frames of the
// functions it calls and of the next level of the recursion, which their prologues allocate before any check runs
template <typename TSite>
inline void __curius_ensure_stack_check(TSite site, uintptr_t reserve)
{
    uintptr_t floor = __curius_stack_floor;
    if (floor == 0) {
        floor = __curius_os_stack_floor();
        __curius_stack_floor = floor;
    }
    const uintptr_t stack = reinterpret_cast<uintptr_t>(__curius_stack_pointer());
    if (stack < floor || stack - floor < reserve) {
        __curius_stack_exhausted(site);
    }
}

// [WHY] The check lives in a local that the function keeps until it returns, and its destructor runs after the
// recursive call. Without that, GCC and Clang at -O2 turn the recursion of `n == 0 ? 0 : 1 + F(n - 1)` (a call in tail
// position, or one followed only by an addition) into a loop: the stack never grows, the check never fails, and a
// depth that C# overflows runs to the end. The empty volatile asm in the destructor is no instruction; it only keeps
// the call from being the last thing the function does. MSVC does not make that transformation.
struct __curius_stack_scope {
    template <typename TSite>
    explicit __curius_stack_scope(TSite site, uintptr_t reserve = 0)
    {
        __curius_ensure_stack_check(site, reserve);
    }
    __curius_stack_scope(const __curius_stack_scope&) = delete;
    __curius_stack_scope& operator=(const __curius_stack_scope&) = delete;
#if defined(__GNUC__) || defined(__clang__)
    ~__curius_stack_scope() { __asm__ volatile("" ::: "memory"); }
#endif
};
#define __curius_ensure_stack(...) __curius_stack_scope __curius_stack_scope_local(__VA_ARGS__)

// The failure path of a using on the CPU. The transpiler writes the body of a using in a try, and its catch disposes
// the resource as C# runs Dispose in a finally, then rethrows (UsingCpuEmitter):
//   catch (...) { int o = __curius_using_enter(); try { r.__curius_dispose(); } catch (...) {
//   __curius_using_dispose_failed(); } __curius_using_leave(o); throw; }
// A failure of that Dispose ends there: when the failure in flight is a failed check of this thread (recorded) that
// its launch reports, the new failure replaces it, as the exception of a finally replaces the one in flight in C#.
// [WHY] The helpers are cold and take no address of the resource, so that the normal path of the using keeps the
// resource in registers (GCC keeps a local in memory once its address escapes) and is the body followed by the call of
// Dispose.

// Starts the Dispose of a failure: returns the state to restore (__curius_using_leave)
__CURIUS_COLD inline int __curius_using_enter() noexcept
{
    bool recorded = false;
    try {
        throw;
    } catch (const __curius_step_abort&) {
        recorded = true;
    } catch (...) {
        // Any other exception (std::bad_alloc) was not recorded as a failed check; the launcher records it
    }
    int outer = __curius_failure_replaces ? 1 : 0;
    __curius_failure_replaces = recorded && __curius_failure_reported;
    return outer;
}

// The same for a using of a function that can call itself (RecursionCycles): its catch only keeps the exception and
// leaves, and the Dispose runs after it with the exception in pending (UsingCpuEmitter).
// [WHY] MSVC runs the funclet of a catch below the frame that threw, and the throw inside it starts the next unwinding
// lower still: a Dispose in the catch of every level of a recursion that has run out of stack would use more stack at each
// level and end the process
__CURIUS_COLD inline int __curius_using_enter(const std::exception_ptr& pending) noexcept
{
    bool recorded = false;
    try {
        std::rethrow_exception(pending);
    } catch (const __curius_step_abort&) {
        recorded = true;
    } catch (...) {
        // Any other exception (std::bad_alloc) was not recorded as a failed check; the launcher records it
    }
    int outer = __curius_failure_replaces ? 1 : 0;
    __curius_failure_replaces = recorded && __curius_failure_reported;
    return outer;
}

// A failure of that Dispose: a failed check was recorded (or replaced) before the throw
__CURIUS_COLD inline void __curius_using_dispose_failed() noexcept
{
    try {
        throw;
    } catch (const __curius_step_abort&) {
        // Recorded before the throw
    } catch (const std::bad_alloc&) {
        __curius_record_failure(CuriusErrorCode::InvalidOperation,
                                "Curius: the native CPU path could not allocate memory for a kernel step", 0u);
    } catch (...) {
        // No other exception reaches a kernel step
    }
}

__CURIUS_COLD inline void __curius_using_leave(int outer) noexcept
{
    __curius_failure_replaces = outer != 0;
}

// The array that an array-typed C# expression reads (Length, an element, foreach): a null array ends the step with
// NullReferenceException, as C# throws (#706). The step
// ends (__curius_trap_abort) because the read would dereference nullptr next. An rvalue is returned by value, so that a
// range-based for over it does not keep a reference to a destroyed temporary. The place is the site of the kernel's
// error site table (uint32_t) or, in a device function, a message that names it (const char*)
template <typename A, typename S>
inline A __curius_array_ref(A&& array, S site)
{
    if (array.data == nullptr)
    {
        __curius_trap_abort(CuriusErrorCode::NullReference, site);
    }
    return static_cast<A&&>(array);
}

// The call of a delegate that may be null. C# throws NullReferenceException at the call, after the delegate and the
// arguments are evaluated (callvirt Invoke), which an empty std::function does not: it throws std::bad_function_call,
// which nothing catches. __curius_delegate_call(<delegate>)(<site>, <arguments>) tests the delegate in the call, so
// the C++17 order is the C# order: the delegate (the postfix expression), then the arguments, then the check. The place
// is as for __curius_array_ref. A std::function and a function pointer can be null; a closure cannot
template <typename T>
struct __curius_delegate_nullable : std::false_type {};
template <typename Signature>
struct __curius_delegate_nullable<std::function<Signature>> : std::true_type {};
template <typename R, typename... P>
struct __curius_delegate_nullable<R (*)(P...)> : std::true_type {};

template <typename F>
struct __curius_delegate_target
{
    F&& delegate_value;

    template <typename S, typename... A>
    inline decltype(auto) operator()(S site, A&&... args) const
    {
        if constexpr (__curius_delegate_nullable<std::remove_cv_t<std::remove_reference_t<F>>>::value)
        {
            if (!delegate_value)
            {
                __curius_trap_abort(CuriusErrorCode::NullReference, site);
            }
        }
        return delegate_value(static_cast<A&&>(args)...);
    }
};

template <typename F>
inline __curius_delegate_target<F> __curius_delegate_call(F&& delegate_value)
{
    return __curius_delegate_target<F>{static_cast<F&&>(delegate_value)};
}

// A copy of a delegate whose type has no name to write (a closure on the device): the value that an argument held when it
// was evaluated, not the variable that a later write changes (an in argument written as an assignment)
template <typename F>
inline std::decay_t<F> __curius_delegate_copy(const F& delegate_value)
{
    return delegate_value;
}

// delegate == null and delegate is null
template <typename F>
inline bool __curius_delegate_is_null(const F& delegate_value)
{
    if constexpr (__curius_delegate_nullable<std::remove_cv_t<F>>::value)
    {
        return !delegate_value;
    }
    else
    {
        return false;
    }
}

// The ArraySegment<T> that a foreach reads: a default one has no array, which C# reports as InvalidOperationException
// ("The underlying array is null.") when the loop starts. The place is as for __curius_array_ref
template <typename A, typename S>
inline A __curius_segment_ref(A&& segment, S site)
{
    if (segment.data == nullptr)
    {
        __curius_trap_abort(CuriusErrorCode::InvalidOperation, site);
    }
    return static_cast<A&&>(segment);
}

// The array that a StackLinq query starts from (AsStackEnumerable, or the source of a fused chain): a null array fails
// as the C# method throws ArgumentNullException ("source"). The place is as for __curius_array_ref
template <typename A, typename S>
inline A __curius_source_argument(A&& array, S site)
{
    if (array.data == nullptr)
    {
        __curius_trap_abort(CuriusErrorCode::ArgumentNull, site);
    }
    return static_cast<A&&>(array);
}

// The element array[index] as a location, with the check of __curius_array_ref. The array and the index are both
// evaluated before the check, as C# evaluates them before ldelem / stelem throws (#706)
template <typename A, typename I, typename S>
inline decltype(auto) __curius_array_at(A&& array, I index, S site)
{
    if (array.data == nullptr)
    {
        __curius_trap_abort(CuriusErrorCode::NullReference, site);
    }
    return array[index];
}

// The element segment[index] of an ArraySegment<T> as a location: ArgumentOutOfRangeException for an index outside
// [0, Count), as the indexer of the C# type throws it. A default segment has no elements (length 0 and no data) and
// so has an empty one: every index fails. The segment and the index are both evaluated before the check, as for
// __curius_array_at
template <typename A, typename I, typename S>
inline decltype(auto) __curius_segment_at(A&& segment, I index, S site)
{
    if (static_cast<unsigned long long>(static_cast<long long>(index)) >= static_cast<unsigned long long>(segment.length))
    {
        __curius_trap_abort(CuriusErrorCode::ArgumentOutOfRange, site);
    }
    return segment[index];
}

// The index of an element of a fixed-size array, a stack array (T name[N]) or an [InlineArray] struct: C# throws
// IndexOutOfRangeException for an index outside [0, length) when it reads or stores the element, and a negative index
// is a large unsigned one. The index is returned as it was written, so that the element is still array[index]. The
// place is as for __curius_array_ref
template <typename I, typename S>
inline I __curius_element_index(I index, int length, S site)
{
    if (static_cast<unsigned long long>(static_cast<long long>(index)) >= static_cast<unsigned long long>(length))
    {
        __curius_trap_abort(CuriusErrorCode::IndexOutOfRange, site);
    }
    return index;
}

// The array of Gpu.NotNull(array): a null array ends the step with NullReferenceException, as the C# method throws
template <typename A, typename S>
inline A __curius_array_not_null(A&& array, S site)
{
    if (array.data == nullptr)
    {
        __curius_trap_abort(CuriusErrorCode::NullReference, site);
    }
    return static_cast<A&&>(array);
}

// n.Value and (T)n of a C# Nullable: a Nullable without a value ends the step with InvalidOperationException. The value
// is returned as a copy, as the C# property returns it. The place is as for __curius_array_ref
template <typename T, typename S>
inline T __curius_nullable_value(const System_Nullable<T>& nullable, S site)
{
    if (!nullable.HasValue)
    {
        __curius_trap_abort(CuriusErrorCode::InvalidOperation, site);
    }
    return nullable.Value;
}

// A by-value struct argument of a device function whose parameter reaches non-nullable array fields (#1409, #2044):
// each check tests one field with its own site as __curius_array_ref checks an array, at the call, and the struct
// is passed on
template <typename T, typename... Check>
inline T __curius_struct_ref(T&& value, Check... check)
{
    (static_cast<void>(check(value)), ...);
    return static_cast<T&&>(value);
}

// Marks the comparison of a sort that the thread is running, while it lives (Sort.hpp)
struct __curius_sort_compare_scope
{
    inline __curius_sort_compare_scope() noexcept { __curius_sort_compare_depth++; }
    inline ~__curius_sort_compare_scope() { __curius_sort_compare_depth--; }
};
