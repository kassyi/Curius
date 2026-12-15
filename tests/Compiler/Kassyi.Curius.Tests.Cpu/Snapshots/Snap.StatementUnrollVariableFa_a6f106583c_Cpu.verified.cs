extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__TestCases__Analyzers__SYN_u156_uLoopUnrollStatements__StatementUnrollVariableFactor(CuriusArray<int> __curius_id_0_data, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_1_sum = 0;
int __curius_id_2_factor = 4;
for(int __curius_id_3_i = 0;__curius_id_3_i<4;__curius_id_3_i++)
{
__curius_id_1_sum=__curius_add_i32(__curius_id_1_sum,__curius_id_3_i);
}
__curius_array_at(__curius_id_0_data, 0, "Curius: a null array is read at LoopUnrollStatements.cs(119,9)")=__curius_id_1_sum;
}
