// Input of PreludeSpillBudgetTests: the test puts #include "<Prelude.cu>" in front of it. The recursive device
// function makes ptxas compile every function that is not inlined with the call ABI, as in a Curius module with recursion.
__device__ int __curius_fn_Depth(int n, int* a) {
if (n < 0) { __curius_trap(CuriusErrorCode::IndexOutOfRange, 1u); }
return n == 0 ? a[0] : __curius_fn_Depth(n - 1, a) + 1;
}
extern "C" __global__ void __curius_k_Probe(int* a, unsigned int __curius_epoch) {
__curius_launch_epoch = __curius_epoch;
a[threadIdx.x] = __curius_fn_Depth(a[threadIdx.x], a);
}
