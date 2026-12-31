namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>The values of a cell as C#: its place, its names and the two operands of its form.</summary>
internal sealed class MatrixCell
{
    /// <summary>The field of the struct with an <c>init</c> accessor that holds the block size.</summary>
    internal const string WidthField = "width";

    private readonly int[] _values;
    private readonly MatrixForm _form;

    // x as the first operand reads it, and as the later one writes it; the element is the struct with the getter, or x
    private readonly string _x;
    private readonly string _written;
    private readonly string _element;

    /// <summary>Reads the values of <paramref name="kernel"/>.</summary>
    internal MatrixCell(MatrixKernel kernel)
    {
        _values = kernel.Values;
        _form = MatrixForms.All[_values[(int)MatrixAxisId.Form]];
        Place = MatrixPlaces.All[_values[(int)MatrixAxisId.Place]];
        var (type, suffix) = MatrixAxes.Types[_values[(int)MatrixAxisId.Type]];
        var c = new MatrixCellNames(
            kernel.Id, type, suffix, Value(MatrixAxisId.Later) == MatrixAxes.MutatingGetter);
        if (Place.Owner == MatrixPlaceOwner.InitAccessor)
        {
            // An accessor is a host method for the compiler, which refuses BlockDimension there
            c = c with { Width = WidthField };
        }

        Names = c;
        string index = Place.IsIndexed ? $"[{c.Local("at")}]" : string.Empty;
        string member = c.Counted ? ".V" : string.Empty;
        _element = (Place.Written ?? Place.Storage)(c) + index;
        _x = Place.Storage(c) + index + member;
        _written = _element + member;
    }

    /// <summary>The place of <c>x</c>.</summary>
    internal MatrixPlace Place { get; }

    /// <summary>The names and types of the kernel.</summary>
    internal MatrixCellNames Names { get; }

    /// <summary>Returns the value name on <paramref name="axis"/>.</summary>
    internal string Value(MatrixAxisId axis) => MatrixAxes.Value(_values, axis);

    /// <summary>Returns the statement of the form with its operands.</summary>
    internal string RenderForm() => RenderForm(RenderLater());

    /// <summary>Returns the later operand; for <c>ref-and-value</c> it is the whole call.</summary>
    internal string RenderLater()
    {
        if (_form.Name == MatrixAxes.RefAndValue)
        {
            return BothArguments();
        }

        string q = Later(_form.Logs || Value(MatrixAxisId.First) == MatrixAxes.LogOrder);
        return Value(MatrixAxisId.Parens) == MatrixAxes.Yes ? $"({q})" : q;
    }

    /// <summary>Returns the statement of the form with <paramref name="q"/> as its later operand.</summary>
    internal string RenderForm(string q)
    {
        var c = Names;
        string first = Value(MatrixAxisId.First);
        if (_form.Name == MatrixAxes.RefAndValue)
        {
            return _form.Render(c, _x, q);
        }

        if (_form.Name == MatrixAxes.Compound)
        {
            return _form.Render(c, _written, q);
        }

        // "in x", or only x, which C# passes by reference as well
        string? argument = first switch
        {
            MatrixAxes.InArgument => "in " + _x,
            "in-implicit" => _x,
            _ => null,
        };
        if (argument is not null && _form.RenderIn is { } renderIn)
        {
            return renderIn(c, argument, q);
        }

        if (first == MatrixAxes.Read && _form.RenderRead is { } renderRead)
        {
            return renderRead(c, $"(int){_x}", q);
        }

        string p = first switch
        {
            MatrixAxes.Read => $"(int){_x}",
            MatrixAxes.LogOrder => $"LogFirst((int){_x}, log, {c.Local("gid")})",
            MatrixAxes.Increment => $"(int)({_x}++)",
            _ when argument is not null => $"ReadIn{c.TypeSuffix}({argument})",
            _ => throw new InvalidOperationException($"No operand for first={first}."),
        };
        return _form.Render(c, p, q);
    }

    // A call that takes x by reference and by value: C# copies the value before the call changes x
    private string BothArguments()
    {
        string split = Value(MatrixAxisId.Split) switch
        {
            MatrixAxes.None or MatrixAxes.Around => string.Empty,
            MatrixAxes.BarrierBefore => "AfterBarrier",
            MatrixAxes.ShuffleAfter => "ThenShuffle",
            var name => throw new InvalidOperationException($"No call for split={name}."),
        };
        return $"BumpBoth{split}{Names.TypeSuffix}(ref {_written}, {_x})";
    }

    // The later operand, an int expression that writes x or the index of x. The split point stands around the value it
    // writes, before the write, or around its result.
    private string Later(bool logs)
    {
        var c = Names;
        string split = Value(MatrixAxisId.Split);
        string logArguments = logs ? $", log, {c.Local("gid")}" : string.Empty;
        string logged = logs ? "Logged" : string.Empty;
        string later = Value(MatrixAxisId.Later);
        switch (later)
        {
            case MatrixAxes.Assign:
                return Outer($"(int)({_written} = ({c.Type}){Inner("77")})");
            case MatrixAxes.CheckedTarget:
                return Outer($"(int)(checked({_written}) = ({c.Type}){Inner("77")})");
            case MatrixAxes.AddAssign:
                return Outer($"(int)({_written} += ({c.Type}){Inner("5")})");
            case "pre-increment":
                return split is MatrixAxes.ShuffleValue or MatrixAxes.BarrierBefore
                    ? $"{Inner("0")} + (int)(++{_written})"
                    : Outer($"(int)(++{_written})");
            case MatrixAxes.ExtensionBlock:
                return Outer($"{_written}.BumpX({Inner("9")})");
            case MatrixAxes.ThisMethod:
                return Outer($"{c.Local("Bump")}({Inner("9")})");
            case MatrixAxes.MoveIndex:
                return Outer($"({c.Local("at")} = {Inner("2")}) + 5");
            case MatrixAxes.MutatingGetter:
                return split == MatrixAxes.BarrierBefore
                    ? $"{Inner("0")} + Peek{c.TypeSuffix}({_element}.Next, 2)"
                    : Outer($"Peek{c.TypeSuffix}({_element}.Next, {Inner("2")})");
            case MatrixAxes.RefArgument:
                return split switch
                {
                    MatrixAxes.BarrierBefore =>
                        $"BumpAfterBarrier{logged}{c.TypeSuffix}(ref {_written}, 9{logArguments})",
                    MatrixAxes.ShuffleAfter =>
                        $"BumpThenShuffle{logged}{c.TypeSuffix}(ref {_written}, 9{logArguments})",
                    _ => Outer($"Bump{c.TypeSuffix}(ref {_written}, {Inner("9")})"),
                };
            default:
                throw new InvalidOperationException($"No operand for later={later}.");
        }

        string Inner(string value) => split switch
        {
            MatrixAxes.ShuffleValue when logs => $"ShuffleLogged({value}{logArguments})",
            MatrixAxes.ShuffleValue => MatrixHelpers.SelfShuffle + value + MatrixHelpers.SelfLane,
            MatrixAxes.BarrierBefore => $"Suspend{logged}({value}{logArguments})",
            _ => value,
        };

        string Outer(string value) => split switch
        {
            MatrixAxes.ShuffleAfter when logs => $"ShuffleLogged({value}{logArguments})",
            MatrixAxes.ShuffleAfter => $"Warp.ShuffleXorSync({FuzzSplitOracle.FullMaskLiteral}, {value}, 0)",
            MatrixAxes.None or MatrixAxes.Around when logs => $"LogLater({value}{logArguments})",
            _ => value,
        };
    }
}
