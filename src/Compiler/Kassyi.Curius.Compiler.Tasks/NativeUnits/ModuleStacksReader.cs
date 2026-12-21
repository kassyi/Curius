namespace Kassyi.Curius.Compiler.Tasks.NativeUnits;

/// <summary>
/// Reads every unit of every native module once and decides, per module, whether it runs its GPU threads on native
/// stacks, from the line that the generator wrote on line 2 of each unit (<see cref="Cpu.NativeStacksLine"/>).
/// </summary>
/// <remarks>
/// A unit without the line (a <c>.g.cpp</c> of an older compiler, or one that does not exist) and units of one module
/// that disagree are errors, not a guess: the flags that follow decide whether the module is safe to run on stacks.
/// </remarks>
internal static class ModuleStacksReader
{
    /// <summary>
    /// Reads the modules. Logs an error for each module that cannot be decided and returns <c>null</c> then.
    /// </summary>
    public static ModuleStacksRead[]? Read(NativeModuleGroup[] modules, TaskLoggingHelper log)
    {
        var reads = new ModuleStacksRead[modules.Length];
        var failed = false;
        for (var i = 0; i < modules.Length; i++)
        {
            if (!TryReadModule(modules[i], log, out reads[i]))
            {
                failed = true;
            }
        }

        return failed ? null : reads;
    }

    private static bool TryReadModule(NativeModuleGroup module, TaskLoggingHelper log, out ModuleStacksRead read)
    {
        var files = new NativeUnitFile[module.Units.Length];
        var valid = true;
        for (var i = 0; i < module.Units.Length; i++)
        {
            files[i] = NativeUnitFile.Read(module.Units[i].SourcePath);
            if (!files[i].Exists)
            {
                log.LogError(
                    $"The C++ source '{module.Units[i].SourcePath}' of module '{module.ModuleStem}' does not exist.");
                valid = false;
            }
            else if (files[i].RunsOnNativeStacks is null)
            {
                log.LogError(
                    $"The C++ source '{module.Units[i].SourcePath}' of module '{module.ModuleStem}' has no native " +
                    $"stacks line ('{Cpu.NativeStacksLine.Marker} true' or 'false') on line 2: it was written by an " +
                    "older Curius compiler. Rebuild the project so that the generator writes it again.");
                valid = false;
            }
        }

        var runsOnNativeStacks = valid && files[0].RunsOnNativeStacks == true;
        if (valid)
        {
            for (var i = 1; i < files.Length; i++)
            {
                if (files[i].RunsOnNativeStacks != files[0].RunsOnNativeStacks)
                {
                    log.LogError(
                        $"The units of module '{module.ModuleStem}' disagree on the native stacks line: " +
                        $"'{module.Units[0].SourcePath}' says {Describe(files[0])}, '{module.Units[i].SourcePath}' " +
                        $"says {Describe(files[i])}. Rebuild the project so that the generator writes them again.");
                    valid = false;
                    break;
                }
            }
        }

        read = new ModuleStacksRead(files, runsOnNativeStacks);
        return valid;
    }

    private static string Describe(NativeUnitFile file) =>
        file.RunsOnNativeStacks == true ? "true" : "false";
}
