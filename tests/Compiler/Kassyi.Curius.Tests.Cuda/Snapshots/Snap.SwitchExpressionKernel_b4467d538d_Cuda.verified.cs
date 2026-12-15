extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__ControlFlowKernels__SwitchExpressionKernel(CuriusArray<int> __curius_id_0_input, CuriusArray<int> __curius_id_1_output, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
int __curius_id_2_tid = (int)threadIdx.x;
int __curius_id_3_val = __curius_array_at(__curius_id_0_input, __curius_id_2_tid, "Curius: a null array is read at ControlFlowKernels.cu.cs(36,19)");
__curius_array_at(__curius_id_1_output, __curius_id_2_tid, "Curius: a null array is read at ControlFlowKernels.cu.cs(37,9)")=([&]() {
switch(__curius_id_3_val)
{
case 1: return 10;
case 2: return 20;
case 3: return 30;
default: return 99;
}
}());
}
