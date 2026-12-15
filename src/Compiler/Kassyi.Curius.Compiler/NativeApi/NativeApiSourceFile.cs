namespace Kassyi.Curius.Compiler.NativeApi;

/// <summary>The path and text of a native API definition file (<c>CuriusApi="true"</c>).</summary>
internal readonly record struct NativeApiSourceFile(string Path, string Text);
