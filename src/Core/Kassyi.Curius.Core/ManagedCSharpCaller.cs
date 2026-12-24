namespace Kassyi.Curius.Core;

// What a host thread had when a C# execution began on it (BeginCSharpExecution), which the end gives back: its thread
// context, and the block state and stack thread of a managed launch that the execution interrupted
internal readonly record struct ManagedCSharpCaller(
    ManagedThreadState Thread,
    ManagedBlockState? BlockState,
    ManagedStackThread? StackThread);
