namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>A point of a turn that the tests observe through <see cref="DivstepBlockDriver.PointReached"/>.</summary>
internal enum DivstepDriverPoint
{
    /// <summary>The driver recorded the event that ends the turn.</summary>
    EventRecorded,

    /// <summary>The driver saw the event that ends the turn complete.</summary>
    EndSeen,
}
