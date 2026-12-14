struct __curius_context_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel {
int __curius_state = 0;
__curius_context_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel* __curius_all_contexts = nullptr;
bool __curius_yielded_for_grid_sync = false;
bool __curius_yielded_for_block_barrier = false;
};
extern "C" __declspec(dllexport) void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel(CuriusArray<int> __curius_id_0_input, CuriusArray<int> __curius_id_1_output, __curius_context_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel* __curius_ctx){
#define __curius_state __curius_ctx->__curius_state
#define __curius_yielded_for_grid_sync __curius_ctx->__curius_yielded_for_grid_sync
#define __curius_yielded_for_block_barrier __curius_ctx->__curius_yielded_for_block_barrier
auto* __curius_root = __curius_ctx;
switch(__curius_state)
{
case 0:
__curius_switch_1_state_0:
{
int __curius_id_2_tid = (int)threadIdx.x;
int __curius_id_3_val = __curius_array_at(__curius_id_0_input, __curius_id_2_tid, "Curius: a null array is read at ControlFlowKernels.cu.cs(36,19)");
__curius_array_at(__curius_id_1_output, __curius_id_2_tid, "Curius: a null array is read at ControlFlowKernels.cu.cs(37,9)")=([&]() {
switch(__curius_id_3_val)
{
case 1: return 10;
case 2: return 20;
case 3: return 30;
default: return 99;
}
}());
__curius_state=-1;
return;
}
}
#undef __curius_state
#undef __curius_yielded_for_grid_sync
#undef __curius_yielded_for_block_barrier
}
extern "C" __declspec(dllexport) void __curius_launch_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel(uint32_t __curius_grid_dim_x, uint32_t __curius_grid_dim_y, uint32_t __curius_grid_dim_z, uint32_t __curius_block_dim_x, uint32_t __curius_block_dim_y, uint32_t __curius_block_dim_z, uint32_t __curius_shared_mem_bytes, int64_t __curius_total_blocks, CuriusArray<int> __curius_id_0_input, CuriusArray<int> __curius_id_1_output)
{
__curius_host_last_error.Reset();
CuriusErrorSlot __curius_launch_error;
#pragma omp parallel
{
__curius_block_frames<__curius_context_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel> __curius_contexts;
#pragma omp for schedule(dynamic)
for (int64_t __curius_block_index = 0; __curius_block_index < __curius_total_blocks; __curius_block_index++)
{
try
{
int32_t __curius_bx = (int32_t)(__curius_block_index % __curius_grid_dim_x);
int32_t __curius_by = (int32_t)((__curius_block_index / __curius_grid_dim_x) % __curius_grid_dim_y);
int32_t __curius_bz = (int32_t)(__curius_block_index / ((int64_t)__curius_grid_dim_x * __curius_grid_dim_y));
__curius_reset_smem(__curius_shared_mem_bytes);
__curius_set_block_idx(__curius_bx, __curius_by, __curius_bz, __curius_block_dim_x, __curius_block_dim_y, __curius_block_dim_z, __curius_grid_dim_x, __curius_grid_dim_y, __curius_grid_dim_z);
__curius_active_error_slot = &__curius_launch_error;
__curius_contexts.reset(__curius_block_dim_x * __curius_block_dim_y * __curius_block_dim_z);
for (auto& __curius_launch_ctx : __curius_contexts) {
__curius_launch_ctx.__curius_state = 0;
__curius_launch_ctx.__curius_all_contexts = __curius_contexts.data();
}
bool __curius_any_active = true;
while (__curius_any_active)
{
__curius_any_active = false;
int32_t __curius_threads_per_block = (int32_t)(__curius_block_dim_x * __curius_block_dim_y * __curius_block_dim_z);
uint32_t __curius_ctx_tid = 0;
for (int32_t __curius_tz = 0; __curius_tz < (int32_t)__curius_block_dim_z; __curius_tz++)
{
for (int32_t __curius_ty = 0; __curius_ty < (int32_t)__curius_block_dim_y; __curius_ty++)
{
for (int32_t __curius_tx = 0; __curius_tx < (int32_t)__curius_block_dim_x; __curius_tx++, __curius_ctx_tid++)
{
auto& __curius_thread_ctx = __curius_contexts[__curius_ctx_tid];
if (__curius_thread_ctx.__curius_state != -1 && !__curius_thread_ctx.__curius_yielded_for_block_barrier && !__curius_thread_ctx.__curius_yielded_for_grid_sync)
{
try
{
__curius_set_thread_only_idx(__curius_tx, __curius_ty, __curius_tz);
__curius_k_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel(__curius_id_0_input, __curius_id_1_output, &__curius_thread_ctx);
if (__curius_thread_ctx.__curius_yielded_for_grid_sync)
{
__curius_trap(CuriusErrorCode::InvalidOperation, "Curius: Gpu.SyncGrid reached in ControlFlowKernels.SwitchExpressionKernel, which is not [GpuKernel(Cooperative = true)]");
}
}
catch (const __curius_step_abort&)
{
__curius_thread_ctx.__curius_state = -1;
__curius_thread_ctx.__curius_yielded_for_block_barrier = false;
__curius_thread_ctx.__curius_yielded_for_grid_sync = false;
}
if (__curius_thread_ctx.__curius_state != -1 && !__curius_thread_ctx.__curius_yielded_for_block_barrier && !__curius_thread_ctx.__curius_yielded_for_grid_sync)
{
__curius_any_active = true;
}
}
}
}
}
if (!__curius_any_active)
{
for (int32_t __curius_thread_index = 0; __curius_thread_index < __curius_threads_per_block; __curius_thread_index++)
{
if (__curius_contexts[__curius_thread_index].__curius_yielded_for_block_barrier)
{
__curius_contexts[__curius_thread_index].__curius_yielded_for_block_barrier = false;
__curius_any_active = true;
}
}
}
}
}
catch (const __curius_step_abort&) {}
catch (const std::bad_alloc&)
{
__curius_launch_error.Report(CuriusErrorCode::InvalidOperation, "Curius: the native CPU path could not allocate memory for a kernel step");
}
}
}
if (__curius_launch_error.HasError()) {
__curius_host_last_error.Report(static_cast<CuriusErrorCode>(__curius_launch_error.code.load(std::memory_order_acquire)), __curius_launch_error.message);
}
}
