namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public static unsafe class CarrierStructs
{
    // Does not compile: the struct contains two larger instances of itself
    public struct Recursive<TFirst, TSecond>
    {
        public Recursive<Recursive<TFirst, TSecond>, TSecond> First;
        public Recursive<TFirst, Recursive<TFirst, TSecond>> Second;
        public int Count;
    }

    public struct Box<T>
    {
        public T Value;

        public struct Nested
        {
            public T Value;
        }
    }

    public struct Tag<T>
    {
        public int Count;
    }

    public ref struct RefField
    {
        public ref int Value;
    }

    public static Recursive<int, int> NoRecursive;
    public static Box<int> NoBoxOfInt;
    public static Box<Box<Box<Box<Box<int>>>>> NoDeepBoxOfInt;
    public static Tag<int[]> NoTagOfArray;
    public static (int, float) NoTuple;
    public static int? NoNullable;
    public static Box<int[]> YesBoxOfArray;
    public static Box<Box<Box<Box<Box<int[]>>>>> YesDeepBoxOfArray;
    public static Box<int[]>.Nested YesNestedInBoxOfArray;
    public static (int, int[]) YesTuple;
    public static RefField YesRefField;
}
