#ifndef __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0__
#define __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0__
struct __curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0
{
int __curius_mb_Left;
int __curius_mb_Right;
}
;
static_assert(sizeof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0)==8,"Kassyi.Curius.Tests.Shared.Syntax.FileLocalPair_MicroMod(file 0): size");
static_assert(alignof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0)==4,"Kassyi.Curius.Tests.Shared.Syntax.FileLocalPair_MicroMod(file 0): alignment");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0,__curius_mb_Left)==0,"Kassyi.Curius.Tests.Shared.Syntax.FileLocalPair_MicroMod(file 0).Left: offset");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0,__curius_mb_Right)==4,"Kassyi.Curius.Tests.Shared.Syntax.FileLocalPair_MicroMod(file 0).Right: offset");
#endif
extern "C" __global__ void __curius_k_Kassyi__Curius__Tests__Shared__Syntax__MicroModifiersTarget__FileLocalTypes(CuriusArray<int> __curius_id_0_output, unsigned int __curius_epoch){
__curius_launch_epoch = __curius_epoch;
__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0 __curius_id_1_p = ([&]() {
__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__FileLocalPair_uMicroMod_f0 __curius_tmp{}; __curius_tmp.__curius_mb_Left = 10; __curius_tmp.__curius_mb_Right = 20; return __curius_tmp; }
());
__curius_array_at(__curius_id_0_output, 0, "Curius: a null array is read at MicroModifiersTests.cs(21,9)")=__curius_add_i32(__curius_id_1_p.__curius_mb_Left,__curius_id_1_p.__curius_mb_Right);
}
