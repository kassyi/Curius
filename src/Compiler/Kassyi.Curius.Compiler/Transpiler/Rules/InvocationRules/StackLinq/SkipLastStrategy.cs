using static Kassyi.Curius.Compiler.CuriusInternalNames.StackLinq;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.InvocationRules.StackLinq;

internal sealed class SkipLastStrategy : IStackLinqIntermediateStrategy
{
    public void EmitInitialValue(ref TranspileContext context, in LinqStage stage, int stageIndex)
    {
    }

    public void Emit(ref TranspileContext context, in LinqStage stage, int stageIndex, ref int valIndex, ref int openBraces)
    {
    }
}
