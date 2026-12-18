using __curius_tuple_layout_System__ValueTuple_g2_bSystem__Int32_bSystem__Int32_e = System_ValueTuple<int, int>;
static_assert(sizeof(__curius_tuple_layout_System__ValueTuple_g2_bSystem__Int32_bSystem__Int32_e)==8,"(int X, int Y): size");
static_assert(alignof(__curius_tuple_layout_System__ValueTuple_g2_bSystem__Int32_bSystem__Int32_e)==4,"(int X, int Y): alignment");
static_assert(offsetof(__curius_tuple_layout_System__ValueTuple_g2_bSystem__Int32_bSystem__Int32_e,Item1)==0,"(int X, int Y).Item1: offset");
static_assert(offsetof(__curius_tuple_layout_System__ValueTuple_g2_bSystem__Int32_bSystem__Int32_e,Item2)==4,"(int X, int Y).Item2: offset");
extern "C" __declspec(dllexport) void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__ForeachTupleDeconstruction(CuriusArray<System_ValueTuple<int, int>> __curius_id_0_pairs, CuriusArray<int> __curius_id_1_output){
int __curius_id_2_sum = 0;
/*unsupported:ForEachVariableStatement*/
__curius_array_at(__curius_id_1_output, 0, "Curius: a null array is read at MicroModifiersTests.cs(56,9)")=__curius_id_2_sum;
}
extern "C" __declspec(dllexport) void __curius_launch_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__ForeachTupleDeconstruction(uint32_t __curius_grid_dim_x, uint32_t __curius_grid_dim_y, uint32_t __curius_grid_dim_z, uint32_t __curius_block_dim_x, uint32_t __curius_block_dim_y, uint32_t __curius_block_dim_z, uint32_t __curius_shared_mem_bytes, int64_t __curius_total_blocks, CuriusArray<System_ValueTuple<int, int>> __curius_id_0_pairs, CuriusArray<int> __curius_id_1_output)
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
__curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__ForeachTupleDeconstruction(__curius_id_0_pairs, __curius_id_1_output);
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
