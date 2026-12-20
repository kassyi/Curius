namespace Kassyi.Curius.Compiler.Tasks.NativeUnits;

/// <summary>The units of one native module as read from disk, and whether the module runs on native stacks.</summary>
/// <param name="Units">What each unit holds, in the order of <see cref="NativeModuleGroup.Units"/>.</param>
/// <param name="RunsOnNativeStacks">The value that every unit of the module carries on its native stacks line.</param>
internal readonly record struct ModuleStacksRead(NativeUnitFile[] Units, bool RunsOnNativeStacks);
