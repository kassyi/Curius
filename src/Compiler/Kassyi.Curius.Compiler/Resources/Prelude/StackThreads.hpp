// --- One stack per GPU thread (CuriusNativeBarrierModel=Stack) ---
// A kernel that reaches Gpu.SyncThreads() or a warp collective runs as it is written, each GPU thread of a block on a
// stack of its own, all on the OpenMP thread that runs the block. A thread leaves its stack only at Gpu.SyncThreads(), at
// a warp collective, where a thread-dependent branch ends in a method that reaches Warp.ActiveMask(), and when it ends;
// the launcher's rounds decide which thread runs next, as they do for a state machine.

// The address space reserved for each stack. Only the pages a thread touches are committed
#ifndef __CURIUS_STACK_RESERVE_BYTES
#define __CURIUS_STACK_RESERVE_BYTES (1024u * 1024u)
#endif

#if defined(__SANITIZE_ADDRESS__)
#define __CURIUS_STACK_ASAN 1
#elif defined(__has_feature)
#if __has_feature(address_sanitizer)
#define __CURIUS_STACK_ASAN 1
#endif
#endif

// Under AddressSanitizer every stack reserves four times as many bytes (the default and a value of
// CuriusNativeStackBytes alike): the redzones of the frames and the fake stack calls make the frames of the same code
// larger. The limits on the stacks a thread keeps scale with it
#if defined(__CURIUS_STACK_ASAN)
#define __CURIUS_STACK_ASAN_SCALE 4u
#include <cassert>
#include <sanitizer/asan_interface.h>
#include <sanitizer/common_interface_defs.h>
#else
#define __CURIUS_STACK_ASAN_SCALE 1u
#endif
#define __CURIUS_STACK_EFFECTIVE_RESERVE_BYTES \
    (static_cast<size_t>(__CURIUS_STACK_RESERVE_BYTES) * __CURIUS_STACK_ASAN_SCALE)
// [WHY] The stack range that the sanitizer is told about is read from the thread information block, which is known for
// x64
#if defined(__CURIUS_STACK_ASAN) && defined(_WIN32) && !defined(_M_X64)
#error "A kernel of this module runs on CPU stacks, which AddressSanitizer on Windows supports for x64 only"
#endif

// An instrumented local of the frame that leaves a stack for good would stay poisoned: the code that runs after the
// last switch of a GPU thread is not instrumented
#if defined(__CURIUS_STACK_ASAN) && !defined(_WIN32)
#define __CURIUS_STACK_NO_ASAN __attribute__((no_sanitize("address")))
#else
#define __CURIUS_STACK_NO_ASAN
#endif

#ifdef _OPENMP
#include <omp.h>
#endif

#if defined(_WIN32)
#include <excpt.h>
extern "C" {
__declspec(dllimport) void* __stdcall CreateFiberEx(size_t commitSize, size_t reserveSize, unsigned long flags,
    void (__stdcall* start)(void*), void* parameter);
__declspec(dllimport) void __stdcall SwitchToFiber(void* fiber);
__declspec(dllimport) void __stdcall DeleteFiber(void* fiber);
__declspec(dllimport) void* __stdcall ConvertThreadToFiberEx(void* parameter, unsigned long flags);
__declspec(dllimport) int __stdcall ConvertFiberToThread(void);
__declspec(dllimport) int __stdcall IsThreadAFiber(void);
__declspec(dllimport) void __stdcall RaiseException(unsigned long code, unsigned long flags,
    unsigned long argumentCount, const uintptr_t* arguments);
}
#elif defined(__linux__) && defined(__x86_64__)
#include <atomic>
#include <cerrno>
#include <fcntl.h>
#include <mutex>
#include <new>
#include <signal.h>
#include <sys/mman.h>
#include <sys/syscall.h>
#include <ucontext.h>
#include <unistd.h>
extern "C" void __curius_stack_switch(void** save, void* load);
extern "C" void __curius_stack_trampoline();
// System V x86-64: callee-saved rbx rbp r12-r15, mxcsr and the x87 control word. Every translation unit of a split
// module includes this header, so both functions sit in one COMDAT group, which the linker keeps once, as it does for
// an inline function.
__asm__(
    ".pushsection .text.__curius_stack_switch,\"axG\",@progbits,__curius_stack_switch,comdat\n"
    ".globl __curius_stack_switch\n.hidden __curius_stack_switch\n"
    ".type __curius_stack_switch,@function\n__curius_stack_switch:\n"
    "  pushq %rbp\n  pushq %rbx\n  pushq %r12\n  pushq %r13\n  pushq %r14\n  pushq %r15\n"
    "  subq $8, %rsp\n  stmxcsr (%rsp)\n  fnstcw 4(%rsp)\n"
    "  movq %rsp, (%rdi)\n  movq %rsi, %rsp\n"
    "  ldmxcsr (%rsp)\n  fldcw 4(%rsp)\n  addq $8, %rsp\n"
    "  popq %r15\n  popq %r14\n  popq %r13\n  popq %r12\n  popq %rbx\n  popq %rbp\n  ret\n"
    ".size __curius_stack_switch,.-__curius_stack_switch\n"
    ".globl __curius_stack_trampoline\n.hidden __curius_stack_trampoline\n"
    ".type __curius_stack_trampoline,@function\n__curius_stack_trampoline:\n"
    "  movq %r13, %rdi\n  callq *%r12\n  ud2\n.size __curius_stack_trampoline,.-__curius_stack_trampoline\n"
    ".popsection\n");
#else
#error "A kernel of this module runs on CPU stacks, which only Windows and x86-64 Linux support"
#endif

struct __curius_stack_block_base;

// One GPU thread. The first three members are the ones the launcher's rounds read from a state machine context
struct __curius_stack_thread {
    int __curius_state = 0;                          // -1 once the thread has ended
    bool __curius_yielded_for_grid_sync = false;     // never set by this model
    bool __curius_yielded_for_block_barrier = false; // waits at Gpu.SyncThreads() until the launcher releases the block
    bool started = false;
    bool has_warp_state = false;                     // a __curius_stack_warp_thread
    bool overflowed = false;                         // set by SEH / SIGSEGV handler on stack guard hit
    bool overflow_reported = false;                  // prevents duplicate failure recording in __curius_stack_resume
    __curius_stack_block_base* block = nullptr;
    void* stack = nullptr;                           // Windows: the fiber. Linux: the base of the mapping
    size_t reserve = 0;                              // reserved bytes of this stack
    // Windows x64: the bytes this stack has committed (0 where not known)
    size_t committed = 0;
    void* sp = nullptr;                              // Linux: the stack pointer saved while the thread does not run
    uintptr_t floor = 0;                             // __curius_stack_floor while this thread runs; 0 = ask the OS
    // AddressSanitizer only (the members exist in every build, so that translation units built with and without it
    // agree on the layout). Linux: the fake stack of the frames of this thread while it does not run, which the thread
    // takes back when it runs and the launcher destroys when it drops the thread. Windows x64: the range the stack has
    // used, which the launcher clears of poison when it drops a thread that has not ended
    void* asan_fake = nullptr;
    uintptr_t asan_stack_base = 0;
    uintptr_t asan_stack_limit = 0;
};

// A GPU thread of a kernel that reaches a warp collective: the members that the warp functions of WarpAndHints.hpp read
// from a state machine context, under the same names, so that the launcher's rounds and the meeting of the lanes are
// the ones of the state machine. Only a kernel that reaches Warp.ActiveMask() enters the reconvergence regions; for any
// other kernel they stay empty, and the warp functions answer as for a context without them
struct __curius_stack_warp_thread : __curius_stack_thread {
    __curius_stack_warp_thread* __curius_all_contexts = nullptr;
    __curius_warp_record __curius_warp_records[2] = {};
    uint32_t __curius_warp_record_next = 0;
    uint32_t __curius_warp_round = 0;
    bool __curius_warp_waiting = false;
    uint64_t __curius_warp_keys[__curius_warp_key_capacity] = {};
    uint32_t __curius_warp_call_keybase = 0;
    __curius_warp_instance __curius_warp_regions[16] = {};
    uint32_t __curius_warp_region_depth = 0;
    bool __curius_warp_reconverging = false;
    uint32_t __curius_warp_reconverge_round = 0;
    const char* __curius_warp_reconverge_location = nullptr;
    uint32_t __curius_warp_decided_round = 0;
    bool __curius_warp_may_pass = false;
    // The visit counts of the collectives of the kernel, a local array on this thread's stack, and their number
    uint32_t* __curius_warp_visit_root = nullptr;
    uint32_t __curius_warp_visit_size = 0;
    // How the thread called each collective, in the slots of the frames of the kernel (WarpFrameLayout); empty until the
    // kernel sets their number. [WHY] Not on the stack of the thread: the other lanes read it after the thread has exited
    std::vector<__curius_warp_call> __curius_warp_calls;
};

// Floating-point control registers captured on the calling thread before entering OpenMP
struct __curius_stack_fp_state {
    uint32_t mxcsr = 0;
    uint16_t fcw = 0;
};

inline __curius_stack_fp_state __curius_stack_capture_fp() noexcept {
    __curius_stack_fp_state state{};
#if defined(__linux__) && defined(__x86_64__)
    __asm__ __volatile__("stmxcsr %0\n\tfnstcw %1" : "=m"(state.mxcsr), "=m"(state.fcw));
#endif
    return state;
}

struct __curius_stack_pool;
inline thread_local const __curius_stack_pool* __curius_stack_owner = nullptr;
inline thread_local uint64_t __curius_stack_created_count = 0;

extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE uint64_t __curius_stack_get_created_count() noexcept {
    return __curius_stack_created_count;
}

// The stacks that one OS thread keeps between launches, per module: at most this many, and at most this much reserve.
// A block of up to 256 GPU threads (the common size) finds all its stacks again in the next launch
inline constexpr size_t __curius_stack_keep_count = 256;
inline constexpr size_t __curius_stack_keep_bytes = 256u * 1024u * 1024u * __CURIUS_STACK_ASAN_SCALE;
// Windows x64: a fiber whose stack has committed more than this is not kept, as its pages stay committed while it lives
inline constexpr size_t __curius_stack_keep_commit_bytes = 64u * 1024u * __CURIUS_STACK_ASAN_SCALE;

struct __curius_stack_free_entry {
    void* stack = nullptr;
    size_t reserve = 0;
    size_t committed = 0;   // Windows x64: the bytes its stack has committed (0 where it is not known)
};

// The free stacks of the calling OS thread, kept between launches. Trivially destructible: the destructor of
// __curius_stack_kept_release empties it when the thread ends
struct __curius_stack_kept_state {
    std::vector<__curius_stack_free_entry>* free = nullptr; // created by the first release on the thread
    size_t counted = 0;              // the entries this thread counts in __curius_stack_kept_total
    bool closed = false;             // the release ran: a launch after it keeps nothing
    bool release_registered = false; // __curius_stack_kept_release is constructed on this thread
};

inline thread_local __curius_stack_kept_state __curius_stack_kept{};

// The stacks that all threads keep. Linux: two VMAs each
inline std::atomic<size_t> __curius_stack_kept_total{0};

// The stacks of one OpenMP thread for one launch: the fiber of the thread and the floating-point state of the launch.
// The free stacks are the thread's (__curius_stack_kept), so that the next launch on the thread finds them
struct __curius_stack_pool {
    // Windows: the fiber of the OpenMP thread. Linux: its stack pointer while a GPU thread runs
    void* scheduler = nullptr;
    bool converted = false;      // Windows: this pool made the OpenMP thread a fiber
    __curius_stack_fp_state fp{};
    const __curius_stack_pool* previous_owner = nullptr;
    // AddressSanitizer on Linux: the fake stack of the launcher while a GPU thread runs, and the bounds of the
    // launcher's stack as the last switch to a GPU thread reported them (the stack that thread leaves for)
    void* asan_save = nullptr;
    const void* asan_bottom = nullptr;
    size_t asan_size = 0;
    explicit __curius_stack_pool(__curius_stack_fp_state initialFp = __curius_stack_capture_fp()) noexcept
        : fp(initialFp), previous_owner(__curius_stack_owner) {
        __curius_stack_owner = this;
    }
    __curius_stack_pool(const __curius_stack_pool&) = delete;
    __curius_stack_pool& operator=(const __curius_stack_pool&) = delete;
    // a kept stack of that size or a new one; throws std::bad_alloc
    __curius_stack_free_entry acquire(size_t reserveBytes);
    void release(const __curius_stack_free_entry& entry) noexcept;  // into the thread's free stacks, else destroy
    static void destroy(void* stack, size_t reserveBytes) noexcept; // DeleteFiber / munmap
    ~__curius_stack_pool() noexcept;     // __curius_stack_trim_kept(); Windows: ConvertFiberToThread() when converted
};

inline void __curius_stack_drop_kept() noexcept;

// Frees the stacks the thread keeps when the thread ends. A launch from a thread_local destructor that runs after this
// one keeps nothing (closed).
// [WHY] The constructor stores into the state, so this object is initialized at its first use on each thread: MSVC
// registers the destructor of a thread_local that is initialized as a constant only on threads that start after the
// module is loaded, so a thread that ran before (a .NET thread) would never free its stacks
struct __curius_stack_kept_release {
    __curius_stack_kept_release() noexcept { __curius_stack_kept.release_registered = true; }
    __curius_stack_kept_release(const __curius_stack_kept_release&) = delete;
    __curius_stack_kept_release& operator=(const __curius_stack_kept_release&) = delete;
    void arm() noexcept {}
    ~__curius_stack_kept_release() noexcept {
        __curius_stack_drop_kept();
        __curius_stack_kept.closed = true;
    }
};

inline thread_local __curius_stack_kept_release __curius_stack_kept_releaser;

// The free stacks of the calling thread, created at the first use; nullptr when that allocation fails
inline std::vector<__curius_stack_free_entry>* __curius_stack_kept_list() noexcept {
    __curius_stack_kept_state& state = __curius_stack_kept;
    if (state.free == nullptr) {
        state.free = new (std::nothrow) std::vector<__curius_stack_free_entry>();
        if (state.free != nullptr && !state.release_registered) {
            __curius_stack_kept_releaser.arm();
        }
    }
    return state.free;
}

// The stacks the calling thread keeps, read by the tests
extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE uint64_t __curius_stack_get_kept_count() noexcept {
    return __curius_stack_kept.free != nullptr ? __curius_stack_kept.free->size() : 0;
}

// The stacks all threads keep, read by the tests
extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE uint64_t __curius_stack_get_kept_total() noexcept {
    return __curius_stack_kept_total.load(std::memory_order_relaxed);
}

// What the stacks of GPU threads that were dropped left in AddressSanitizer's state (a fake stack that was not
// destroyed, poison in the range of a stack), counted when a stack is released or destroyed; 0 in a build without it.
// The tests read the difference over a launch
inline std::atomic<uint64_t> __curius_stack_asan_residue{0};

extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE uint64_t __curius_stack_get_asan_residue_count() noexcept {
    return __curius_stack_asan_residue.load(std::memory_order_relaxed);
}

// One block, apart from the type of its GPU threads
struct __curius_stack_block_base {
    __curius_stack_pool& pool;
    void (*run)(void*) = nullptr;        // runs the kernel body once, for the calling GPU thread
    void* argument = nullptr;
    const char* kernel = nullptr;
    std::exception_ptr pending;          // an exception of a GPU thread that is not a failed check
    __curius_stack_block_base(__curius_stack_pool& stacks, void (*body)(void*), void* bodyArgument,
                              const char* kernelName = nullptr) noexcept
        : pool(stacks), run(body), argument(bodyArgument), kernel(kernelName) {}
};

// The GPU threads of one block: __curius_stack_thread, or __curius_stack_warp_thread for a kernel that reaches a warp
// collective
template <typename TThread>
struct __curius_stack_block_of : __curius_stack_block_base {
    std::vector<TThread> threads;
    template <typename TBody>
    __curius_stack_block_of(__curius_stack_pool& stacks, uint32_t threadCount, TBody& body,
                            const char* kernelName = nullptr);
    ~__curius_stack_block_of() noexcept;
};

using __curius_stack_block = __curius_stack_block_of<__curius_stack_thread>;
using __curius_stack_warp_block = __curius_stack_block_of<__curius_stack_warp_thread>;

// The threads of a block see each other's warp state, as the contexts of a state machine do
inline void __curius_stack_bind_threads(std::vector<__curius_stack_thread>&) noexcept {}

inline void __curius_stack_bind_threads(std::vector<__curius_stack_warp_thread>& threads) noexcept {
    for (__curius_stack_warp_thread& thread : threads) {
        thread.has_warp_state = true;
        thread.__curius_all_contexts = threads.data();
    }
}

// The GPU thread that runs on the calling OpenMP thread, or nullptr while the launcher runs
inline thread_local __curius_stack_thread* __curius_stack_current = nullptr;

// The launches that have run on native stacks on the calling thread, read by the differential harness
inline thread_local uint64_t __curius_stack_launch_count = 0;

extern "C" __declspec(dllexport) CURIUS_EXPORT_INLINE uint64_t __curius_stack_get_launch_count() noexcept {
    return __curius_stack_launch_count;
}

// The whole life of one GPU thread on its stack. No exception leaves it
__noinline__ inline void __curius_stack_run_current() noexcept {
    __curius_stack_thread* self = __curius_stack_current;
    try {
        self->block->run(self->block->argument);
    } catch (const __curius_step_abort&) {
        // The failure was recorded before the throw: the thread has ended, the others run on
    } catch (...) {
        self->block->pending = std::current_exception();
    }
    self->__curius_state = -1;
    self->__curius_yielded_for_block_barrier = false;
    self->__curius_yielded_for_grid_sync = false;
}

#if defined(_WIN32)
// Replaces the last exception that CoreCLR remembers for the OS thread, after a stack overflow on a fiber.
// [WHY] CoreCLR keeps a pointer to the record of the last exception, which lies on the stack that overflowed. While
// that exception is a stack overflow, a C++ throw whose own record lies at a lower address reads the old record through
// the pointer (SaveCurrentExceptionInfo), and the process ends when the fiber was deleted in between. The code (0xE0
// and "CUR") is not the one of a C++ exception, for which the replacement would depend on the addresses of the records
__noinline__ inline void __curius_stack_forget_overflow() noexcept {
    __try {
        RaiseException(0xE0435552u, 0, 0, nullptr);
    } __except (1) {
    }
}

inline void __curius_stack_run_guarded(__curius_stack_thread* self) noexcept {
    // The fiber is on its own stack here, which GetCurrentThreadStackLimits reports
    self->floor = __curius_os_stack_floor();
#if defined(__CURIUS_STACK_ASAN) && defined(_M_X64)
    self->asan_stack_base = static_cast<uintptr_t>(__readgsqword(0x08));
#endif
    __curius_stack_floor = self->floor;
    __try {
        __curius_stack_run_current();
    } __except (GetExceptionCode() == 0xC00000FDu ? 1 : 0) {
        __curius_stack_forget_overflow();
        self->overflowed = true;
        self->__curius_state = -1;
        self->__curius_yielded_for_block_barrier = false;
        self->__curius_yielded_for_grid_sync = false;
    }
}

inline void __stdcall __curius_stack_fiber_main(void*) {
    for (;;) {
        __curius_stack_run_guarded(__curius_stack_current);
#if defined(_M_X64)
        // NT_TIB StackBase (gs:0x08) and StackLimit (gs:0x10) of this fiber: the bytes its stack has committed so far
        __curius_stack_current->committed = static_cast<size_t>(__readgsqword(0x08) - __readgsqword(0x10));
#endif
#if defined(__CURIUS_STACK_ASAN) && defined(_M_X64)
        __curius_stack_current->asan_stack_limit = static_cast<uintptr_t>(__readgsqword(0x10));
#endif
        SwitchToFiber(__curius_stack_current->block->pool.scheduler);
    }
}
#elif defined(__linux__) && defined(__x86_64__)
inline constexpr size_t __curius_stack_guard_bytes = 64u * 1024u;

inline long __curius_current_tid() noexcept {
    return static_cast<long>(::syscall(SYS_gettid));
}

struct __curius_altstack_node {
    std::atomic<long> tid{0};
    std::atomic<__curius_stack_thread*> current{nullptr};
    __curius_altstack_node* next{nullptr};
};

inline void __curius_stack_range_of(
    const __curius_stack_thread* thread,
    char** low,
    char** guardEnd,
    char** top) noexcept {
    char* base = static_cast<char*>(thread->stack);
    if (low != nullptr) {
        *low = base;
    }
    if (guardEnd != nullptr) {
        *guardEnd = base + __curius_stack_guard_bytes;
    }
    if (top != nullptr) {
        uintptr_t rawTop = reinterpret_cast<uintptr_t>(base + thread->reserve);
        *top = reinterpret_cast<char*>(rawTop & ~static_cast<uintptr_t>(15));
    }
}

#if !defined(__CURIUS_STACK_ASAN)
inline constexpr size_t __curius_altstack_bytes = 64u * 1024u;

// The signal stack this prelude gave an OS thread, and its entry in the list the handler reads
struct __curius_altstack_tls {
    bool installed = false;
    __curius_altstack_node* node = nullptr;
    void* alt = nullptr;
    stack_t previous{};
    bool release_registered = false; // __curius_tls_release is constructed, so its destructor runs at the thread end
};

inline thread_local __curius_altstack_tls __curius_tls_state{};

// At the end of the thread the entry is freed for another thread (tid 0) and the signal stack the thread had before
// is put back, and ours is unmapped. A launch from a thread_local destructor that runs after this one installs again.
// [WHY] The state is a trivially destructible object of its own: the stores of a destructor to the members of its own
// object are dead once that object ends, and the compiler drops them, so a later launch would find the state still
// installed while the handler no longer finds the entry
struct __curius_altstack_release {
    bool armed = false;
    ~__curius_altstack_release() noexcept {
        __curius_altstack_tls& state = __curius_tls_state;
        if (state.node != nullptr) {
            state.node->current.store(nullptr, std::memory_order_release);
            state.node->tid.store(0, std::memory_order_release);
            state.node = nullptr;
        }
        if (state.alt != nullptr) {
            stack_t now{};
            if (::sigaltstack(nullptr, &now) == 0 && now.ss_sp == state.alt && (now.ss_flags & SS_ONSTACK) == 0) {
                stack_t restore = state.previous;
                restore.ss_flags = (state.previous.ss_flags & SS_DISABLE) != 0 ? SS_DISABLE : 0;
                if (::sigaltstack(&restore, nullptr) == 0) {
                    ::munmap(state.alt, __curius_altstack_bytes);
                }
            }
            state.alt = nullptr;
        }
        state.installed = false;
    }
};

inline thread_local __curius_altstack_release __curius_tls_release{};

inline std::once_flag __curius_segv_once;
inline struct sigaction __curius_prev_sigsegv{};
inline std::atomic<__curius_altstack_node*> __curius_altstack_head{nullptr};

inline void __curius_forward_sigsegv(int sig, siginfo_t* info, void* uctx) noexcept;

inline void __curius_segv_handler(int sig, siginfo_t* info, void* uctx) noexcept {
    const long tid = __curius_current_tid();
    if (tid <= 0) {
        __curius_forward_sigsegv(sig, info, uctx);
        return;
    }
    __curius_stack_thread* self = nullptr;
    for (const __curius_altstack_node* node = __curius_altstack_head.load(std::memory_order_acquire);
         node != nullptr;
         node = node->next) {
        if (node->tid.load(std::memory_order_acquire) == tid) {
            __curius_stack_thread* candidate = node->current.load(std::memory_order_acquire);
            if (candidate != nullptr) {
                self = candidate;
                break;
            }
        }
    }
    if (self == nullptr || self->stack == nullptr || info == nullptr) {
        __curius_forward_sigsegv(sig, info, uctx);
        return;
    }
    char* low = nullptr;
    char* guardEnd = nullptr;
    __curius_stack_range_of(self, &low, &guardEnd, nullptr);
    const uintptr_t addr = reinterpret_cast<uintptr_t>(info->si_addr);
    if (addr < reinterpret_cast<uintptr_t>(low) || addr >= reinterpret_cast<uintptr_t>(guardEnd)) {
        __curius_forward_sigsegv(sig, info, uctx);
        return;
    }
    self->overflowed = true;
    self->__curius_state = -1;
    self->__curius_yielded_for_block_barrier = false;
    self->__curius_yielded_for_grid_sync = false;
    if (uctx != nullptr) {
        const auto* uc = static_cast<const ucontext_t*>(uctx);
        sigset_t restoreMask = uc->uc_sigmask;
        ::sigdelset(&restoreMask, SIGSEGV);
        ::pthread_sigmask(SIG_SETMASK, &restoreMask, nullptr);
    } else {
        sigset_t unblock{};
        ::sigemptyset(&unblock);
        ::sigaddset(&unblock, SIGSEGV);
        ::pthread_sigmask(SIG_UNBLOCK, &unblock, nullptr);
    }
    void* dummy = nullptr;
    __curius_stack_switch(&dummy, self->block->pool.scheduler);
    std::abort();
}

inline void __curius_forward_sigsegv(int sig, siginfo_t* info, void* uctx) noexcept {
    const struct sigaction prev = __curius_prev_sigsegv;
    if ((prev.sa_flags & SA_SIGINFO) != 0 &&
        prev.sa_sigaction != nullptr &&
        prev.sa_sigaction != &__curius_segv_handler) {
        prev.sa_sigaction(sig, info, uctx);
        return;
    }
    if ((prev.sa_flags & SA_SIGINFO) == 0 &&
        prev.sa_handler != nullptr &&
        prev.sa_handler != SIG_DFL &&
        prev.sa_handler != SIG_IGN) {
        prev.sa_handler(sig);
        return;
    }
    if ((prev.sa_flags & SA_SIGINFO) == 0 && prev.sa_handler == SIG_IGN) {
        return;
    }
    struct sigaction dfl{};
    dfl.sa_handler = SIG_DFL;
    sigemptyset(&dfl.sa_mask);
    ::sigaction(sig, &dfl, nullptr);
}
#endif

// [WHY] No instrumentation: a local of this frame would be poisoned for good, as the frame never returns
extern "C" __CURIUS_STACK_NO_ASAN inline void __curius_stack_entry(void*) {
#if defined(__CURIUS_STACK_ASAN)
    // The first code on the stack: completes the switch that the launcher started
    __curius_stack_pool& launcher = __curius_stack_current->block->pool;
    __sanitizer_finish_switch_fiber(nullptr, &launcher.asan_bottom, &launcher.asan_size);
#endif
    __curius_stack_run_current();
    __curius_stack_thread* self = __curius_stack_current;
#if defined(__CURIUS_STACK_ASAN)
    // The last switch of this thread: nullptr destroys its fake stack
    __sanitizer_start_switch_fiber(nullptr, launcher.asan_bottom, launcher.asan_size);
#endif
    __curius_stack_switch(&self->sp, self->block->pool.scheduler);
    std::abort(); // an ended thread is never resumed
}
#endif

inline void __curius_stack_pool::destroy(void* stack, size_t reserveBytes) noexcept {
    if (stack == nullptr) {
        return;
    }
#if defined(_WIN32)
    (void)reserveBytes;
    DeleteFiber(stack);
#elif defined(__linux__) && defined(__x86_64__)
    ::munmap(stack, reserveBytes);
#endif
}

inline void __curius_stack_pool::release(const __curius_stack_free_entry& entry) noexcept {
    if (entry.stack == nullptr) {
        return;
    }
    std::vector<__curius_stack_free_entry>* kept = __curius_stack_kept_list();
    if (kept != nullptr) {
        try {
            kept->push_back(entry);
            return;
        } catch (...) {
            destroy(entry.stack, entry.reserve);
            return;
        }
    }
    destroy(entry.stack, entry.reserve);
}

inline __curius_stack_free_entry __curius_stack_pool::acquire(size_t reserveBytes) {
#if defined(_WIN32)
    if (scheduler == nullptr) {
        if (IsThreadAFiber()) {
            __curius_trap(
                CuriusErrorCode::InvalidOperation,
                "Curius: CuriusNativeBarrierModel=Stack cannot run on a thread that is already a fiber");
        }
        scheduler = ConvertThreadToFiberEx(nullptr, 1);
        if (scheduler == nullptr) {
            throw std::bad_alloc();
        }
        converted = true;
    }
    if (std::vector<__curius_stack_free_entry>* kept = __curius_stack_kept.free) {
        for (size_t i = kept->size(); i > 0; --i) {
            if ((*kept)[i - 1].reserve == reserveBytes) {
                __curius_stack_free_entry entry = (*kept)[i - 1];
                (*kept)[i - 1] = kept->back();
                kept->pop_back();
                return entry;
            }
        }
    }
    void* stack = CreateFiberEx(4096, reserveBytes, 1, __curius_stack_fiber_main, nullptr);
    if (stack == nullptr) {
        throw std::bad_alloc();
    }
    ++__curius_stack_created_count;
    return {stack, reserveBytes, 0};
#elif defined(__linux__) && defined(__x86_64__)
#if !defined(__CURIUS_STACK_ASAN)
    std::call_once(__curius_segv_once, []() {
        struct sigaction curAction{};
        if (::sigaction(SIGSEGV, nullptr, &curAction) != 0) {
            throw std::bad_alloc();
        }
        struct sigaction sa{};
        sa.sa_sigaction = &__curius_segv_handler;
        sa.sa_mask = curAction.sa_mask;
        sigdelset(&sa.sa_mask, SIGSEGV);
        sa.sa_flags = SA_SIGINFO | SA_ONSTACK | (curAction.sa_flags & SA_RESTART);
        if (::sigaction(SIGSEGV, &sa, &__curius_prev_sigsegv) != 0) {
            throw std::bad_alloc();
        }
    });
    // [WHY] A launch from a thread_local destructor that runs after ~__curius_altstack_release() installs again; that
    // signal stack stays mapped, as the destructor does not run a second time
    if (!__curius_tls_state.installed && __curius_tls_state.node == nullptr) {
        const long tid = __curius_current_tid();
        // An entry that an ended thread freed, else a new one. Entries are never freed, as the handler of another
        // thread may be reading them: the list is as long as the most OS threads that ran stacks at once
        __curius_altstack_node* node = nullptr;
        for (__curius_altstack_node* n = __curius_altstack_head.load(std::memory_order_acquire); n != nullptr;
             n = n->next) {
            long expected = 0;
            if (n->tid.compare_exchange_strong(expected, tid, std::memory_order_acq_rel)) {
                node = n;
                break;
            }
        }
        if (node == nullptr) {
            node = new __curius_altstack_node{};
            node->tid.store(tid, std::memory_order_relaxed);
            node->next = __curius_altstack_head.load(std::memory_order_relaxed);
            while (!__curius_altstack_head.compare_exchange_weak(
                node->next,
                node,
                std::memory_order_release,
                std::memory_order_relaxed)) {
            }
        }
        __curius_tls_state.node = node;
    }
    if (!__curius_tls_state.installed) {
        // [WHY] A thread that has a signal stack (CoreCLR gives one to each thread it runs) keeps it: the handler
        // reads nothing on it. Only a thread without one (an OpenMP worker) gets ours
        if (::sigaltstack(nullptr, &__curius_tls_state.previous) != 0) {
            throw std::bad_alloc();
        }
        if ((__curius_tls_state.previous.ss_flags & SS_DISABLE) != 0) {
            void* altBase = ::mmap(nullptr, __curius_altstack_bytes, PROT_READ | PROT_WRITE,
                                   MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
            if (altBase == MAP_FAILED) {
                throw std::bad_alloc();
            }
            stack_t ss{};
            ss.ss_sp = altBase;
            ss.ss_size = __curius_altstack_bytes;
            ss.ss_flags = 0;
            if (::sigaltstack(&ss, nullptr) != 0) {
                ::munmap(altBase, __curius_altstack_bytes);
                throw std::bad_alloc();
            }
            __curius_tls_state.alt = altBase;
        }
        __curius_tls_state.installed = true;
        // Registers the release at the end of the thread, once: a launch after the release touches it no more
        if (!__curius_tls_state.release_registered) {
            __curius_tls_state.release_registered = true;
            __curius_tls_release.armed = true;
        }
    }
#endif
    if (std::vector<__curius_stack_free_entry>* kept = __curius_stack_kept.free) {
        for (size_t i = kept->size(); i > 0; --i) {
            if ((*kept)[i - 1].reserve == reserveBytes) {
                __curius_stack_free_entry entry = (*kept)[i - 1];
                (*kept)[i - 1] = kept->back();
                kept->pop_back();
                return entry;
            }
        }
    }
    long page = ::sysconf(_SC_PAGESIZE);
    if (page <= 0 || __curius_stack_guard_bytes >= reserveBytes) {
        throw std::bad_alloc();
    }
    // The kept stacks left here are of another size; near the process mapping limit they can be what makes the
    // mapping or the guard (which splits the mapping in two) fail, so give them back and try once more, as a launch
    // without kept stacks would have room
    void* base = MAP_FAILED;
    for (int attempt = 0; attempt < 2; ++attempt) {
        base = ::mmap(
            nullptr, reserveBytes, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_NORESERVE, -1, 0);
        if (base != MAP_FAILED) {
            if (::mprotect(base, __curius_stack_guard_bytes, PROT_NONE) == 0) {
                break;
            }
            ::munmap(base, reserveBytes);
            base = MAP_FAILED;
        }
        if (attempt != 0 || __curius_stack_kept.free == nullptr || __curius_stack_kept.free->empty()) {
            throw std::bad_alloc();
        }
        __curius_stack_drop_kept();
    }
    if (base == MAP_FAILED) {
        throw std::bad_alloc();
    }
    ++__curius_stack_created_count;
    return {base, reserveBytes, 0};
#endif
}

#if defined(__CURIUS_STACK_ASAN)
// The range of memory that the GPU thread's frames may have poisoned: Linux, the whole mapping; Windows x64, what the
// stack has used (nothing for a thread that never ran)
inline void __curius_stack_asan_range_of(const __curius_stack_thread& thread, void** low, size_t* bytes) noexcept {
#if defined(_WIN32)
    if (thread.asan_stack_base > thread.asan_stack_limit && thread.asan_stack_limit != 0) {
        *low = reinterpret_cast<void*>(thread.asan_stack_limit);
        *bytes = static_cast<size_t>(thread.asan_stack_base - thread.asan_stack_limit);
        return;
    }
    *low = nullptr;
    *bytes = 0;
#else
    char* base = nullptr;
    __curius_stack_range_of(&thread, &base, nullptr, nullptr);
    *low = base;
    *bytes = thread.reserve;
#endif
}

// Clears the poison in the range of the stack, reading the shadow memory first: writing it would commit it for the
// whole range. Returns whether there was any
inline bool __curius_stack_asan_unpoison(const __curius_stack_thread& thread) noexcept {
    void* low = nullptr;
    size_t bytes = 0;
    __curius_stack_asan_range_of(thread, &low, &bytes);
    if (bytes == 0 || __asan_region_is_poisoned(low, bytes) == nullptr) {
        return false;
    }
    __asan_unpoison_memory_region(low, bytes);
    return true;
}

// A GPU thread that started and has not ended is dropped as it stands: it is never resumed, and no code of the kernel
// runs on its stack (the destructors of its locals and the Dispose of a using included, as for a state machine that is
// dropped). The fake stack and the poison of its frames are cleared, as the stack is about to be reused or unmapped
// [WHY] Linux: the frames of a suspended thread live in a fake stack that only the thread itself can free by its last
// switch. The launcher does that switch on its own stack as a pseudo switch, in the order of the real ones: the switch
// to the thread's stack is started and finished with its fake stack, then the switch back to the launcher's own stack
// is started with nullptr, which destroys it, and finished
__noinline__ inline void __curius_stack_asan_abandon(
    __curius_stack_pool& pool,
    __curius_stack_thread& thread) noexcept {
#if !defined(_WIN32)
    // A thread suspends only after it yielded, and the first switch back to the launcher reported its bounds
    assert(pool.asan_bottom != nullptr && pool.asan_size != 0);
    if (pool.asan_bottom != nullptr && pool.asan_size != 0) {
        void* save = nullptr;
        __sanitizer_start_switch_fiber(&save, pool.asan_bottom, pool.asan_size);
        __sanitizer_finish_switch_fiber(thread.asan_fake, nullptr, nullptr);
        __sanitizer_start_switch_fiber(nullptr, pool.asan_bottom, pool.asan_size);
        __sanitizer_finish_switch_fiber(save, nullptr, nullptr);
        thread.asan_fake = nullptr;
    }
#else
    (void)pool;
#endif
    __curius_stack_asan_unpoison(thread);
}

// At the release or destruction of the stack of a GPU thread: counts what AddressSanitizer still holds for it, and
// clears the poison so that the next user of the memory does not meet it
inline void __curius_stack_asan_check(__curius_stack_thread& thread) noexcept {
    uint64_t found = 0;
    if (thread.asan_fake != nullptr) {
        ++found;
        thread.asan_fake = nullptr;
    }
    // A thread that never started never ran instrumented code on its stack, so nothing poisoned it
    if (thread.started && __curius_stack_asan_unpoison(thread)) {
        ++found;
    }
    if (found != 0) {
        __curius_stack_asan_residue.fetch_add(found, std::memory_order_relaxed);
    }
}
#endif

template <typename TThread>
template <typename TBody>
inline __curius_stack_block_of<TThread>::__curius_stack_block_of(__curius_stack_pool& stacks, uint32_t threadCount,
                                                                 TBody& body, const char* kernelName)
    : __curius_stack_block_base(stacks, [](void* p) { (*static_cast<TBody*>(p))(); }, &body, kernelName) {
    threads.resize(threadCount);
    __curius_stack_bind_threads(threads);
    try {
        for (uint32_t i = 0; i < threadCount; i++) {
            TThread& thread = threads[i];
            thread.block = this;
            thread.reserve = __CURIUS_STACK_EFFECTIVE_RESERVE_BYTES;
            __curius_stack_free_entry entry = pool.acquire(thread.reserve);
            thread.stack = entry.stack;
            thread.committed = entry.committed;
#if defined(__linux__) && defined(__x86_64__)
            char* topPtr = nullptr;
            __curius_stack_range_of(&thread, nullptr, nullptr, &topPtr);
            uintptr_t top = reinterpret_cast<uintptr_t>(topPtr);
            uint64_t* sp = reinterpret_cast<uint64_t*>(top - 64);
            sp[0] = 0;
            std::memcpy(sp, &pool.fp.mxcsr, 4);
            std::memcpy(reinterpret_cast<char*>(sp) + 4, &pool.fp.fcw, 2);
            sp[1] = 0;
            sp[2] = 0;
            sp[3] = 0;
            sp[4] = reinterpret_cast<uint64_t>(&__curius_stack_entry);
            sp[5] = 0;
            sp[6] = 0;
            sp[7] = reinterpret_cast<uint64_t>(&__curius_stack_trampoline);
            thread.sp = sp;
            char* lowPtr = nullptr;
            __curius_stack_range_of(&thread, &lowPtr, nullptr, nullptr);
            thread.floor = __curius_stack_floor_of(
                reinterpret_cast<uintptr_t>(lowPtr) + __curius_stack_guard_bytes, reinterpret_cast<uintptr_t>(topPtr));
#endif
        }
    } catch (...) {
        for (TThread& thread : threads) {
            if (thread.stack != nullptr) {
                pool.release({thread.stack, thread.reserve, thread.committed});
                thread.stack = nullptr;
            }
        }
        throw;
    }
}

template <typename TThread>
inline __curius_stack_block_of<TThread>::~__curius_stack_block_of() noexcept {
    for (TThread& thread : threads) {
        if (thread.stack == nullptr) {
            continue;
        }
#if defined(_WIN32)
        const bool kept = !thread.overflowed && (!thread.started || thread.__curius_state == -1);
#if defined(__CURIUS_STACK_ASAN)
        if (!kept) {
            __curius_stack_asan_abandon(pool, thread);
        }
        __curius_stack_asan_check(thread);
#endif
        if (kept) {
            pool.release({thread.stack, thread.reserve, thread.committed});
        } else {
            pool.destroy(thread.stack, thread.reserve);
        }
#else
#if defined(__CURIUS_STACK_ASAN)
        if (thread.started && thread.__curius_state != -1) {
            __curius_stack_asan_abandon(pool, thread);
        }
        __curius_stack_asan_check(thread);
#endif
        char* low = nullptr;
        __curius_stack_range_of(&thread, &low, nullptr, nullptr);
        pool.release({low, thread.reserve, 0});
#endif
        thread.stack = nullptr;
    }
}

// The launcher's step: runs the thread until it reaches Gpu.SyncThreads() or a warp collective, or ends
inline void __curius_stack_resume(__curius_stack_thread& thread) {
    __curius_stack_block_base* block = thread.block;
    if (&block->pool != __curius_stack_owner) {
        __curius_trap(
            CuriusErrorCode::InvalidOperation,
            "Curius: internal error: a GPU thread of the stack model was resumed on another OS thread than the one "
            "that created its stack (please report this Curius bug)");
    }
    thread.started = true;
    __curius_stack_current = &thread;
    // The recursive device functions of the thread compare with its own stack, and the launcher's with its own again
    const uintptr_t savedFloor = __curius_stack_floor;
    __curius_stack_floor = thread.floor;
#if defined(__linux__) && defined(__x86_64__) && !defined(__CURIUS_STACK_ASAN)
    if (__curius_tls_state.node != nullptr) {
        __curius_tls_state.node->current.store(&thread, std::memory_order_release);
    }
    std::atomic_signal_fence(std::memory_order_acq_rel);
#endif
#if defined(_WIN32)
    SwitchToFiber(thread.stack);
#elif defined(__linux__) && defined(__x86_64__)
#if defined(__CURIUS_STACK_ASAN)
    {
        char* low = nullptr;
        __curius_stack_range_of(&thread, &low, nullptr, nullptr);
        __sanitizer_start_switch_fiber(&block->pool.asan_save, low, thread.reserve);
    }
#endif
    __curius_stack_switch(&block->pool.scheduler, thread.sp);
#if defined(__CURIUS_STACK_ASAN)
    __sanitizer_finish_switch_fiber(block->pool.asan_save, nullptr, nullptr);
#endif
#endif
#if defined(__linux__) && defined(__x86_64__) && !defined(__CURIUS_STACK_ASAN)
    std::atomic_signal_fence(std::memory_order_acq_rel);
    if (__curius_tls_state.node != nullptr) {
        __curius_tls_state.node->current.store(nullptr, std::memory_order_release);
    }
#endif
    __curius_stack_current = nullptr;
    __curius_stack_floor = savedFloor;
    if (thread.overflowed && !thread.overflow_reported) {
        thread.overflow_reported = true;
        char text[512];
        const char* kernelName = (block->kernel != nullptr && block->kernel[0] != '\0')
            ? block->kernel
            : "<unknown>";
        std::snprintf(
            text,
            sizeof(text),
            "Curius: thread (%u,%u,%u) of block (%u,%u,%u) of %s overflowed its stack of %llu KiB%s on the native CPU "
            "path; raise CuriusNativeStackBytes (the GPU allows 512 KiB of local memory per thread)",
            threadIdx.x, threadIdx.y, threadIdx.z,
            blockIdx.x, blockIdx.y, blockIdx.z,
            kernelName,
            static_cast<unsigned long long>(thread.reserve / 1024u),
#if defined(__CURIUS_STACK_ASAN)
            " (4 times the value of CuriusNativeStackBytes under AddressSanitizer)");
#else
            "");
#endif
        __curius_record_failure(CuriusErrorCode::InsufficientExecutionStack, text, 0u);
    }
    if (block->pending) {
        std::exception_ptr ex = std::move(block->pending);
        block->pending = nullptr;
        std::rethrow_exception(ex);
    }
}

// The calling GPU thread leaves its stack for the launcher, which resumes it in a later round
__noinline__ inline void __curius_stack_yield(__curius_stack_thread* self) {
#if defined(_WIN32)
#if defined(__CURIUS_STACK_ASAN) && defined(_M_X64)
    self->asan_stack_limit = static_cast<uintptr_t>(__readgsqword(0x10));
#endif
    SwitchToFiber(self->block->pool.scheduler);
#elif defined(__linux__) && defined(__x86_64__)
#if defined(__CURIUS_STACK_ASAN)
    __curius_stack_pool& launcher = self->block->pool;
    __sanitizer_start_switch_fiber(&self->asan_fake, launcher.asan_bottom, launcher.asan_size);
#endif
    __curius_stack_switch(&self->sp, self->block->pool.scheduler);
#if defined(__CURIUS_STACK_ASAN)
    __sanitizer_finish_switch_fiber(self->asan_fake, &launcher.asan_bottom, &launcher.asan_size);
    // The fake stack is the thread's again: a stale value would hide a missed destruction from the check at the release
    self->asan_fake = nullptr;
#endif
#endif
}

// Gpu.SyncThreads(): the calling GPU thread waits until the launcher releases the block
__noinline__ inline void __curius_stack_barrier() {
    __curius_stack_thread* self = __curius_stack_current;
    self->__curius_yielded_for_block_barrier = true;
    __curius_stack_yield(self);
}

// A frame of the stack model: its offset in the counts of the kernel, which is its static call path and the same in every
// lane (WarpFrameLayout). The overload of
// __curius_warp_path_of below is more specialized than the one of WarpAndHints.hpp, which finds it by argument-dependent
// lookup when it is instantiated, so the warp functions there take the path of a frame from it.
struct __curius_stack_warp_frame {
    uint32_t path;
    __curius_warp_call* __curius_warp_calls;
};

template<typename TRoot>
inline uint32_t __curius_warp_path_of(TRoot*, __curius_stack_warp_frame* __curius_ctx) {
    return __curius_ctx->path;
}

// A thread that failed before its kernel set up its slots has called nothing
inline __curius_warp_call __curius_warp_call_of(const __curius_stack_warp_thread& lane, __curius_stack_warp_frame*,
                                                uint32_t path, uint32_t site) {
    size_t slot = (size_t)path + 1u + site;
    return slot < lane.__curius_warp_calls.size() ? lane.__curius_warp_calls[slot] : __curius_warp_call{};
}

// The calling GPU thread, which runs a kernel that reaches a warp collective. Any other thread is a Curius bug: the compiler
// gives such a kernel a launcher of __curius_stack_warp_thread
inline __curius_stack_warp_thread* __curius_stack_warp_self() {
    __curius_stack_thread* self = __curius_stack_current;
    if (self == nullptr || !self->has_warp_state) {
        __curius_trap(CuriusErrorCode::InvalidOperation,
                      "Curius: internal error: a warp collective of the stack model runs outside a launch that reaches one "
                      "(please report this Curius bug)");
    }
    return static_cast<__curius_stack_warp_thread*>(self);
}

// The kernel's visit counts, a local array of size counts on the GPU thread's own stack (WarpFrameLayout)
inline void __curius_stack_warp_begin(uint32_t* visits, uint32_t size) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    self->__curius_warp_visit_root = visits;
    self->__curius_warp_visit_size = size;
    self->__curius_warp_calls.assign(size, __curius_warp_call{});
}

// Traps unless slot lies in the visit counts the kernel set up. The compiler fixes every offset and site
// (WarpFrameLayout), so a slot outside them is a Curius bug: it is reported, never read or written
inline void __curius_stack_warp_check_slot(const __curius_stack_warp_thread* self, uint64_t slot, const char* what) {
    if (self->__curius_warp_visit_root == nullptr) {
        char text[320];
        std::snprintf(text, sizeof(text),
                      "Curius: internal error: %s of the stack model runs before its kernel set up its visit counts "
                      "(please report this Curius bug)",
                      what);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
    }
    uint32_t size = self->__curius_warp_visit_size;
    if (slot >= size) {
        char text[320];
        std::snprintf(text, sizeof(text),
                      "Curius: internal error: %s of the stack model counts at %llu, outside the %u counts of its kernel "
                      "(please report this Curius bug)",
                      what, (unsigned long long)slot, size);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
    }
}

// The frame at offset frame for its collective site
inline __curius_stack_warp_frame __curius_stack_warp_frame_at(__curius_stack_warp_thread* self, uint32_t frame,
                                                              uint32_t site) {
    __curius_stack_warp_check_slot(self, (uint64_t)frame + 1u + site, "a warp collective");
    return {frame, self->__curius_warp_calls.data() + frame + 1u};
}

// The frame at offset frame for one of its reconvergence regions. A region number has no slot, so only the frame's
// own slot is checked: a region is matched by the frame's path and its number, as in the state machine
inline __curius_stack_warp_frame __curius_stack_warp_region_frame(__curius_stack_warp_thread* self, uint32_t frame) {
    __curius_stack_warp_check_slot(self, frame, "a reconvergence region");
    return {frame, nullptr};
}

// The number of keys of the callers of the frame at offset frame: the count at the frame's own offset, which the call of
// the frame left (__curius_stack_warp_enter; the kernel's frame has none)
inline uint32_t __curius_stack_warp_key_base(__curius_stack_warp_thread* self, uint32_t frame) {
    __curius_stack_warp_check_slot(self, frame, "a warp collective");
    return self->__curius_warp_visit_root[frame];
}

// The pass numbers of the loops around a collective or a call in the frame at offset frame, after the keys of its callers;
// the number of keys of the instance
template<typename... TKeys>
inline uint32_t __curius_stack_warp_keys(uint32_t frame, TKeys... keys) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    return __curius_warp_write_keys(self, __curius_stack_warp_key_base(self, frame), keys...);
}

// The frame of a callee that reaches a collective: the offset of its frame, after saving the number of keys of its
// callers at its own count. The call passes it as the hidden frame argument, so no other call can intervene
inline uint32_t __curius_stack_warp_enter(uint32_t frame, uint32_t offset, uint32_t depth) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_check_slot(self, (uint64_t)frame + offset, "a call");
    self->__curius_warp_visit_root[frame + offset] = depth;
    return frame + offset;
}

// The lane publishes its value for this instance of the call and leaves its stack: the launcher resumes it in a later
// round, once __curius_warp_can_run finds the lanes of its mask met there. It always leaves, also when no lane is
// missing: a lane publishes at most once per round (the two record slots rely on it), and Warp.ActiveMask() returns the
// lanes that published in the same round
template<typename T>
inline __curius_stack_warp_frame __curius_stack_warp_meet(__curius_stack_warp_thread* self, uint32_t frame,
                                                         uint32_t site, uint32_t depth, uint32_t mask, T value,
                                                         const char* name, const char* location) {
    __curius_stack_warp_frame at = __curius_stack_warp_frame_at(self, frame, site);
    __curius_warp_publish_at(self, &at, site, mask, value, name, location, depth);
    __curius_stack_yield(self);
    return at;
}

// One function per warp collective: the frame, the site and the place of the call, then the arguments of the C# call
// in the order of its parameters. Each publishes and reads as the state machine does (WarpShuffleSyntax)
template<typename T>
inline T __curius_stack_warp_shuffle_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask, T var,
                                          int srcLane, int width = 32) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at = __curius_stack_warp_meet(self, frame, site, depth, mask, var, "Warp.ShuffleSync", location);
    return __curius_warp_shuffle_read_sync(self, &at, site, mask, var, (int32_t)srcLane, width, location);
}

template<typename T>
inline T __curius_stack_warp_shuffle_up_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask, T var,
                                             unsigned int delta, int width = 32) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, var, "Warp.ShuffleUpSync", location);
    return __curius_warp_shuffle_read_up_sync(self, &at, site, mask, var, (uint32_t)delta, width, location);
}

template<typename T>
inline T __curius_stack_warp_shuffle_down_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                               T var, unsigned int delta, int width = 32) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, var, "Warp.ShuffleDownSync", location);
    return __curius_warp_shuffle_read_down_sync(self, &at, site, mask, var, (uint32_t)delta, width, location);
}

template<typename T>
inline T __curius_stack_warp_shuffle_xor_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask, T var,
                                              int laneMask, int width = 32) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, var, "Warp.ShuffleXorSync", location);
    return __curius_warp_shuffle_read_xor_sync(self, &at, site, mask, var, (uint32_t)laneMask, width, location);
}

inline uint32_t __curius_stack_warp_ballot_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                                bool predicate) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, predicate, "Warp.BallotSync", location);
    return __curius_warp_ballot_read_sync(self, &at, site, mask, predicate, location);
}

inline bool __curius_stack_warp_all_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                         bool predicate) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, predicate, "Warp.AllSync", location);
    return __curius_warp_all_read_sync(self, &at, site, mask, predicate, location);
}

inline bool __curius_stack_warp_any_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                         bool predicate) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, predicate, "Warp.AnySync", location);
    return __curius_warp_any_read_sync(self, &at, site, mask, predicate, location);
}

template<typename T>
inline T __curius_stack_warp_reduce_add_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                             T val) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, val, "Warp.ReduceAddSync", location);
    return __curius_warp_reduce_add_read_sync(self, &at, site, mask, val, location);
}

template<typename T>
inline T __curius_stack_warp_reduce_min_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                             T val) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, val, "Warp.ReduceMinSync", location);
    return __curius_warp_reduce_min_read_sync(self, &at, site, mask, val, location);
}

template<typename T>
inline T __curius_stack_warp_reduce_max_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                             T val) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, val, "Warp.ReduceMaxSync", location);
    return __curius_warp_reduce_max_read_sync(self, &at, site, mask, val, location);
}

template<typename T>
inline T __curius_stack_warp_reduce_and_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                             T val) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, val, "Warp.ReduceAndSync", location);
    return __curius_warp_reduce_and_read_sync(self, &at, site, mask, val, location);
}

template<typename T>
inline T __curius_stack_warp_reduce_or_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                            T val) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, val, "Warp.ReduceOrSync", location);
    return __curius_warp_reduce_or_read_sync(self, &at, site, mask, val, location);
}

template<typename T>
inline T __curius_stack_warp_reduce_xor_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                             T val) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, val, "Warp.ReduceXorSync", location);
    return __curius_warp_reduce_xor_read_sync(self, &at, site, mask, val, location);
}

template<typename T>
inline uint32_t __curius_stack_warp_match_any_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                                   T value) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, value, "Gpu.MatchAnySync", location);
    return __curius_warp_match_any_read_sync(self, &at, site, mask, value, location);
}

template<typename T>
inline uint32_t __curius_stack_warp_match_all_sync(uint32_t frame, uint32_t site, const char* location, uint32_t depth, uint32_t mask,
                                                   T value, int* pred) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at =
        __curius_stack_warp_meet(self, frame, site, depth, mask, value, "Gpu.MatchAllSync", location);
    return __curius_warp_match_all_read_sync(self, &at, site, mask, value, pred, location);
}

// Gpu.SyncWarp(mask): the lanes of the mask meet without a value
inline void __curius_stack_warp_syncwarp(uint32_t frame, uint32_t site, const char* location, uint32_t depth,
                                         uint32_t mask = 0xFFFFFFFFu) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at = __curius_stack_warp_meet(self, frame, site, depth, mask, 0, "Gpu.SyncWarp", location);
    __curius_warp_sync_read(self, &at, site, mask, location);
}

// Warp.ActiveMask(): the lane publishes the mask 0, which waits for no lane, and leaves its stack; in the next round it
// reads the lanes that stopped at the same call in the same round (#844)
inline uint32_t __curius_stack_warp_active_mask(uint32_t frame, uint32_t site, const char* location,
                                                  uint32_t depth) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at = __curius_stack_warp_meet(self, frame, site, depth, 0u, 0, "Warp.ActiveMask", location);
    return __curius_warp_active_mask_read(self, &at, site, location);
}

// The reconvergence regions of a method that reaches Warp.ActiveMask(), placed where the state machine places them
// (ReconvergenceInserter): the lane enters a thread-dependent branch or loop, or leaves it by a jump
inline void __curius_stack_warp_region_enter(uint32_t frame, uint32_t site) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at = __curius_stack_warp_region_frame(self, frame);
    __curius_warp_region_enter(self, &at, site);
}

inline void __curius_stack_warp_region_leave(uint32_t frame, uint32_t site) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at = __curius_stack_warp_region_frame(self, frame);
    __curius_warp_region_leave(self, &at, site);
}

// The lane arrives where the innermost branch it is inside ends and leaves its stack: the launcher resumes it once the
// lanes that entered the branch with it have arrived or left (__curius_warp_can_run); then it leaves the branch
inline void __curius_stack_warp_reconverge(uint32_t frame, uint32_t site, const char* location) {
    __curius_stack_warp_thread* self = __curius_stack_warp_self();
    __curius_stack_warp_frame at = __curius_stack_warp_region_frame(self, frame);
    __curius_warp_reconverge_arrive(self, &at, site, location);
    __curius_stack_yield(self);
    __curius_warp_reconverge_pass(self, &at, site);
}

#if defined(__linux__) && defined(__x86_64__)
// Reads /proc/sys/vm/max_map_count without heap allocation; falls back to Linux's default 65530 on any error
inline size_t __curius_read_max_map_count() noexcept {
    constexpr size_t fallback = 65530;
    int fd = ::open("/proc/sys/vm/max_map_count", O_RDONLY | O_CLOEXEC);
    if (fd < 0) {
        return fallback;
    }
    char buf[64];
    size_t pos = 0;
    while (pos < sizeof(buf) - 1) {
        ssize_t n = ::read(fd, buf + pos, (sizeof(buf) - 1) - pos);
        if (n > 0) {
            pos += static_cast<size_t>(n);
        } else if (n == 0) {
            break;
        } else if (errno != EINTR) {
            ::close(fd);
            return fallback;
        }
    }
    ::close(fd);
    if (pos == 0) {
        return fallback;
    }
    buf[pos] = '\0';
    errno = 0;
    char* end = nullptr;
    unsigned long long val = std::strtoull(buf, &end, 10);
    if (end == buf || errno == ERANGE || val == 0) {
        return fallback;
    }
    if (val > static_cast<unsigned long long>((std::numeric_limits<size_t>::max)())) {
        return (std::numeric_limits<size_t>::max)();
    }
    return static_cast<size_t>(val);
}

// Counts active VMAs in /proc/self/maps without heap allocation
inline size_t __curius_count_proc_maps() noexcept {
    int fd = ::open("/proc/self/maps", O_RDONLY | O_CLOEXEC);
    if (fd < 0) {
        return 0;
    }
    char buf[4096];
    size_t lines = 0;
    bool hasBytes = false;
    char lastByte = '\n';
    for (;;) {
        ssize_t n = ::read(fd, buf, sizeof(buf));
        if (n > 0) {
            hasBytes = true;
            for (ssize_t i = 0; i < n; ++i) {
                if (buf[i] == '\n') {
                    ++lines;
                }
            }
            lastByte = buf[n - 1];
        } else if (n == 0) {
            break;
        } else if (errno != EINTR) {
            ::close(fd);
            return 0;
        }
    }
    ::close(fd);
    if (hasBytes && lastByte != '\n') {
        ++lines;
    }
    return lines;
}

// Remaining VMA budget for stack allocations after keeping a 1024-VMA reserve margin for runtime/OpenMP mappings
inline size_t __curius_linux_available_vmas() noexcept {
    constexpr size_t reserveMargin = 1024;
    size_t maxMaps = __curius_read_max_map_count();
    size_t usedMaps = __curius_count_proc_maps();
    size_t usedPlusMargin = usedMaps <= (std::numeric_limits<size_t>::max)() - reserveMargin
        ? usedMaps + reserveMargin
        : (std::numeric_limits<size_t>::max)();
    return maxMaps > usedPlusMargin ? maxMaps - usedPlusMargin : 0;
}
#endif

// The most stacks that all threads keep. Linux: two VMAs each, so at most a quarter of vm.max_map_count
inline size_t __curius_stack_kept_total_limit() noexcept {
#if defined(__linux__) && defined(__x86_64__)
    static const size_t limit = __curius_read_max_map_count() / 8;
    return limit;
#else
    return (std::numeric_limits<size_t>::max)();
#endif
}

// At the end of a launch on the calling thread: keeps the stacks of this module's size (and, on Windows x64, those that
// committed at most __curius_stack_keep_commit_bytes), at most __curius_stack_keep_count of them and
// __curius_stack_keep_bytes of reserve, within what all threads may keep, and destroys the others
inline void __curius_stack_trim_kept() noexcept {
    __curius_stack_kept_state& state = __curius_stack_kept;
    std::vector<__curius_stack_free_entry>* kept = state.free;
    if (kept == nullptr) {
        return;
    }
    size_t usable = 0;
    for (size_t i = 0; i < kept->size(); ++i) {
        __curius_stack_free_entry entry = (*kept)[i];
        if (entry.reserve == __CURIUS_STACK_EFFECTIVE_RESERVE_BYTES &&
            entry.committed <= __curius_stack_keep_commit_bytes) {
            (*kept)[usable++] = entry;
        } else {
            __curius_stack_pool::destroy(entry.stack, entry.reserve);
        }
    }
    kept->erase(kept->begin() + static_cast<std::ptrdiff_t>(usable), kept->end());
    size_t perThread = __curius_stack_keep_bytes / __CURIUS_STACK_EFFECTIVE_RESERVE_BYTES;
    if (perThread > __curius_stack_keep_count) {
        perThread = __curius_stack_keep_count;
    }
    size_t want = state.closed ? 0 : (usable < perThread ? usable : perThread);
    // The thread's share of the stacks of all threads, claimed in one step: the total never passes the limit
    size_t limit = __curius_stack_kept_total_limit();
    size_t current = __curius_stack_kept_total.load(std::memory_order_relaxed);
    size_t grant = 0;
    for (;;) {
        size_t others = current >= state.counted ? current - state.counted : 0;
        size_t room = limit > others ? limit - others : 0;
        grant = want < room ? want : room;
        if (__curius_stack_kept_total.compare_exchange_weak(current, others + grant, std::memory_order_relaxed)) {
            break;
        }
    }
    state.counted = grant;
    while (kept->size() > grant) {
        __curius_stack_pool::destroy(kept->back().stack, kept->back().reserve);
        kept->pop_back();
    }
    if (state.closed) {
        delete kept;
        state.free = nullptr;
    }
}

// Destroys every stack the calling thread keeps (the end of the thread; the probes call it to start from none)
inline void __curius_stack_drop_kept() noexcept {
    __curius_stack_kept_state& state = __curius_stack_kept;
    if (state.free != nullptr) {
        for (const __curius_stack_free_entry& entry : *state.free) {
            __curius_stack_pool::destroy(entry.stack, entry.reserve);
        }
        delete state.free;
        state.free = nullptr;
    }
    if (state.counted != 0) {
        __curius_stack_kept_total.fetch_sub(state.counted, std::memory_order_relaxed);
        state.counted = 0;
    }
}

inline __curius_stack_pool::~__curius_stack_pool() noexcept {
    __curius_stack_trim_kept();
#if defined(_WIN32)
    if (converted) {
        ConvertFiberToThread();
    }
#endif
    __curius_stack_owner = previous_owner;
}

// Caps OpenMP concurrency per launch so active stacks stay within Linux's VMA budget (2 VMAs per stack, 3 under
// AddressSanitizer: the fake stack that each suspended thread holds is a mapping of its own, made while the launch
// runs)
inline int __curius_stack_thread_limit(
    uint64_t threadsPerBlock,
    int64_t totalBlocks = 0,
    size_t vmaBudgetOverride = 0) noexcept {
    int limit = 1;
#ifdef _OPENMP
    limit = omp_get_max_threads();
    if (limit < 1) {
        limit = 1;
    }
#endif
    if (totalBlocks > 0 && static_cast<uint64_t>(limit) > static_cast<uint64_t>(totalBlocks)) {
        limit = static_cast<int>(totalBlocks);
    }
#if defined(__linux__) && defined(__x86_64__)
    size_t budget = vmaBudgetOverride > 0 ? vmaBudgetOverride : __curius_linux_available_vmas();
#if defined(__CURIUS_STACK_ASAN)
    size_t stackBudget = budget / 3;
#else
    size_t stackBudget = budget / 2;
#endif
    uint64_t tpb = threadsPerBlock > 0 ? threadsPerBlock : 1;
    uint64_t allowed = static_cast<uint64_t>(stackBudget) / tpb;
    if (allowed < 1) {
        allowed = 1;
    }
    if (static_cast<uint64_t>(limit) > allowed) {
        limit = static_cast<int>(allowed);
    }
#else
    (void)threadsPerBlock;
    (void)vmaBudgetOverride;
#endif
    return limit >= 1 ? limit : 1;
}
