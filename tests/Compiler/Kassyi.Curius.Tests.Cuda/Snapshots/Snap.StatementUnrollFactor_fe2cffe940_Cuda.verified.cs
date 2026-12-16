extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__TestCases__Analyzers__SYN_u156_uLoopUnrollStatements__StatementUnrollFactor(CuriusArray<int> __curius_id_0_data, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_1_sum = 0;
#pragma unroll 4
for(int __curius_id_2_i = 0;__curius_id_2_i<4;__curius_id_2_i++)
{
__curius_id_1_sum=__curius_add_i32(__curius_id_1_sum,__curius_mul_i32(__curius_add_i32(__curius_id_2_i,1),10));
}
__curius_array_at(__curius_id_0_data, 0, "Curius: a null array is read at LoopUnrollStatements.cs(29,9)")=__curius_id_1_sum;
}
