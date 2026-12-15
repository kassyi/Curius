#ifndef __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod__
#define __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod__
struct __curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod
{
volatile int __curius_mb_Flag;
}
;
static_assert(sizeof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod)==4,"Kassyi.Curius.Tests.Shared.Syntax.VolatileState_MicroMod: size");
static_assert(alignof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod)==4,"Kassyi.Curius.Tests.Shared.Syntax.VolatileState_MicroMod: alignment");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod,__curius_mb_Flag)==0,"Kassyi.Curius.Tests.Shared.Syntax.VolatileState_MicroMod.Flag: offset");
#endif
extern "C" __declspec(dllexport) void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__VolatileModifier(CuriusArray<__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod> __curius_id_0_states){
__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod __curius_id_1_s = __curius_array_at(__curius_id_0_states, 0, "Curius: a null array is read at MicroModifiersTests.cs(36,36)");
__curius_id_1_s.__curius_mb_Flag=1;
__curius_array_at(__curius_id_0_states, 0, "Curius: a null array is read at MicroModifiersTests.cs(38,9)")=__curius_id_1_s;
}
extern "C" __declspec(dllexport) void __curius_launch_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__VolatileModifier(uint32_t __curius_grid_dim_x, uint32_t __curius_grid_dim_y, uint32_t __curius_grid_dim_z, uint32_t __curius_block_dim_x, uint32_t __curius_block_dim_y, uint32_t __curius_block_dim_z, uint32_t __curius_shared_mem_bytes, int64_t __curius_total_blocks, CuriusArray<__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod> __curius_id_0_states)
{
__curius_host_last_error.Reset();
CuriusErrorSlot __curius_launch_error;
#pragma omp parallel for schedule(dynamic)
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
for (int32_t __curius_tz = 0; __curius_tz < (int32_t)__curius_block_dim_z; __curius_tz++)
{
for (int32_t __curius_ty = 0; __curius_ty < (int32_t)__curius_block_dim_y; __curius_ty++)
{
for (int32_t __curius_tx = 0; __curius_tx < (int32_t)__curius_block_dim_x; __curius_tx++)
{
try
{
__curius_set_thread_only_idx(__curius_tx, __curius_ty, __curius_tz);
__curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__VolatileModifier(__curius_id_0_states);
}
catch (const __curius_step_abort&) {}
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
if (__curius_launch_error.HasError()) {
__curius_host_last_error.Report(static_cast<CuriusErrorCode>(__curius_launch_error.code.load(std::memory_order_acquire)), __curius_launch_error.message);
}
}
