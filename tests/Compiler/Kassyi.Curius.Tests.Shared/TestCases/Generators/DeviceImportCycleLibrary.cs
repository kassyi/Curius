// A library with two structs whose getters create each other: the record of each holds the text of the whole cycle
namespace DeviceImportCycleCase
{
    public struct CycleCart
    {
        public float X;

        public CyclePolar Polar => new CyclePolar { R = X };
    }

    public struct CyclePolar
    {
        public float R;

        public CycleCart Cart => new CycleCart { X = R };
    }
}
