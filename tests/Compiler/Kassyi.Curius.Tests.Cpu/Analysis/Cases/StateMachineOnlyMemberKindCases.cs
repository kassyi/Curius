using Kassyi.Curius.Core;

namespace StateMachineOnlyMemberKindCases
{
    public static class Steps
    {
        [GpuDeviceFunction]
        public static ref int Slot(int[] data) => ref data[0];

        [GpuDeviceFunction]
        public static int Waited()
        {
            Gpu.SyncThreads();
            return 1;
        }
    }

    // Each member that is no method holds the same split in a ref-returned target (CURI0062)
    public sealed class Members
    {
        private readonly int[] _data = new int[1];

        public static int operator +(Members members, int value) => Steps.Slot(members._data) = Steps.Waited();

        public static explicit operator int(Members members) => Steps.Slot(members._data) = Steps.Waited();

        public int Block
        {
            get { return Steps.Slot(_data) = Steps.Waited(); }
        }

        public int Arrow => Steps.Slot(_data) = Steps.Waited();

        public int this[int index] => Steps.Slot(_data) = Steps.Waited();

        ~Members() => Steps.Slot(_data) = Steps.Waited();
    }
}
