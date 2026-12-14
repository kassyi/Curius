extern "C" __global__ void __curius_k_TestNs__SnapshotKernels__GotoThroughForKernel(CuriusArray<unsigned int> __curius_id_0_result, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
unsigned long long __curius_iteration_0 = 0ull;
int __curius_id_1_t = (int)threadIdx.x;
int __curius_id_2_p = (-1);
__curius_iteration_0=0ull;
__curius_id_3_L1:
++__curius_iteration_0;
__curius_id_2_p=__curius_add_i32(__curius_id_2_p,1);
__curius_array_at(__curius_id_0_result, __curius_add_i32(__curius_id_1_t,__curius_mul_i32(32,__curius_id_2_p)), "Curius: a null array is read at an unknown place")=__match_any_sync(__activemask(),__curius_iteration_0);
for(int __curius_id_4_i = 0;__curius_id_4_i<2;__curius_id_4_i++)
{
if(__curius_id_2_p<1&&(__curius_id_1_t&3)==__curius_add_i32(__curius_id_4_i,1))
{
goto __curius_id_3_L1;
}
__curius_array_at(__curius_id_0_result, __curius_add_i32(__curius_id_1_t,__curius_mul_i32(32,__curius_add_i32(__curius_add_i32(2,__curius_mul_i32(2,__curius_id_2_p)),__curius_id_4_i))), "Curius: a null array is read at an unknown place")=__match_any_sync(__match_any_sync(__activemask(),__curius_iteration_0),(unsigned int)__curius_id_4_i);
}
__curius_array_at(__curius_id_0_result, __curius_add_i32(__curius_id_1_t,192), "Curius: a null array is read at an unknown place")=__activemask();
}
