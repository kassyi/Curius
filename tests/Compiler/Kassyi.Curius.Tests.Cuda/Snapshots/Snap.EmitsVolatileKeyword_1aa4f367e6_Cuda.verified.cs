#ifndef __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod__
#define __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod__
struct __curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod
{
volatile int __curius_mb_Flag;
}
;
static_assert(sizeof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod)==4,"Kassyi.Curius.Tests.Shared.Syntax.VolatileState_MicroMod: size");
static_assert(alignof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod)==4,"Kassyi.Curius.Tests.Shared.Syntax.VolatileState_MicroMod: alignment");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod,__curius_mb_Flag)==0,"Kassyi.Curius.Tests.Shared.Syntax.VolatileState_MicroMod.Flag: offset");
#endif
extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__VolatileModifier(CuriusArray<__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod> __curius_id_0_states, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__VolatileState_uMicroMod __curius_id_1_s = __curius_array_at(__curius_id_0_states, 0, "Curius: a null array is read at MicroModifiersTests.cs(36,36)");
__curius_id_1_s.__curius_mb_Flag=1;
__curius_array_at(__curius_id_0_states, 0, "Curius: a null array is read at MicroModifiersTests.cs(38,9)")=__curius_id_1_s;
}
