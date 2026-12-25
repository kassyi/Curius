// --- Warp & Synchronization ---
// The lanes of the calling thread's warp that exist in the block: all 32, or fewer in the last warp of a block whose size
// is not a multiple of 32. A converged warp on the GPU reports the same lanes.
inline unsigned __activemask() {
    uint32_t tid = threadIdx.z * blockDim.y * blockDim.x + threadIdx.y * blockDim.x + threadIdx.x;
    uint32_t lanes = blockDim.x * blockDim.y * blockDim.z - (tid & ~31u);
    return lanes >= 32u ? 0xFFFFFFFFu : (1u << lanes) - 1u;
}
template <typename T> inline T __shfl_sync(unsigned mask, T var, int srcLane, int width=32) { return var; }
template <typename T> inline T __shfl_up_sync(unsigned mask, T var, unsigned int delta, int width=32) { return var; }
template <typename T> inline T __shfl_down_sync(unsigned mask, T var, unsigned int delta, int width=32) { return var; }
template <typename T> inline T __shfl_xor_sync(unsigned mask, T var, int laneMask, int width=32) { return var; }

// The most loops that the instance of a warp collective can name: the pass numbers of the loops around the call, along
// the calls that led to it, are kept per thread (__curius_warp_keys). The passes of a collective inside more loops are not known.
constexpr uint32_t __curius_warp_key_capacity = 16u;

// The number of keys of a call whose passes are not known: it is inside more loops than the keys name, or in a local function
// or a lambda, whose loops the compiler does not count. The lanes meet there as at any other call; only the check of the lanes
// that have exited leaves it out (__curius_warp_check_exited_lanes)
constexpr uint32_t __curius_warp_unknown_depth = __curius_warp_key_capacity + 1u;

// A warp collective of a thread (#1468): the instance of the call it reached and the value it published there. The
// instance is the frame's offset in the kernel context (the path through the device function frames, 0 in the kernel
// body), the number of the call in the body of its function, and the pass numbers of the loops around the call, from the
// outermost loop of the kernel in (the keys, which only the check of the lanes that have exited reads).
// The round is the launcher's round in which the thread published it; the name and the place of the call are for the
// error messages. A record that has not been published has used 0. The lanes that wait at one call with one mask get one
// decision per round (__curius_warp_decide): the round it holds for (0 for none), the lanes it found and the ones it misses.
struct __curius_warp_record {
    uint64_t value;
    uint32_t path;
    uint32_t site;
    uint32_t depth;
    uint32_t used;
    uint32_t round;
    uint32_t read_round;
    uint32_t mask;
    uint32_t decided_round;
    uint32_t lanes;
    uint32_t missing;
    const char* name;
    const char* location;
};

// How a thread called one warp collective of a frame, for the check of the lanes that have exited
// (__curius_warp_check_exited_lanes); the lanes meet without it: the mask it passed last and the passes of the loops around
// that call (the first depth keys). The frame keeps one per call of its body for the whole run of the thread, also when a
// device function returns and over the grid phases of a cooperative kernel. ManagedWarpCalls keeps the same,
// except for the calls of Warp.ActiveMask(), which no check reads
struct __curius_warp_call {
    uint32_t used;
    uint32_t mask;
    uint32_t depth;
    uint64_t keys[__curius_warp_key_capacity];
};

// A call in a frame: the call a lane reads, or a branch it is inside
struct __curius_warp_instance {
    uint32_t path;
    uint32_t site;
};

template<typename TRoot, typename TFrame>
inline uint32_t __curius_warp_path_of(TRoot* __curius_root, TFrame* __curius_ctx) {
    return (uint32_t)(reinterpret_cast<char*>(__curius_ctx) - reinterpret_cast<char*>(__curius_root));
}

// Writes the pass numbers of the loops around a call after the keys of the calls that led to its frame (keyBase of them),
// and returns the number of keys of the instance, or __curius_warp_unknown_depth for more loops than the keys can name
template<typename TRoot, typename... TKeys>
inline uint32_t __curius_warp_write_keys(TRoot* __curius_root, uint32_t keyBase, TKeys... keys) {
    constexpr uint32_t count = (uint32_t)sizeof...(TKeys);
    if (keyBase + count > __curius_warp_key_capacity) {
        return __curius_warp_unknown_depth;
    }
    uint32_t at = keyBase;
    ((__curius_root->__curius_warp_keys[at++] = (uint64_t)keys), ...);
    return keyBase + count;
}

// The calling lane calls a device function that reaches a warp collective: the pass numbers of the loops around the call
// follow the keys of its callers, and the callee starts after them (__curius_warp_call_base)
template<typename TRoot, typename... TKeys>
inline void __curius_warp_call_keys(TRoot* __curius_root, uint32_t keyBase, TKeys... keys) {
    __curius_root->__curius_warp_call_keybase = __curius_warp_write_keys(__curius_root, keyBase, keys...);
}

// The number of keys of the callers of the device function that starts: what its caller left
template<typename TRoot>
inline uint32_t __curius_warp_call_base(TRoot* __curius_root) {
    return __curius_root->__curius_warp_call_keybase;
}

// The publication of a lane for the instance of the first depth keys of its thread, which the callers and the call wrote
template<typename TRoot, typename TFrame, typename T>
inline void __curius_warp_publish_at(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask, T val,
                                     const char* name, const char* location, uint32_t depth) {
    static_assert(sizeof(T) <= sizeof(uint64_t), "a warp collective exchanges at most 8 bytes");
    __curius_warp_record& record = __curius_root->__curius_warp_records[__curius_root->__curius_warp_record_next];
    __curius_root->__curius_warp_record_next ^= 1u;
    record.value = 0u;
    std::memcpy(&record.value, &val, sizeof(T));
    record.path = __curius_warp_path_of(__curius_root, __curius_ctx);
    record.site = site;
    record.depth = depth;
    record.used = 1u;
    record.read_round = 0u;
    record.decided_round = 0u;
    record.round = __curius_root->__curius_warp_round;
    record.mask = mask;
    record.name = name;
    record.location = location;
    __curius_warp_call& call = __curius_ctx->__curius_warp_calls[site];
    call.used = 1u;
    call.mask = mask;
    call.depth = depth;
    for (uint32_t key = 0u; key < depth && key < __curius_warp_key_capacity; key++) {
        call.keys[key] = __curius_root->__curius_warp_keys[key];
    }
    __curius_root->__curius_warp_waiting = true;
}

// Publishes the value of the calling lane for this instance of the call, then the lane waits until the lanes of the
// mask have met there (__curius_warp_can_run). The kernel context keeps the last two values a lane published: a lane
// publishes at most once per round, and every lane of a group reads in the same round, so the value a slower lane of
// the group still has to read is never overwritten. The keys are the loops of the frame after the keyBase keys of the
// calls that led to it; the call of the frame keeps a copy of the first depth keys of the thread.
template<typename TRoot, typename TFrame, typename T, typename... TKeys>
inline void __curius_warp_publish(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask, T val,
                                  const char* name, const char* location, uint32_t keyBase, TKeys... keys) {
    static_assert(sizeof(T) <= sizeof(uint64_t), "a warp collective exchanges at most 8 bytes");
    uint32_t depth = __curius_warp_write_keys(__curius_root, keyBase, keys...);
    __curius_warp_publish_at(__curius_root, __curius_ctx, site, mask, val, name, location, depth);
}

// How another lane of the block called the warp collective site of the frame at path, whose type is TFrame in every lane
template<typename TContext, typename TFrame>
inline __curius_warp_call __curius_warp_call_of(const TContext& lane, TFrame*, uint32_t path, uint32_t site) {
    return reinterpret_cast<const TFrame*>(reinterpret_cast<const char*>(&lane) + path)->__curius_warp_calls[site];
}

// The record with which a lane takes part in a call in the given round, or null: the last one it published before the round,
// and only while the lane waits with it or went on in this same round. The lanes that meet all go on in one round and one
// after another, so an earlier one may already have published its next value. An older value was read with the lanes it
// met, which no other lane can join
template<typename TContext>
inline const __curius_warp_record* __curius_warp_find(const TContext& lane, uint32_t path, uint32_t site, uint32_t round) {
    const __curius_warp_record* record = &lane.__curius_warp_records[lane.__curius_warp_record_next ^ 1u];
    if (record->used != 0u && record->round >= round) {
        record = &lane.__curius_warp_records[lane.__curius_warp_record_next];
    }
    bool takesPart = record->used != 0u && record->round < round && record->site == site && record->path == path &&
                     (record->read_round == 0u || record->read_round == round);
    return takesPart ? record : nullptr;
}

// The start of a grid phase of a cooperative kernel for one thread. The rounds count from 1 again, so what the thread published
// in an earlier phase is forgotten: the same round would come again. How it called each collective stays
// (__curius_warp_call): a lane that exited in an earlier phase is compared with the lanes that go on, which are in another
// pass of the loop around the grid sync
template<typename TContext>
inline void __curius_warp_begin_phase(TContext& lane) {
    lane.__curius_warp_round = 0u;
    for (__curius_warp_record& record : lane.__curius_warp_records) {
        record.used = 0u;
    }
}

// Whether a lane exited in a round before the given one. An exit is visible from the next round, as every other arrival
// is: the lanes run one after another in a round, so a lane that exited earlier in the round than the lane that asks
// would otherwise count as gone and a later one as still there, and the value of Warp.ActiveMask() would depend on the
// order of the threads. A lane takes no step after it exited, so its round is the one of its last step
// (__curius_warp_can_run); the launcher of a cooperative kernel clears it at the start of a grid phase
template<typename TContext>
inline bool __curius_warp_exited_before(const TContext& lane, uint32_t round) {
    return lane.__curius_state == -1 && lane.__curius_warp_round < round;
}

// The lanes of the mask of wait that have not exited and do not wait at the same call with the same mask since before the
// given round. The ones that do are added to lanes
template<typename TContext>
inline uint32_t __curius_warp_missing_lanes(const TContext* contexts, uint32_t tid, uint32_t threads, uint32_t round,
                                            const __curius_warp_record& wait, uint32_t& lanes) {
    uint32_t warpBase = tid & ~31u;
    uint32_t missing = 0u;
    for (uint32_t lane = 0u; lane < 32u; lane++) {
        uint32_t laneTid = warpBase + lane;
        if ((wait.mask & (1u << lane)) == 0u || laneTid >= threads ||
            __curius_warp_exited_before(contexts[laneTid], round)) {
            continue;
        }
        const __curius_warp_record* record = __curius_warp_find(contexts[laneTid], wait.path, wait.site, round);
        if (record == nullptr || record->mask != wait.mask) {
            missing |= 1u << lane;
        } else {
            lanes |= 1u << lane;
        }
    }
    return missing;
}

// Decides once per round, for all lanes that wait at one call with one mask, which lanes take part and which are missing
// (__curius_warp_missing_lanes), and returns the missing ones for thread tid. [WHY] The answer is the same for each of them
// and does not change within the round: a lane that goes on is still found by the value it reads in the round
// (__curius_warp_find), and a publication or an exit counts from the next round. Each lane keeps the decision in the record
// it waits with, so another group of the warp does not replace it, and a new publication or a new grid phase starts without one
template<typename TContext>
inline uint32_t __curius_warp_decide(TContext* contexts, uint32_t tid, uint32_t threads, uint32_t round) {
    __curius_warp_record& wait = contexts[tid].__curius_warp_records[contexts[tid].__curius_warp_record_next ^ 1u];
    if (wait.decided_round == round) {
        return wait.missing;
    }
    uint32_t lanes = 0u;
    uint32_t missing = __curius_warp_missing_lanes(contexts, tid, threads, round, wait, lanes);
    wait.decided_round = round;
    wait.lanes = lanes;
    wait.missing = missing;
    for (uint32_t lane = 0u; lane < 32u; lane++) {
        if ((lanes & (1u << lane)) == 0u) {
            continue;
        }
        // The record is a member of contexts, which are not const here
        auto* record = const_cast<__curius_warp_record*>(
            __curius_warp_find(contexts[(tid & ~31u) + lane], wait.path, wait.site, round));
        record->decided_round = round;
        record->lanes = lanes;
        record->missing = missing;
    }
    return missing;
}

// The thread-dependent branches and loops of a method that reaches Warp.ActiveMask() (#844). A lane enters one before
// it (the entry is the frame's path and the number of the branch) and leaves it where it
// ends, or by a jump out of it. Where it ends, the lane waits until no other lane of its warp is still inside the same
// entry: the GPU runs the lanes of a warp that took different ways through a branch together again there, and
// Warp.ActiveMask() returns the lanes that run together. ManagedGpuContext does the same.
template<typename TRoot, typename TFrame>
inline void __curius_warp_region_enter(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site) {
    constexpr uint32_t capacity = sizeof(__curius_root->__curius_warp_regions) / sizeof(__curius_warp_instance);
    if (__curius_root->__curius_warp_region_depth == capacity) {
        __curius_trap(CuriusErrorCode::InvalidOperation,
                      "Curius: a thread is inside more than 16 thread-dependent branches and loops at once in methods that "
                      "reach Warp.ActiveMask(); the CPU paths cannot follow which lanes run together");
        return;
    }
    __curius_root->__curius_warp_regions[__curius_root->__curius_warp_region_depth++] = {
        __curius_warp_path_of(__curius_root, __curius_ctx), site};
}

template<typename TRoot, typename TFrame>
inline void __curius_warp_region_leave(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site) {
    uint32_t depth = __curius_root->__curius_warp_region_depth;
    if (depth == 0u || __curius_root->__curius_warp_regions[depth - 1u].site != site ||
        __curius_root->__curius_warp_regions[depth - 1u].path != __curius_warp_path_of(__curius_root, __curius_ctx)) {
        __curius_trap(CuriusErrorCode::InvalidOperation,
                      "Curius: internal error: a thread left a branch it is not inside (please report this Curius bug)");
        return;
    }
    __curius_root->__curius_warp_region_depth = depth - 1u;
}

// The lane arrives where the innermost branch it is inside ends, and waits (__curius_warp_can_run)
template<typename TRoot, typename TFrame>
inline void __curius_warp_reconverge_arrive(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site,
                                            const char* location) {
    (void)__curius_ctx;
    (void)site;
    __curius_root->__curius_warp_reconverging = true;
    // Decided in a later round (a cooperative kernel counts the rounds of each grid phase from 1, so a decision of an
    // earlier phase may carry the same round; it then waits one round more)
    __curius_root->__curius_warp_may_pass = false;
    __curius_root->__curius_warp_reconverge_round = __curius_root->__curius_warp_round;
    __curius_root->__curius_warp_reconverge_location = location;
}

// The lanes that entered the branch with it have arrived or left: it leaves the branch and goes on
template<typename TRoot, typename TFrame>
inline void __curius_warp_reconverge_pass(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site) {
    __curius_root->__curius_warp_reconverging = false;
    __curius_warp_region_leave(__curius_root, __curius_ctx, site);
}

// The other lanes of the warp of thread tid that have not exited and are inside the entry of the branch where tid waits,
// and have not arrived at its end before the given round. A lane that arrived in this round still counts: the lanes of
// an entry all go on in the same round
template<typename TContext>
inline uint32_t __curius_warp_reconverge_missing(const TContext* contexts, uint32_t tid, uint32_t threads,
                                                 uint32_t round) {
    const TContext& self = contexts[tid];
    const __curius_warp_instance& region = self.__curius_warp_regions[self.__curius_warp_region_depth - 1u];
    uint32_t warpBase = tid & ~31u;
    uint32_t missing = 0u;
    for (uint32_t lane = 0u; lane < 32u; lane++) {
        uint32_t laneTid = warpBase + lane;
        if (laneTid >= threads || laneTid == tid || __curius_warp_exited_before(contexts[laneTid], round)) {
            continue;
        }
        const TContext& other = contexts[laneTid];
        for (uint32_t depth = 0u; depth < other.__curius_warp_region_depth; depth++) {
            const __curius_warp_instance& entry = other.__curius_warp_regions[depth];
            if (entry.path != region.path || entry.site != region.site) {
                continue;
            }
            bool arrived = other.__curius_warp_reconverging && depth + 1u == other.__curius_warp_region_depth &&
                           other.__curius_warp_reconverge_round < round;
            if (!arrived) {
                missing |= 1u << lane;
            }
            break;
        }
    }
    return missing;
}

// 1 when thread tid waits where a branch ends and may go on, 0 when it waits there still, -1 when it does not wait
// there; a kernel that does not reach Warp.ActiveMask() has no branches to wait at (the second overload).
// [WHY] Which waiting lanes of a warp go on is decided once per round, before any lane of the warp takes its step (the
// first call for the warp in the round): a lane that leaves the branch by a jump earlier in the same round must still
// hold back the lanes after it, so that every lane of the entry goes on in the same round
template<typename TContext>
inline auto __curius_warp_reconverge_state(TContext* contexts, uint32_t tid, uint32_t threads, uint32_t round, int)
    -> decltype(contexts[tid].__curius_warp_reconverging, int()) {
    uint32_t warpBase = tid & ~31u;
    TContext& leader = contexts[warpBase];
    if (leader.__curius_warp_decided_round != round) {
        leader.__curius_warp_decided_round = round;
        for (uint32_t laneTid = warpBase; laneTid < warpBase + 32u && laneTid < threads; laneTid++) {
            TContext& lane = contexts[laneTid];
            if (lane.__curius_state != -1 && lane.__curius_warp_reconverging) {
                lane.__curius_warp_may_pass = __curius_warp_reconverge_missing(contexts, laneTid, threads, round) == 0u;
            }
        }
    }
    if (!contexts[tid].__curius_warp_reconverging) {
        return -1;
    }
    return contexts[tid].__curius_warp_may_pass ? 1 : 0;
}

template<typename TContext>
inline int __curius_warp_reconverge_state(TContext*, uint32_t, uint32_t, uint32_t, long) {
    return -1;
}

// Whether thread tid of the block takes its next step in this round: it does not wait at a warp collective, or every
// lane of the mask that has not exited waits at the same call with the same mask since an earlier round (CUDA evaluates a
// collective for the lanes of the mask that have not exited). The lanes of a group all go on in the same round. A lane that waits
// where a branch ends goes on once the lanes that entered it with it have arrived (#844)
template<typename TContext>
inline bool __curius_warp_can_run(TContext* contexts, uint32_t tid, uint32_t threads, uint32_t round) {
    TContext& self = contexts[tid];
    self.__curius_warp_round = round;
    int reconverge = __curius_warp_reconverge_state(contexts, tid, threads, round, 0);
    if (reconverge >= 0) {
        return reconverge == 1;
    }
    return !self.__curius_warp_waiting || __curius_warp_decide(contexts, tid, threads, round) == 0u;
}

// Where a lane that waits where a branch ends waits, for the error of a stall; null for a lane that does not
template<typename TContext>
inline auto __curius_warp_reconverge_location_of(const TContext& lane, int)
    -> decltype(lane.__curius_warp_reconverging, (const char*)nullptr) {
    return lane.__curius_warp_reconverging ? lane.__curius_warp_reconverge_location : nullptr;
}

template<typename TContext>
inline const char* __curius_warp_reconverge_location_of(const TContext&, long) {
    return nullptr;
}

// No thread of the block could run in a round while some wait at a warp collective: a lane of their mask that has not
// exited never reaches the same call with them, which CUDA leaves undefined. Reports the first such lane
template<typename TContext>
inline void __curius_warp_report_stall(const TContext* contexts, uint32_t threads) {
    for (uint32_t tid = 0u; tid < threads; tid++) {
        const TContext& self = contexts[tid];
        if (self.__curius_state == -1 || !self.__curius_warp_waiting) {
            continue;
        }
        const __curius_warp_record& wait = self.__curius_warp_records[self.__curius_warp_record_next ^ 1u];
        uint32_t lanes = 0u;
        uint32_t missing = __curius_warp_missing_lanes(contexts, tid, threads, UINT32_MAX, wait, lanes);
        if (missing == 0u) {
            continue;
        }
        uint32_t first = 0u;
        while ((missing & (1u << first)) == 0u) {
            first++;
        }
        const TContext& other = contexts[(tid & ~31u) + first];
        char where[320];
        char text[1024];
        if (const char* branch = __curius_warp_reconverge_location_of(other, 0)) {
            std::snprintf(where, sizeof(where), "waits for the other lanes where the branch or call at %s ends", branch);
        } else if (other.__curius_warp_waiting) {
            const __curius_warp_record& otherWait = other.__curius_warp_records[other.__curius_warp_record_next ^ 1u];
            if (otherWait.path == wait.path && otherWait.site == wait.site && otherWait.mask != wait.mask) {
                std::snprintf(text, sizeof(text),
                              "Curius: %s at %s has mask 0x%08X in lane %u and mask 0x%08X in lane %u of warp %u (CUDA "
                              "leaves the result undefined unless the lanes call it with the same mask)",
                              wait.name, wait.location, wait.mask, tid & 31u, otherWait.mask, first, tid / 32u);
                __curius_trap(CuriusErrorCode::InvalidOperation, text);
                return;
            }
            std::snprintf(where, sizeof(where), "waits at %s at %s", otherWait.name, otherWait.location);
        } else if (other.__curius_yielded_for_block_barrier) {
            std::snprintf(where, sizeof(where), "waits at Gpu.SyncThreads()");
        } else if (other.__curius_yielded_for_grid_sync) {
            std::snprintf(where, sizeof(where), "waits at Gpu.SyncGrid()");
        } else {
            std::snprintf(where, sizeof(where), "has not reached it");
        }
        std::snprintf(text, sizeof(text),
                      "Curius: %s at %s in lane %u of warp %u waits for lanes 0x%08X of its mask 0x%08X, which never reach "
                      "the same call: lane %u %s (CUDA leaves the result undefined unless every lane of the mask that "
                      "has not exited calls it with the same mask)",
                      wait.name, wait.location, tid & 31u, tid / 32u, missing, wait.mask, first, where);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
        return;
    }
    __curius_trap(CuriusErrorCode::InvalidOperation,
                  "Curius: the threads of a block wait for each other at warp collectives that never complete");
}

inline uint32_t __curius_warp_linear_tid() {
    return threadIdx.z * blockDim.y * blockDim.x + threadIdx.y * blockDim.x + threadIdx.x;
}

// Reports a lane of the mask that has exited and passed another mask in the same pass of the loops around the
// call, which CUDA leaves undefined (every lane of the mask that has not exited must pass the same mask, and that lane had
// not when it called). A lane whose last call was in another pass is ignored, as CUDA ignores exited lanes; an earlier call
// of it is not kept, so another mask there is not found. Warp.ActiveMask() has the mask 0 and so no lane to check.
// [WHY] The report does not depend on the order in which the lanes run. A lane goes on only when every other lane of its mask
// waits with it or exited in an earlier round (__curius_warp_missing_lanes), so a lane that is checked here makes no more
// calls, and one that exits in this very round took part with the same mask. ManagedGpuContext does the same.
// [WHY] The lanes that the decision of the round found have not exited before it, so only the others of the mask are looked
// at: none in a warp whose lanes all take part. The keys of the thread are still the ones of the call it reads: it has run
// nothing since it published them
template<typename TRoot, typename TFrame>
inline void __curius_warp_check_exited_lanes(TRoot* __curius_root, TFrame* __curius_ctx,
                                             const __curius_warp_record& own) {
    uint32_t others = own.decided_round == own.read_round ? own.mask & ~own.lanes : own.mask;
    if (others == 0u || own.depth > __curius_warp_key_capacity) {
        return;
    }
    uint32_t threads = blockDim.x * blockDim.y * blockDim.z;
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t warpBase = tid & ~31u;
    for (uint32_t lane = 0u; lane < 32u && warpBase + lane < threads; lane++) {
        const auto& other = __curius_root->__curius_all_contexts[warpBase + lane];
        if ((others & (1u << lane)) == 0u || !__curius_warp_exited_before(other, own.read_round)) {
            continue;
        }
        __curius_warp_call call = __curius_warp_call_of(other, __curius_ctx, own.path, own.site);
        if (call.used == 0u || call.mask == own.mask || call.depth != own.depth ||
            std::memcmp(call.keys, __curius_root->__curius_warp_keys, own.depth * sizeof(uint64_t)) != 0) {
            continue;
        }
        char text[640];
        std::snprintf(text, sizeof(text),
                      "Curius: %s at %s has mask 0x%08X in lane %u and mask 0x%08X in lane %u of warp %u (CUDA leaves "
                      "the result undefined unless the lanes call it with the same mask)",
                      own.name, own.location, own.mask, tid & 31u, call.mask, lane, tid / 32u);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
    }
}

// The start of a read: the lane no longer waits, and the call it reads is the one it published last
template<typename TRoot, typename TFrame>
inline __curius_warp_instance __curius_warp_begin_read(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site) {
    __curius_root->__curius_warp_waiting = false;
    __curius_warp_record& own = __curius_root->__curius_warp_records[__curius_root->__curius_warp_record_next ^ 1u];
    if (own.used == 0u || own.site != site || own.path != __curius_warp_path_of(__curius_root, __curius_ctx)) {
        __curius_trap(CuriusErrorCode::InvalidOperation,
                      "Curius: internal error: a warp collective reads a call that its thread did not publish last "
                      "(please report this Curius bug)");
    }
    own.read_round = __curius_root->__curius_warp_round;
    __curius_warp_check_exited_lanes(__curius_root, __curius_ctx, own);
    return {own.path, own.site};
}

// The shuffles that CUDA leaves undefined report an InvalidOperationException with the place of the shuffle in the C#
// source and return the caller's own value (#666): a width that is not 1, 2, 4, 8, 16 or 32, and a source lane that does
// not exist in the block (the last warp of a block whose size is not a multiple of 32). A source outside the caller's
// segment of the warp is defined: up and down return the caller's own value, xor reads an earlier segment and returns
// the caller's own value for a later one, idx reads lane srcLane % width of the segment (#692). ManagedGpuContext applies
// the same rules on the managed path.
inline bool __curius_warp_shuffle_check_width(int width, const char* name, const char* location) {
    if (width == 1 || width == 2 || width == 4 || width == 8 || width == 16 || width == 32) {
        return true;
    }
    char text[512];
    std::snprintf(text, sizeof(text),
                  "Curius: %s at %s has width %d; the width must be 1, 2, 4, 8, 16 or 32 (CUDA leaves the result undefined)",
                  name, location, width);
    __curius_trap(CuriusErrorCode::InvalidOperation, text);
    return false;
}

// Gpu.LaneId() and Gpu.WarpId(): a warp holds 32 consecutive linear thread indices of the block, as on the GPU (#845)
inline int __curius_lane_id() { return (int)(__curius_warp_linear_tid() & 31u); }
inline int __curius_warp_id() { return (int)(__curius_warp_linear_tid() >> 5); }
// Gpu.SmId(): the CPU runs the launch as one streaming multiprocessor, whose number 0 a GPU also gives
inline int __curius_smid() { return 0; }

// Warp.ActiveMask() (#844): the lanes of the caller's warp that stopped at the same call (path and site) in the same
// round, which the lanes that reach it together on the GPU do: the lanes that took the same way through the
// thread-dependent branches since they last ran together, and have not exited. A lane that has exited since it stopped
// there still counts, as it ran with the others. ManagedGpuContext computes the same
template<typename TRoot, typename TFrame>
inline uint32_t __curius_warp_active_mask_read(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site,
                                               const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    (void)location;
    uint32_t round = __curius_root->__curius_warp_records[__curius_root->__curius_warp_record_next ^ 1u].round;
    uint32_t threads = blockDim.x * blockDim.y * blockDim.z;
    uint32_t warpBase = __curius_warp_linear_tid() & ~31u;
    uint32_t lanes = 0u;
    for (uint32_t lane = 0u; lane < 32u && warpBase + lane < threads; lane++) {
        const auto& other = __curius_root->__curius_all_contexts[warpBase + lane];
        for (uint32_t slot = 0u; slot < 2u; slot++) {
            const __curius_warp_record& record = other.__curius_warp_records[slot];
            if (record.used != 0u && record.round == round && record.site == instance.site &&
                record.path == instance.path) {
                lanes |= 1u << lane;
                break;
            }
        }
    }
    return lanes;
}

// Reads the value that lane srcLane of the caller's warp published for the same instance of the call. Reading a lane
// that does not exist in the block, that has exited or that does not take part in the call, or one that called it with
// another mask, is undefined on CUDA and reports an InvalidOperationException
template<typename TRoot, typename T>
inline T __curius_warp_shuffle_read_lane(TRoot* __curius_root, const __curius_warp_instance& instance, uint32_t mask,
                                         T val, uint32_t tid, uint32_t srcLane, const char* name,
                                         const char* location) {
    uint32_t threads = blockDim.x * blockDim.y * blockDim.z;
    uint32_t warpBase = tid & ~31u;
    uint32_t srcTid = warpBase + srcLane;
    char text[640];
    if (srcTid >= threads) {
        std::snprintf(text, sizeof(text),
                      "Curius: %s at %s reads lane %u of warp %u, which does not exist in a block of %u threads "
                      "(CUDA leaves the value undefined. Keep the source lane within the block by limiting delta, srcLane or laneMask, or launch a multiple of 32 threads; the mask does not limit which lane is read)",
                      name, location, srcLane, warpBase / 32u, threads);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
        return val;
    }
    const auto& source = __curius_root->__curius_all_contexts[srcTid];
    const __curius_warp_record* record =
        __curius_warp_find(source, instance.path, instance.site, __curius_root->__curius_warp_round);
    if (record == nullptr) {
        if (source.__curius_state == -1) {
            std::snprintf(text, sizeof(text),
                          "Curius: %s at %s in lane %u reads lane %u of warp %u, which has exited (CUDA leaves the value "
                          "of a lane that does not take part undefined)",
                          name, location, tid & 31u, srcLane, warpBase / 32u);
        } else {
            std::snprintf(text, sizeof(text),
                          "Curius: %s at %s in lane %u reads lane %u of warp %u, which does not take part: it is not in "
                          "the mask 0x%08X and has not reached the same call (CUDA leaves the value of a lane that "
                          "does not take part undefined)",
                          name, location, tid & 31u, srcLane, warpBase / 32u, mask);
        }
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
        return val;
    }
    if (record->mask != mask) {
        std::snprintf(text, sizeof(text),
                      "Curius: %s at %s has mask 0x%08X in lane %u and mask 0x%08X in lane %u of warp %u (CUDA leaves "
                      "the result undefined unless the lanes call it with the same mask)",
                      name, location, mask, tid & 31u, record->mask, srcLane, warpBase / 32u);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
        return val;
    }
    T result;
    std::memcpy(&result, &record->value, sizeof(T));
    return result;
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_shuffle_read_down_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                              T val, uint32_t delta, int width, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.ShuffleDownSync";
    if (!__curius_warp_shuffle_check_width(width, name, location)) {
        return val;
    }
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t laneId = tid % 32u;
    uint32_t logicalLane = laneId % (uint32_t)width;
    // PTX shfl.sync uses only the low 5 bits of the lane offset
    uint32_t srcLogicalLane = logicalLane + (delta & 31u);
    if (srcLogicalLane >= (uint32_t)width) {
        return val;
    }
    uint32_t srcLaneId = laneId - logicalLane + srcLogicalLane;
    return __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid, srcLaneId, name, location);
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_shuffle_read_up_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                            T val, uint32_t delta, int width, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.ShuffleUpSync";
    if (!__curius_warp_shuffle_check_width(width, name, location)) {
        return val;
    }
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t laneId = tid % 32u;
    uint32_t logicalLane = laneId % (uint32_t)width;
    // PTX shfl.sync uses only the low 5 bits of the lane offset
    uint32_t offset = delta & 31u;
    if (logicalLane < offset) {
        return val;
    }
    return __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid, laneId - offset, name, location);
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_shuffle_read_xor_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                             T val, uint32_t laneMask, int width, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.ShuffleXorSync";
    if (!__curius_warp_shuffle_check_width(width, name, location)) {
        return val;
    }
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t laneId = tid % 32u;
    // CUDA lets a group of width lanes read its own group and the earlier ones; a later group gives the caller's own value
    // (PTX shfl.bfly reads lane j when j <= maxLane, the last lane of the caller's group). PTX uses only the low 5 bits
    // of the lane mask
    uint32_t srcLane = laneId ^ (laneMask & 31u);
    if (srcLane > (laneId | ((uint32_t)width - 1u))) {
        return val;
    }
    return __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid, srcLane, name, location);
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_shuffle_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                         T val, int32_t srcLane, int width, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.ShuffleSync";
    if (!__curius_warp_shuffle_check_width(width, name, location)) {
        return val;
    }
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t laneId = tid % 32u;
    uint32_t logicalLane = laneId % (uint32_t)width;
    // CUDA reads lane srcLane % width of the caller's segment
    uint32_t srcLogicalLane = (uint32_t)srcLane & (uint32_t)(width - 1);
    return __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid,
                                           laneId - logicalLane + srcLogicalLane, name, location);
}

template<typename T>
inline bool __curius_raw_bits_equal(T a, T b) {
    if constexpr (sizeof(T) == sizeof(uint32_t)) {
        uint32_t ra = 0, rb = 0;
        std::memcpy(&ra, &a, sizeof(T));
        std::memcpy(&rb, &b, sizeof(T));
        return ra == rb;
    } else if constexpr (sizeof(T) == sizeof(uint64_t)) {
        uint64_t ra = 0, rb = 0;
        std::memcpy(&ra, &a, sizeof(T));
        std::memcpy(&rb, &b, sizeof(T));
        return ra == rb;
    } else {
        return std::memcmp(&a, &b, sizeof(T)) == 0;
    }
}

// The lanes that take part in a vote, reduction, match or Gpu.SyncWarp (#845): the lanes of the mask that reached the
// same instance of the call. A lane of the mask that has exited does not take part, as CUDA evaluates the call for the
// lanes of the mask that have not exited. The caller must be in the mask and every lane must pass the same mask (CUDA
// leaves the result undefined otherwise). ManagedGpuContext computes the same.
template<typename TRoot>
inline uint32_t __curius_warp_vote_lanes(TRoot* __curius_root, const __curius_warp_instance& instance, uint32_t mask,
                                         const char* name, const char* location) {
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t laneId = tid & 31u;
    char text[512];
    if ((mask & (1u << laneId)) == 0u) {
        std::snprintf(text, sizeof(text),
                      "Curius: %s at %s has mask 0x%08X without caller lane %u (CUDA leaves the result undefined)",
                      name, location, mask, laneId);
        __curius_trap(CuriusErrorCode::InvalidOperation, text);
        return 0u;
    }
    // The decision that let the lane go on already names them
    const __curius_warp_record& own = __curius_root->__curius_warp_records[__curius_root->__curius_warp_record_next ^ 1u];
    if (own.decided_round == __curius_root->__curius_warp_round && own.missing == 0u && own.mask == mask) {
        return own.lanes;
    }
    uint32_t threads = blockDim.x * blockDim.y * blockDim.z;
    uint32_t warpBase = tid & ~31u;
    uint32_t lanes = 0u;
    for (uint32_t lane = 0u; lane < 32u; lane++) {
        if ((mask & (1u << lane)) == 0u || warpBase + lane >= threads) {
            continue;
        }
        const __curius_warp_record* record = __curius_warp_find(__curius_root->__curius_all_contexts[warpBase + lane],
                                                                instance.path, instance.site,
                                                                __curius_root->__curius_warp_round);
        if (record == nullptr) {
            continue;
        }
        if (record->mask != mask) {
            std::snprintf(text, sizeof(text),
                          "Curius: %s at %s has mask 0x%08X in lane %u and mask 0x%08X in lane %u of warp %u (CUDA leaves "
                          "the result undefined unless the lanes call it with the same mask)",
                          name, location, mask, laneId, record->mask, lane, warpBase / 32u);
            __curius_trap(CuriusErrorCode::InvalidOperation, text);
            return 0u;
        }
        lanes |= 1u << lane;
    }
    return lanes;
}

template<typename TRoot, typename TFrame, typename T>
inline uint32_t __curius_warp_match_any_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site,
                                                  uint32_t mask, T val, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Gpu.MatchAnySync";
    uint32_t lanes = __curius_warp_vote_lanes(__curius_root, instance, mask, name, location);
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t result = 0u;
    for (uint32_t srcLane = 0u; srcLane < 32u; srcLane++) {
        if ((lanes & (1u << srcLane)) != 0u &&
            __curius_raw_bits_equal(
                __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid, srcLane, name, location), val)) {
            result |= (1u << srcLane);
        }
    }
    return result;
}

template<typename TRoot, typename TFrame, typename T>
inline uint32_t __curius_warp_match_all_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site,
                                                  uint32_t mask, T val, int* pred, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Gpu.MatchAllSync";
    uint32_t lanes = __curius_warp_vote_lanes(__curius_root, instance, mask, name, location);
    uint32_t tid = __curius_warp_linear_tid();
    bool allEqual = true;
    for (uint32_t srcLane = 0u; srcLane < 32u && allEqual; srcLane++) {
        if ((lanes & (1u << srcLane)) != 0u &&
            !__curius_raw_bits_equal(
                __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid, srcLane, name, location), val)) {
            allEqual = false;
        }
    }
    if (pred) *pred = allEqual ? 1 : 0;
    return allEqual ? lanes : 0u;
}

// Gpu.SyncWarp(mask): the lanes of the mask meet, with the checks of a vote
template<typename TRoot, typename TFrame>
inline void __curius_warp_sync_read(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                    const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    __curius_warp_vote_lanes(__curius_root, instance, mask, "Gpu.SyncWarp", location);
}

// The lanes of lanes whose published predicate is true
template<typename TRoot>
inline uint32_t __curius_warp_ballot_lanes(TRoot* __curius_root, const __curius_warp_instance& instance, uint32_t mask,
                                           uint32_t lanes, bool pred, const char* name, const char* location) {
    uint32_t tid = __curius_warp_linear_tid();
    uint32_t result = 0u;
    for (uint32_t srcLane = 0u; srcLane < 32u; srcLane++) {
        if ((lanes & (1u << srcLane)) != 0u &&
            __curius_warp_shuffle_read_lane(__curius_root, instance, mask, pred, tid, srcLane, name, location)) {
            result |= (1u << srcLane);
        }
    }
    return result;
}

template<typename TRoot, typename TFrame>
inline uint32_t __curius_warp_ballot_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                               bool pred, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.BallotSync";
    uint32_t lanes = __curius_warp_vote_lanes(__curius_root, instance, mask, name, location);
    return __curius_warp_ballot_lanes(__curius_root, instance, mask, lanes, pred, name, location);
}

template<typename TRoot, typename TFrame>
inline bool __curius_warp_all_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                        bool pred, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.AllSync";
    uint32_t lanes = __curius_warp_vote_lanes(__curius_root, instance, mask, name, location);
    return __curius_warp_ballot_lanes(__curius_root, instance, mask, lanes, pred, name, location) == lanes;
}

template<typename TRoot, typename TFrame>
inline bool __curius_warp_any_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                        bool pred, const char* location) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    const char* name = "Warp.AnySync";
    uint32_t lanes = __curius_warp_vote_lanes(__curius_root, instance, mask, name, location);
    return __curius_warp_ballot_lanes(__curius_root, instance, mask, lanes, pred, name, location) != 0u;
}

// The published values of the lanes that take part, combined in lane order
template<typename TRoot, typename TFrame, typename T, typename TCombine>
inline T __curius_warp_reduce_lanes(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask, T val,
                                    const char* name, const char* location, TCombine combine) {
    __curius_warp_instance instance = __curius_warp_begin_read(__curius_root, __curius_ctx, site);
    uint32_t lanes = __curius_warp_vote_lanes(__curius_root, instance, mask, name, location);
    uint32_t tid = __curius_warp_linear_tid();
    T result = val;
    bool first = true;
    for (uint32_t srcLane = 0u; srcLane < 32u; srcLane++) {
        if ((lanes & (1u << srcLane)) != 0u) {
            T laneVal = __curius_warp_shuffle_read_lane(__curius_root, instance, mask, val, tid, srcLane, name, location);
            result = first ? laneVal : combine(result, laneVal);
            first = false;
        }
    }
    return result;
}

// The sum wraps around in 32 bits, as on the GPU, also for int
template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_reduce_add_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                            T val, const char* location) {
    return __curius_warp_reduce_lanes(__curius_root, __curius_ctx, site, mask, val, "Warp.ReduceAddSync", location,
                                      [](T a, T b) { return (T)((uint32_t)a + (uint32_t)b); });
}

// Compared with the sign of T: signed for int, unsigned for uint
template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_reduce_min_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                            T val, const char* location) {
    return __curius_warp_reduce_lanes(__curius_root, __curius_ctx, site, mask, val, "Warp.ReduceMinSync", location,
                                      [](T a, T b) { return b < a ? b : a; });
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_reduce_max_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                            T val, const char* location) {
    return __curius_warp_reduce_lanes(__curius_root, __curius_ctx, site, mask, val, "Warp.ReduceMaxSync", location,
                                      [](T a, T b) { return a < b ? b : a; });
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_reduce_and_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                            T val, const char* location) {
    return __curius_warp_reduce_lanes(__curius_root, __curius_ctx, site, mask, val, "Warp.ReduceAndSync", location,
                                      [](T a, T b) { return (T)(a & b); });
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_reduce_or_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                           T val, const char* location) {
    return __curius_warp_reduce_lanes(__curius_root, __curius_ctx, site, mask, val, "Warp.ReduceOrSync", location,
                                      [](T a, T b) { return (T)(a | b); });
}

template<typename TRoot, typename TFrame, typename T>
inline T __curius_warp_reduce_xor_read_sync(TRoot* __curius_root, TFrame* __curius_ctx, uint32_t site, uint32_t mask,
                                            T val, const char* location) {
    return __curius_warp_reduce_lanes(__curius_root, __curius_ctx, site, mask, val, "Warp.ReduceXorSync", location,
                                      [](T a, T b) { return (T)(a ^ b); });
}

template<typename T>
inline unsigned int __match_any_sync(unsigned int mask, T val) {
    return mask & 1;
}

template<typename T>
inline unsigned int __match_all_sync(unsigned int mask, T val, int* pred) {
    if (pred) *pred = 1;
    return mask & 1;
}

inline void __nanosleep(unsigned int duration) {}
inline void __syncwarp(unsigned int mask = 0xFFFFFFFFU) {}

// --- Compiler Hints ---
namespace Hint {
    inline void Unroll() {}
}

// --- Tensor Core (WMMA) ---
struct __curius_wmma_matrix_a {};
struct __curius_wmma_matrix_b {};
struct __curius_wmma_accumulator {};
struct __curius_wmma_row_major {};
struct __curius_wmma_col_major {};
template <int M, int N, int K> struct __curius_wmma_shape {};
// The fragment types only: the CPU dialect does not implement the WMMA operations (wmma_intrinsics.yml), so a call
// becomes a runtime failure (CURI0054)
template <class Use, int M, int N, int K, class T, class Layout = void>
struct __curius_wmma_fragment {};
