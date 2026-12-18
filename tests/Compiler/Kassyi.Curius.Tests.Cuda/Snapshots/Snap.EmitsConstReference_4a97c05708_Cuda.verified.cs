inline __device__ const int& RefReadonlyReturns(int* __curius_id_0_a, int* __curius_id_1_b, bool __curius_id_2_first){
return ((*(__curius_id_2_first?&(*__curius_id_0_a):&(*__curius_id_1_b))));
}
