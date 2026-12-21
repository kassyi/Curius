// Probes of the stack model under AddressSanitizer (StackThreads.hpp): what a launch leaves in the state of the
// sanitizer, and what a block that is dropped while its threads wait does to the stacks it held. The module is built
// with the sanitizer; without it the residue stays 0 and the probes still run.
#include <cstdio>
#include <cstring>

static void RunAsanBlock(__curius_stack_block& block, uint32_t tpb) {
    __curius_stack_thread* contexts = block.threads.data();
    bool anyActive = true;
    while (anyActive) {
        anyActive = false;
        for (uint32_t t = 0; t < tpb; ++t) {
            if (contexts[t].__curius_state != -1 && !contexts[t].__curius_yielded_for_block_barrier) {
                __curius_set_thread_idx(t, 0, 0, 0, 0, 0, tpb, 1, 1, 1, 1, 1);
                __curius_stack_resume(contexts[t]);
                if (contexts[t].__curius_state != -1 && !contexts[t].__curius_yielded_for_block_barrier) {
                    anyActive = true;
                }
            }
        }
        if (!anyActive) {
            for (uint32_t t = 0; t < tpb; ++t) {
                if (contexts[t].__curius_yielded_for_block_barrier) {
                    contexts[t].__curius_yielded_for_block_barrier = false;
                    anyActive = true;
                }
            }
        }
    }
}

// Three frames with an array each, in the instrumented code of the thread; the innermost fails the step
__noinline__ static int AsanDeepInner(int seed) {
    volatile char frame[96];
    for (int i = 0; i < 96; i++) {
        frame[i] = (char)(seed + i);
    }
    __curius_trap(CuriusErrorCode::InvalidOperation, "asan deep failure");
}

__noinline__ static int AsanDeepMiddle(int seed) {
    volatile char frame[96];
    for (int i = 0; i < 96; i++) {
        frame[i] = (char)(seed * 3 + i);
    }
    return AsanDeepInner(seed) + frame[5];
}

__noinline__ static int AsanDeepOuter(int seed) {
    volatile char frame[96];
    for (int i = 0; i < 96; i++) {
        frame[i] = (char)(seed * 5 + i);
    }
    return AsanDeepMiddle(seed) + frame[7];
}

static void ForgetFailure() {
    __curius_active_error_slot = nullptr;
    __curius_consume_last_error(nullptr);
}

// mode 0: every thread ends. mode 1: thread 0 throws std::bad_alloc after the first barrier, which the launcher does not
// catch, so the block is dropped with the other threads waiting. mode 2: the same, and each waiting thread has a `using`
// (a catch that disposes and rethrows). mode 3: thread 1 fails three frames deep after the first barrier and the failure
// is caught at the root of its stack.
// residue: what the launch left in the state of the sanitizer. createdNext: the stacks a second block of the same size
// creates. kept: the stacks the thread keeps after the launch. disposed: the Dispose calls of the waiting threads.
// firstKept: 1 when the failure that the launch reports is the first one.
extern "C" __declspec(dllexport) void ProbeAsanLaunch(int mode, uint32_t tpb, uint64_t* residue, uint64_t* createdNext,
                                                      uint64_t* kept, int* disposed, int* firstKept, int* escaped) {
    ForgetFailure();
    __curius_stack_drop_kept();
    std::atomic<int> disposes{0};
    int escapedCount = 0;
    const uint64_t residueBefore = __curius_stack_get_asan_residue_count();
    {
        __curius_stack_pool stacks;
        auto body = [&]() {
            const uint32_t tid = threadIdx.x;
            volatile int local[64];
            for (int i = 0; i < 64; i++) {
                local[i] = (int)tid * 7 + i;
            }
            // A frame larger than the biggest size class of the fake stack (64 KiB) lives on the real stack, with its
            // redzones poisoned there: what a thread that is dropped while it waits must not leave behind
            volatile char bigFrame[96 * 1024];
            bigFrame[0] = (char)tid;
            bigFrame[sizeof(bigFrame) - 1] = (char)(tid + 1u);
            if (mode == 3) {
                __curius_stack_barrier();
                if (tid == 1u) {
                    AsanDeepOuter((int)tid);
                }
                __curius_stack_barrier();
                return;
            }
            auto wait = [&]() {
                __curius_stack_barrier();
                if (mode != 0 && tid == 0u) {
                    __curius_record_failure(CuriusErrorCode::InvalidOperation, "first failure", 0u);
                    throw std::bad_alloc();
                }
                __curius_stack_barrier();
            };
            if (mode == 2 && tid != 0u) {
                try {
                    wait();
                } catch (...) {
                    disposes.fetch_add(1);
                    __curius_record_failure(CuriusErrorCode::InvalidOperation, "second failure", 0u);
                    throw;
                }
            } else {
                wait();
            }
            int sum = 0;
            for (int i = 0; i < 64; i++) {
                sum += local[i];
            }
            sum += bigFrame[0] + bigFrame[sizeof(bigFrame) - 1];
            if (sum < 0) {
                std::abort();
            }
        };
        try {
            __curius_stack_block block(stacks, tpb, body, "Probe.Asan");
            RunAsanBlock(block, tpb);
        } catch (const std::bad_alloc&) {
            escapedCount++;
        }
    }
    *residue = __curius_stack_get_asan_residue_count() - residueBefore;
    *kept = __curius_stack_get_kept_count();
    *disposed = disposes.load();
    *escaped = escapedCount;
    const char* message = nullptr;
    __curius_consume_last_error(&message);
    *firstKept = (message != nullptr && std::strcmp(message, "first failure") == 0) ? 1 : 0;
    ForgetFailure();

    const uint64_t createdBefore = __curius_stack_get_created_count();
    {
        __curius_stack_pool stacks;
        auto empty = [&]() {};
        __curius_stack_block block(stacks, tpb, empty, "Probe.AsanNext");
        RunAsanBlock(block, tpb);
    }
    *createdNext = __curius_stack_get_created_count() - createdBefore;
    __curius_stack_drop_kept();
}

// The reserve of one stack, which is four times the module's value under the sanitizer
extern "C" __declspec(dllexport) uint64_t ProbeAsanReserve() {
    return (uint64_t)__CURIUS_STACK_EFFECTIVE_RESERVE_BYTES;
}
