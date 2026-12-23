[assembly:
    SuppressMessage("ReSharper", "UnusedMember.Global", Scope = "namespaceanddescendants",
        Target = "Kassyi.Curius.Compiler.Diagnostics", Justification = "Public API exposed for compiler usage")]
#pragma warning disable RS2008 // Enable analyzer release tracking

namespace Kassyi.Curius.Compiler.Diagnostics;

/// <summary>Defines Roslyn diagnostic descriptors and error rules for Curius GPU kernel compilation.</summary>
/// <remarks>
/// **[AI AGENT INSTRUCTION]**
/// Do NOT manually add new DiagnosticDescriptor properties to this file.
/// This file is a partial class. All diagnostic rules are automatically generated at compile-time.
/// To add or modify a diagnostic, edit the <c>diagnostics.yml</c> file in this directory, or
/// <c>provisional.yml</c> for a form that is stopped only until its issue is done.
/// </remarks>
public static partial class CuriusDiagnostics
{
}
