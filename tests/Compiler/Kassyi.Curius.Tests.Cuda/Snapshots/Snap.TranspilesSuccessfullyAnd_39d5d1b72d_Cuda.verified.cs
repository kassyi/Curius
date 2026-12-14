extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__StringsAndAttributesTarget__LoopUnrollAttribute(CuriusArray<int> __curius_id_0_output, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_1_acc = 0;
#pragma unroll 4
for(int __curius_id_2_i = 0;__curius_id_2_i<4;__curius_id_2_i++)
{
__curius_id_1_acc=__curius_add_i32(__curius_id_1_acc,__curius_id_2_i);
}
__curius_array_at(__curius_id_0_output, 0, "Curius: a null array is read at StringsAndAttributesTests.cs(40,9)")=__curius_id_1_acc;
}
