extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__TestCases__Analyzers__SYN_u156_uLoopUnrollStatements__StatementUnrollWhile(CuriusArray<int> __curius_id_0_data, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_1_count = 0;
int __curius_id_2_sum = 0;
#pragma unroll
while(__curius_id_1_count<3)
{
__curius_id_2_sum=__curius_add_i32(__curius_id_2_sum,5);
__curius_id_1_count=__curius_add_i32(__curius_id_1_count,1);
}
__curius_array_at(__curius_id_0_data, 0, "Curius: a null array is read at LoopUnrollStatements.cs(43,9)")=__curius_id_2_sum;
}
