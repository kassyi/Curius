inline __device__ void SwitchGotoCase(CuriusArray<int> __curius_id_0_output, int __curius_id_1_mode){
int __curius_id_2_acc = 0;
switch(__curius_id_1_mode)
{
case 1:
__curius_switch_1_state_1:
{
__curius_id_2_acc=__curius_add_i32(__curius_id_2_acc,10);
goto __curius_switch_1_state_2;
}
case 2:
__curius_switch_1_state_2:
{
__curius_id_2_acc=__curius_add_i32(__curius_id_2_acc,20);
goto __curius_switch_1_state_default;
}
default:
__curius_switch_1_state_default:
{
__curius_id_2_acc=__curius_add_i32(__curius_id_2_acc,5);
break;
}
}
__curius_array_at(__curius_id_0_output, 0, "Curius: a null array is read at LoopsAndJumpsTests.cs(83,9)")=__curius_id_2_acc;
}
