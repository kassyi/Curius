namespace Kassyi.Curius.Tools.Probe;

/// <summary>The command line.</summary>
/// <param name="Files">The case files.</param>
/// <param name="Configs">The configurations to run.</param>
/// <param name="Only">The names of the kernels to run; empty for all.</param>
/// <param name="OutDir">Where the projects and the JSON results go.</param>
internal sealed record ProbeOptions(List<string> Files, string[] Configs, string[] Only, string OutDir)
{
    /// <summary>The help text.</summary>
    public const string Help =
        """
        Usage: just probe <case.cs>... [--config auto,sm,stack] [--only <name>,...] [--out <folder>]

        A case file registers kernels as top-level statements and then declares them:

          using static K;
          Probe.Add("Swap", () => { var r = new int[32]; LaunchSwap(r, gridDimX: 1, blockDimX: 32); return Probe.Text(r); });
          static partial class K { [GpuKernel] public static void Swap(int[] r) { ... } }

        Probe.Add compares each path with the kernel run as C#; a kernel with a barrier or a warp intrinsic does not run
        that way, and its row shows "? <value>". Probe.Check takes a verdict written by hand (Probe.Compare).
        Exit code: 0, 1 when a kernel did not run although nothing reported it, 2 for a wrong command line or case.
        """;

    /// <summary>Reads the arguments.</summary>
    /// <exception cref="KernelBatchAbortException">An argument is wrong.</exception>
    public static ProbeOptions Parse(string[] args, string repoRoot)
    {
        var files = new List<string>();
        string[] configs = ["auto"];
        string[] only = [];
        string outDir = Path.Combine(repoRoot, "tmp", "tool-owned", "probe");
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--config":
                    configs = Value(ref i).Split(',');
                    break;
                case "--only":
                    only = Value(ref i).Split(',');
                    break;
                case "--out":
                    outDir = Path.GetFullPath(Value(ref i));
                    break;
                case ['-', ..] unknown:
                    throw new KernelBatchAbortException($"Unknown option '{unknown}'.\n\n{Help}");
                case var file:
                    files.Add(Path.GetFullPath(file));
                    break;
            }
        }

        foreach (string config in configs)
        {
            if (Array.IndexOf(ProbeProject.Configurations, config) < 0)
            {
                throw new KernelBatchAbortException($"Unknown configuration '{config}'.\n\n{Help}");
            }
        }

        return files.Count > 0
            ? new ProbeOptions(files, configs, only, outDir)
            : throw new KernelBatchAbortException(Help);

        string Value(ref int i) =>
            ++i < args.Length ? args[i] : throw new KernelBatchAbortException($"{args[i - 1]} needs a value.\n\n{Help}");
    }
}
