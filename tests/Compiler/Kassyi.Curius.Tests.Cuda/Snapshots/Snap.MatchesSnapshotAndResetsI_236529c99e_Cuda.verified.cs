#ifndef __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData__
#define __CURIUS_STRUCT___curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData__
struct __curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData
{
int __curius_mb_X;
float __curius_mb_Y;
}
;
static_assert(sizeof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData)==8,"Kassyi.Curius.Tests.Shared.Syntax.SampleData: size");
static_assert(alignof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData)==4,"Kassyi.Curius.Tests.Shared.Syntax.SampleData: alignment");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData,__curius_mb_X)==0,"Kassyi.Curius.Tests.Shared.Syntax.SampleData.X: offset");
static_assert(offsetof(__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData,__curius_mb_Y)==4,"Kassyi.Curius.Tests.Shared.Syntax.SampleData.Y: offset");
#endif
inline __device__ void DefaultLiteral(CuriusArray<__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData> __curius_id_0_items, CuriusArray<int> __curius_id_1_counts){
__curius_ty_Kassyi__Curius__Tests__Shared__Syntax__SampleData __curius_id_2_s = {};
int __curius_id_3_c = {};
__curius_array_at(__curius_id_0_items, 0, "Curius: a null array is read at ControlFlowTarget.cu.cs(28,9)")=__curius_id_2_s;
__curius_array_at(__curius_id_1_counts, 0, "Curius: a null array is read at ControlFlowTarget.cu.cs(29,9)")=__curius_id_3_c;
}
