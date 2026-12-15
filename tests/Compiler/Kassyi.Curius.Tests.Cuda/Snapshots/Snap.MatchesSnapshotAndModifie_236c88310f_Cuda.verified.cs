inline __device__ void RefConditionalExpression(CuriusArray<int> __curius_id_0_a, CuriusArray<int> __curius_id_1_b, bool __curius_id_2_useFirst){
__curius_fn_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowTarget__IncrementRef(&((*(__curius_id_2_useFirst?&__curius_array_at(__curius_id_0_a, 0, "Curius: a null array is read at ControlFlowTarget.cu.cs(21,42)"):&__curius_array_at(__curius_id_1_b, 0, "Curius: a null array is read at ControlFlowTarget.cu.cs(21,53)")))));
}
