#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures
{
    public delegate int CaptureThunk();

    public delegate CaptureThunk CaptureThunkMaker(int x);

    public delegate CaptureThunk CaptureThunkSource();

    /// <summary>
    /// Lambdas that stay where C# and the C++ closure agree: the delegate does not outlive a variable it captures, so
    /// the closure refers to the variable and sees every write, as in C#. A lambda that returns a lambda makes a
    /// closure that leaves the frame of the outer one on every dialect.
    /// </summary>
    public static partial class LambdaCaptureScopeKernels
    {
        [GpuDeviceFunction]
        public static int WrittenAfterLambdaCalledInScope(int t)
        {
            int j = t;
            Func<int> k = () => j;
            j += 5;
            return k();
        }

        [GpuKernel]
        public static void WrittenAfterLambdaCalledInScopeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = WrittenAfterLambdaCalledInScope(t);
        }

        [GpuDeviceFunction]
        public static int LambdaWritesCapturedLocal(int t)
        {
            int j = t;
            Action inc = () => j += 2;
            inc();
            return j;
        }

        [GpuKernel]
        public static void LambdaWritesCapturedLocalKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaWritesCapturedLocal(t);
        }

        [GpuDeviceFunction]
        public static int ForeachVariableCalledInIteration(int t)
        {
            int sum = 0;
            int[] eSource = [t, 50];
            foreach (int e in eSource)
            {
                Func<int> g = () => e;
                sum = g();
            }

            return sum;
        }

        [GpuKernel]
        public static void ForeachVariableCalledInIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ForeachVariableCalledInIteration(t);
        }

        [GpuDeviceFunction]
        public static int LambdaReturningLambda(int t)
        {
            CaptureThunkMaker mk = x => () => x;
            CaptureThunk a = mk(3 + t);
            CaptureThunk b = mk(5);
            return a() * 10 + b();
        }

        [GpuKernel]
        public static void LambdaReturningLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaReturningLambda(t);
        }

        [GpuDeviceFunction]
        public static int LambdaReturningLambdaWrittenLater(int t)
        {
            int acc = 0;
            CaptureThunkSource mk = () => () => acc;
            acc = 5 + t;
            return mk()();
        }

        [GpuKernel]
        public static void LambdaReturningLambdaWrittenLaterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaReturningLambdaWrittenLater(t);
        }

        // The lambda that the outer lambda returns is used while the stack array of the method lives
        [GpuDeviceFunction]
        public static int NestedReturnedLambdaOfStackArray(int t)
        {
            int[] arr = [t];
            CaptureThunkSource make = () => () => arr[0];
            return make()();
        }

        [GpuKernel]
        public static void NestedReturnedLambdaOfStackArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NestedReturnedLambdaOfStackArray(t);
        }

        // The delegate type of the maker keeps the C++ compiler from inlining it into the caller, where a closure that
        // refers to the ended parameter could still read its value
        [GpuDeviceFunction]
        public static int LambdaOfInnerLocalFunction(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> Inner() => () => p;
                return Inner();
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void LambdaOfInnerLocalFunctionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaOfInnerLocalFunction(t);
        }

        [GpuDeviceFunction]
        public static int HeldLambdaOfInnerLocalFunction(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> k = () => p;
                Func<int> Get() => k;
                return Get();
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void HeldLambdaOfInnerLocalFunctionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = HeldLambdaOfInnerLocalFunction(t);
        }

        // The local function that makes the lambda is reached through another one
        [GpuDeviceFunction]
        public static int LambdaThroughTwoLocalFunctions(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> Last() => () => p;
                Func<int> Middle() => Last();
                return Middle();
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void LambdaThroughTwoLocalFunctionsKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaThroughTwoLocalFunctions(t);
        }

        [GpuDeviceFunction]
        public static int ParameterWrittenBeforeReturnedLambda(int t)
        {
            Func<int> Outer(int p)
            {
                ++p;
                return () => p;
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void ParameterWrittenBeforeReturnedLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ParameterWrittenBeforeReturnedLambda(t);
        }
        // Two calls of one local function: the variable that changes is captured by the lambda that is only called
        [GpuDeviceFunction]
        public static int PassThroughOfOtherLambda(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> Wrap(Func<int> f) => f;
                int j = p;
                Func<int> b = () => j;
                j += 10;
                int q = Wrap(b)();
                return Wrap(() => q);
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void PassThroughOfOtherLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = PassThroughOfOtherLambda(t);
        }

        // The same when the lambda that is only called reads a stack array
        [GpuDeviceFunction]
        public static int PassThroughOfStackArrayLambda(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> Wrap(Func<int> f) => f;
                int[] a = [p, 2, 3];
                int q = Wrap(() => a[0])();
                return Wrap(() => q);
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void PassThroughOfStackArrayLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = PassThroughOfStackArrayLambda(t);
        }

        // A delegate passed by reference: the callee returns it
        [GpuDeviceFunction]
        public static int InArgumentHandedOn(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> Wrap(in Func<int> f) => f;
                Func<int> b = () => p;
                return Wrap(in b);
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void InArgumentHandedOnKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = InArgumentHandedOn(t);
        }

        // A delegate passed by reference: a lambda that the callee makes calls it
        [GpuDeviceFunction]
        public static int InArgumentInClosure(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> Wrap(in Func<int> f)
                {
                    Func<int> g = f;
                    return () => g() + 1;
                }

                Func<int> b = () => p;
                return Wrap(in b);
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void InArgumentInClosureKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = InArgumentInClosure(t);
        }

        // A ref local that stands for the delegate
        [GpuDeviceFunction]
        public static int RefLocalDelegate(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> b = () => p;
                ref Func<int> r = ref b;
                return r;
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void RefLocalDelegateKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = RefLocalDelegate(t);
        }

        // A ref readonly local that stands for the delegate
        [GpuDeviceFunction]
        public static int RefReadonlyLocalDelegate(int t)
        {
            Func<int> Outer(int p)
            {
                Func<int> b = () => p;
                ref readonly Func<int> r = ref b;
                return r;
            }

            Func<int, Func<int>> make = Outer;
            Func<int> first = make(t + 5);
            Func<int> second = make(t + 70);
            return first() * 1000 + second();
        }

        [GpuKernel]
        public static void RefReadonlyLocalDelegateKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = RefReadonlyLocalDelegate(t);
        }
    }
}
