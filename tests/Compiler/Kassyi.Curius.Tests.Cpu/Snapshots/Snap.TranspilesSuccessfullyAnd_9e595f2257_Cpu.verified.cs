#ifndef __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e__
#define __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e__
struct __curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e
{
int __curius_mb_First;
int __curius_mb_Second;
}
;
static_assert(sizeof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e)==8,"Kassyi.Curius.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>: size");
static_assert(alignof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e)==4,"Kassyi.Curius.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>: alignment");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e,__curius_mb_First)==0,"Kassyi.Curius.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>.First: offset");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e,__curius_mb_Second)==4,"Kassyi.Curius.Tests.Shared.Syntax.Pair_StringsTest<System.Int32>.Second: offset");
#endif
extern "C" __declspec(dllexport) void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__StringsAndAttributesTarget__GenericStruct(CuriusArray<__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e> __curius_id_0_items, CuriusArray<int> __curius_id_1_output){
__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e __curius_id_2_p = __curius_array_at(__curius_id_0_items, 0, "Curius: a null array is read at StringsAndAttributesTests.cs(45,35)");
__curius_array_at(__curius_id_1_output, 0, "Curius: a null array is read at StringsAndAttributesTests.cs(46,9)")=__curius_add_i32(__curius_id_2_p.__curius_mb_First,__curius_id_2_p.__curius_mb_Second);
}
extern "C" __declspec(dllexport) void __curius_launch_Kassyi__Curius__Tests__Shared__Syntax__StringsAndAttributesTarget__GenericStruct(uint32_t __curius_grid_dim_x, uint32_t __curius_grid_dim_y, uint32_t __curius_grid_dim_z, uint32_t __curius_block_dim_x, uint32_t __curius_block_dim_y, uint32_t __curius_block_dim_z, uint32_t __curius_shared_mem_bytes, int64_t __curius_total_blocks, CuriusArray<__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__Pair_uStringsTest_g1_bSystem__Int32_e> __curius_id_0_items, CuriusArray<int> __curius_id_1_output)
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
__curius_k_Kassyi__Curius__Tests__Shared__Syntax__StringsAndAttributesTarget__GenericStruct(__curius_id_0_items, __curius_id_1_output);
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
