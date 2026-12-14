#nullable enable
using System;

namespace Kassyi.Curius.Tests.Shared.Differential;

public partial class PointerLaunchDifferentialTests
{
    private static partial Action<DiffBuffers, LaunchShape>? GetTwoLengthsLaunchPtr() => null;
    private static partial Action<DiffBuffers, LaunchShape>? GetOptionalLengthLaunchPtr() => null;
}
