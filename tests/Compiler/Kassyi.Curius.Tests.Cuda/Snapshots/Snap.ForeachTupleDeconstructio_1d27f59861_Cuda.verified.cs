using __curius_tuple_layout___curius_tuple_of_2_Int32_Int32 = System_ValueTuple<int, int>;
static_assert(sizeof(__curius_tuple_layout___curius_tuple_of_2_Int32_Int32)==8,"(int X, int Y): size");
static_assert(alignof(__curius_tuple_layout___curius_tuple_of_2_Int32_Int32)==4,"(int X, int Y): alignment");
static_assert(offsetof(__curius_tuple_layout___curius_tuple_of_2_Int32_Int32,Item1)==0,"(int X, int Y).Item1: offset");
static_assert(offsetof(__curius_tuple_layout___curius_tuple_of_2_Int32_Int32,Item2)==4,"(int X, int Y).Item2: offset");
extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__ForeachTupleDeconstruction(CuriusArray<System_ValueTuple<int, int>> __curius_id_0_pairs, CuriusArray<int> __curius_id_1_output, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_2_sum = 0;
/*unsupported:ForEachVariableStatement*/
__curius_array_at(__curius_id_1_output, 0, "Curius: a null array is read at MicroModifiersTests.cs(56,9)")=__curius_id_2_sum;
}
