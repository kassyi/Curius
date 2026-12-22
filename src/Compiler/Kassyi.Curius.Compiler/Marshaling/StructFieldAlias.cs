namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// A field of a <c>ref</c>, <c>in</c> or <c>ref readonly</c> struct parameter that the caller may pass for a <c>ref</c>
/// array parameter beside it (<c>Launch(ref s, ref s.Inner.Items)</c>), which the launchers then give the parameter as
/// its slot (<see cref="ArrayReferenceWriteBack"/>).
/// </summary>
/// <param name="StructOrdinal">The ordinal of the struct parameter.</param>
/// <param name="Path">The field as a C# member access below the struct (<c>Inner.Items</c>), in the native shadow struct.</param>
/// <param name="HostSteps">The fields on the path, as the launcher reaches each on the host value.</param>
internal readonly record struct StructFieldAlias(int StructOrdinal, string Path, EquatableArray<HostFieldStep> HostSteps)
{
    /// <summary>
    /// The host variable of the field below <paramref name="holder"/>, a variable of the struct parameter's type:
    /// <c>holder.Inner.Items</c>, and for a field that the launcher cannot name
    /// <c>Unsafe.As&lt;S, S.__curius_host_mirror&gt;(ref holder)._items</c>.
    /// </summary>
    public string HostVariable(string holder)
    {
        var expression = holder;
        foreach (var step in HostSteps)
        {
            expression = step.MirrorType is null
                ? $"{expression}.{step.Name}"
                : $"{HostTypeNames.Unsafe}.As<{step.HostType}, {step.MirrorType}>(ref {expression}).{step.Name}";
        }

        return expression;
    }
}
