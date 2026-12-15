inline __device__ void NamedBreakGoto(CuriusArray<int> __curius_id_0_output, int __curius_id_1_limit){
int __curius_id_2_sum = 0;
for(int __curius_id_3_i = 0;__curius_id_3_i<10;__curius_id_3_i++)
{
for(int __curius_id_4_j = 0;__curius_id_4_j<10;__curius_id_4_j++)
{
__curius_id_2_sum=__curius_add_i32(__curius_id_2_sum,1);
if(__curius_id_2_sum>=__curius_id_1_limit)
{
goto __curius_id_5_ExitLoops;
}
}
}
__curius_id_5_ExitLoops:
__curius_array_at(__curius_id_0_output, 0, "Curius: a null array is read at LoopsAndJumpsTests.cs(102,9)")=__curius_id_2_sum;
}
