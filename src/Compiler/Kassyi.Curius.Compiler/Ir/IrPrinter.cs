using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Ir;

/// <summary>
/// Writes an IR tree as text, for tests and for looking at what the builder made. The text is never output.
/// </summary>
/// <remarks>
/// One statement per line, no indentation, braces on their own lines. Every unary, binary and assignment form is in
/// parentheses. A location is written <c>ref x</c>, a read-only location <c>in x</c>, a pointer value <c>ptr p</c>; a
/// receiver or operand with a category is parenthesized with it, <c>(ref cell).Peek()</c>. Arguments are written in
/// parameter order as <c>name: value</c>; a call whose order of evaluation differs ends in
/// <c>eval(names in the order evaluated)</c>. A jump names its label: a label the user wrote by its name, a label of
/// a loop as <c>continue#n</c> or <c>exit#n</c>, where <c>n</c> counts the loops in the order they are written, so
/// the text shows which loop a jump goes to.
/// </remarks>
internal sealed class IrPrinter
{
    private readonly SourceWriter _writer;
    private readonly IrPrintOptions _options;
    private readonly Dictionary<IrVariable, int> _temporaries;
    private readonly Dictionary<string, int> _temporaryCounts;
    private readonly LoopNumbers _loopNumbers;
    private readonly IrExpressionPrinter _expressions;
    private readonly bool _oneLine;
    private bool _separatorPending;

    private IrPrinter(SourceWriter writer, IrPrintOptions options, IrPrinter? outer = null, bool oneLine = false)
    {
        _writer = writer;
        _oneLine = oneLine;
        _options = options;
        _temporaries = outer?._temporaries ?? [];
        _temporaryCounts = outer?._temporaryCounts ?? new Dictionary<string, int>(StringComparer.Ordinal);
        _loopNumbers = outer?._loopNumbers ?? new LoopNumbers();
        _expressions = new IrExpressionPrinter(this, writer, options);
    }

    /// <summary>Writes a method: its signature and body.</summary>
    public static string Print(IrMethod method, IrPrintOptions options = IrPrintOptions.None)
    {
        using var writer = new SourceWriter();
        var printer = new IrPrinter(writer, options);
        writer.Append($"method {IteratorTypeResolver.FormatType(method.Symbol.ContainingType)}.{method.Symbol.Name}");
        using (writer.Parentheses())
        {
            for (var index = 0; index < method.Parameters.Length; index++)
            {
                var parameter = method.Parameters[index];
                writer.AppendIf(index > 0, ", ");
                printer.WriteVariableType(parameter);
                writer.Append(parameter.Name);
            }
        }

        writer.AppendLine();
        printer.WriteStatement(method.Body);
        return writer.ToString();
    }

    /// <summary>Writes a statement; a block takes several lines.</summary>
    public static string Print(IrStatement statement, IrPrintOptions options = IrPrintOptions.None)
    {
        using var writer = new SourceWriter();
        new IrPrinter(writer, options).WriteStatement(statement);
        return writer.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>
    /// Writes statements one after another, with the temporaries numbered across them (the output of a pass that
    /// replaces one statement with several).
    /// </summary>
    public static string Print(ImmutableArray<IrStatement> statements, IrPrintOptions options = IrPrintOptions.None)
    {
        using var writer = new SourceWriter();
        var printer = new IrPrinter(writer, options);
        foreach (var statement in statements)
        {
            printer.WriteStatement(statement);
        }

        return writer.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>Writes an expression on one line.</summary>
    public static string Print(IrExpression expression, IrPrintOptions options = IrPrintOptions.None)
    {
        using var writer = new SourceWriter();
        new IrPrinter(writer, options)._expressions.WriteExpression(expression);
        return writer.ToString();
    }

    private void WriteStatement(IrStatement statement)
    {
        StartLine();
        switch (statement)
        {
            case IrBlock block:
                WriteBlock(block);
                break;
            case IrLocalDeclaration declaration:
                WriteDeclaration(declaration);
                break;
            case IrExpressionStatement expression:
                WriteExpressionStatement(expression);
                break;
            case IrReturn @return:
                WriteReturn(@return);
                break;
            case IrIf @if:
                WriteIf(@if);
                break;
            case IrWhile @while:
                WriteWhile(@while);
                break;
            case IrDoWhile doWhile:
                WriteDoWhile(doWhile);
                break;
            case IrFor @for:
                WriteFor(@for);
                break;
            case IrForEach forEach:
                WriteForEach(forEach);
                break;
            case IrJump jump:
                WriteJump(jump);
                break;
            case IrLabeledStatement labeled:
                WriteLabeled(labeled);
                break;
            case IrOpaqueStatement opaque:
                WriteOpaque(opaque);
                break;
            default:
                throw new InvalidOperationException("The IR printer has no form for " + statement.GetType().Name + ".");
        }
    }

    private void WriteOpaque(IrOpaqueStatement opaque)
    {
        _writer.Append($"opaque:{IrPrintText.Reason(opaque.Reason)}: {IrPrintText.SyntaxKindName(opaque.Syntax)}");
        EndLine();
    }

    private void WriteExpressionStatement(IrExpressionStatement statement)
    {
        _expressions.WriteExpression(statement.Expression);
        EndLine();
    }

    private void WriteBlock(IrBlock block)
    {
        _writer.Append("{");
        EndLine();
        foreach (var inner in block.Statements)
        {
            WriteStatement(inner);
        }

        StartLine();
        _writer.Append("}");
        EndLine();
    }

    private void WriteDeclaration(IrLocalDeclaration declaration)
    {
        _writer.Append("local ");
        WriteVariableType(declaration.Variable);
        if (declaration.Variable.Kind == IrVariableKind.Temporary)
        {
            WriteVariable(declaration.Variable);
        }
        else
        {
            _writer.Append(declaration.Variable.Name);
        }

        if (declaration.Initializer is { } initializer)
        {
            _writer.Append(" = ");
            _expressions.WriteExpression(initializer);
        }

        EndLine();
    }

    private void WriteReturn(IrReturn @return)
    {
        _writer.Append("return");
        if (@return.Value is { } value)
        {
            _writer.Append(" ");
            _expressions.WriteExpression(value);
        }

        EndLine();
    }

    private void WriteIf(IrIf @if)
    {
        _writer.Append("if ");
        _expressions.WriteExpression(@if.Condition);
        EndLine();
        WriteStatement(@if.Then);
        if (@if.Else is { } @else)
        {
            StartLine();
            _writer.Append("else");
            EndLine();
            WriteStatement(@else);
        }
    }

    private void WriteWhile(IrWhile @while)
    {
        NumberLoop(@while);
        _writer.Append("while ");
        _expressions.WriteExpression(@while.Condition);
        EndLine();
        WriteStatement(@while.Body);
    }

    private void WriteDoWhile(IrDoWhile doWhile)
    {
        NumberLoop(doWhile);
        _writer.Append("do");
        EndLine();
        WriteStatement(doWhile.Body);
        StartLine();
        _writer.Append("while ");
        _expressions.WriteExpression(doWhile.Condition);
        EndLine();
    }

    // for (local int i = 0; (i < n); (i++)) with the parts of the header on one line
    private void WriteFor(IrFor @for)
    {
        NumberLoop(@for);
        _writer.Append("for (");
        for (var index = 0; index < @for.Before.Length; index++)
        {
            _writer.AppendIf(index > 0, ", ");
            _writer.Append(PrintInline(@for.Before[index]));
        }

        _writer.Append("; ");
        if (@for.Condition is { } condition)
        {
            _expressions.WriteExpression(condition);
        }

        _writer.Append("; ");
        for (var index = 0; index < @for.Incrementors.Length; index++)
        {
            _writer.AppendIf(index > 0, ", ");
            _expressions.WriteExpression(@for.Incrementors[index]);
        }

        _writer.Append(")");
        EndLine();
        WriteStatement(@for.Body);
    }

    private void WriteForEach(IrForEach forEach)
    {
        NumberLoop(forEach);
        _writer.Append("foreach ");
        WriteVariableType(forEach.Variable);
        _writer.Append(forEach.Variable.Name);
        _writer.Append(" in ");
        _expressions.WriteExpression(forEach.Collection);
        EndLine();
        WriteStatement(forEach.Body);
    }

    private void WriteJump(IrJump jump)
    {
        _writer.Append(jump.Kind switch
        {
            IrJumpKind.Break => "break ",
            IrJumpKind.Continue => "continue ",
            IrJumpKind.GoTo => "goto ",
            _ => throw new InvalidOperationException("The IR printer has no form for the jump " + jump.Kind + ".")
        });
        WriteLabel(jump.Target);
        EndLine();
    }

    private void WriteLabeled(IrLabeledStatement labeled)
    {
        WriteLabel(labeled.Label);
        _writer.Append(labeled.Statement is null ? ": ;" : ":");
        EndLine();
        if (labeled.Statement is { } statement)
        {
            WriteStatement(statement);
        }
    }

    private void NumberLoop(IrLoop loop)
    {
        if (!_loopNumbers.ByLabel.ContainsKey(loop.ContinueLabel))
        {
            var number = ++_loopNumbers.Count;
            _loopNumbers.ByLabel[loop.ContinueLabel] = number;
            _loopNumbers.ByLabel[loop.ExitLabel] = number;
        }
    }

    private void WriteLabel(IrLabel label)
    {
        if (label.Kind == IrLabelKind.User)
        {
            _writer.Append(label.Name);
            return;
        }

        if (!_loopNumbers.ByLabel.TryGetValue(label, out var number))
        {
            // A jump printed without its loop
            number = ++_loopNumbers.Count;
            _loopNumbers.ByLabel[label] = number;
        }

        var kind = label.Kind == IrLabelKind.Continue ? "continue#" : "exit#";
        _writer.Append(kind + number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>A statement on one line, with the temporaries numbered as in this printer.</summary>
    public string PrintInline(IrStatement statement)
    {
        using var writer = new SourceWriter();
        new IrPrinter(writer, _options, this, oneLine: true).WriteStatement(statement);
        return writer.ToString();
    }

    // Ends a line; on one line, the next line starts after a space instead
    private void EndLine()
    {
        if (_oneLine)
        {
            _separatorPending = true;
        }
        else
        {
            _writer.AppendLine();
        }
    }

    private void StartLine()
    {
        _writer.AppendIf(_separatorPending, " ");
        _separatorPending = false;
    }

    /// <summary>Writes a variable: its name, with the region of an inlined copy, or a temporary by its
    /// number.</summary>
    public void WriteVariable(IrVariable variable)
    {
        if (variable.Kind != IrVariableKind.Temporary)
        {
            _writer.Append(variable.Name);
            _writer.AppendIf(variable.Region > 0, "@" + variable.Region.ToString(CultureInfo.InvariantCulture));
            return;
        }

        if (!_temporaries.TryGetValue(variable, out var number))
        {
            _temporaryCounts.TryGetValue(variable.Name, out number);
            _temporaryCounts[variable.Name] = number + 1;
            _temporaries.Add(variable, number);
        }

        _writer.Append($"${variable.Name}{number}");
    }

    private void WriteVariableType(IrVariable variable) =>
        _writer.Append(
            $"{IrPrintText.RefKindModifier(variable.RefKind)}{IteratorTypeResolver.FormatType(variable.Type)} ");

    // The numbers of the loops written so far, shared with the printers of one-line parts
    private sealed class LoopNumbers
    {
        public Dictionary<IrLabel, int> ByLabel { get; } = [];

        public int Count { get; set; }
    }
}
