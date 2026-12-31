namespace Kassyi.Curius.Core;

/// <summary>What a range of the race detector holds, which the text of a report names it by.</summary>
internal enum RaceRangeKind
{
    /// <summary>The data of an argument of the launch (an array, a span or a reference).</summary>
    Argument,

    /// <summary>A region of the shared memory of the block.</summary>
    SharedMemory,

    /// <summary>A block that device code took from the device heap.</summary>
    DeviceHeap
}
