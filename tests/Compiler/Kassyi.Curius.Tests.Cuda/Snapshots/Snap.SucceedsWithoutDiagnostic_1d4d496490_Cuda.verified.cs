extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__ImplicitStackallocArray(CuriusArray<int> __curius_id_0_output, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_1_data[3]={ 10, 20, 30 };
__curius_array_at(__curius_id_0_output, 0, "Curius: a null array is read at MicroModifiersTests.cs(75,9)")=__curius_add_i32(__curius_id_1_data[1],3);
}
