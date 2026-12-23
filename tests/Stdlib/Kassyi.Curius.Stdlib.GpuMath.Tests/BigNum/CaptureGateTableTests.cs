#nullable enable
namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The outcome of every entry of <see cref="CaptureGateTable"/> while the user captures the workspace stream. A recorded
/// operation becomes one node of the graph of the user, and every launch computes what a direct run computes from the
/// operands of that moment. A refused operation leaves the graph and the capture as they were.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class CaptureGateTableTests
{
    // The operands of the capture, and two others that the graph is launched with
    private static readonly int[] s_rounds = [0, 3, 6];

    public static TheoryData<string, CUstreamCaptureMode> RecordedRows()
    {
        var rows = new TheoryData<string, CUstreamCaptureMode>();
        foreach (var entry in CaptureGateTable.Recorded)
        {
            rows.Add(entry.Name, CUstreamCaptureMode.Relaxed);
            rows.Add(entry.Name, CUstreamCaptureMode.ThreadLocal);
            rows.Add(entry.Name, CUstreamCaptureMode.Global);
        }

        return rows;
    }

    public static TheoryData<string> RefusedRows()
    {
        var rows = new TheoryData<string>();
        foreach (var entry in CaptureGateTable.Refused)
        {
            rows.Add(entry.Name);
        }

        return rows;
    }

    [SkippableTheory]
    [MemberData(nameof(RecordedRows))]
    [Scenario(TestScenario.HappyPath)]
    public void Operation_DuringUserCapture_IsOneNodeAndReplaysWithNewOperands(string name, CUstreamCaptureMode mode)
    {
        // mutant: UserCaptureRecord.cs:AddToUserGraph `cuGraphAddChildGraphNode` call removed (no node, spoiled results)
        // mutant: CaptureGate.cs:IsConfirmedIdle `status == CUstreamCaptureStatus.None` -> `true` (the single launches of
        //         the operation become nodes)
        // mutant: UserCaptureRecord.cs:EndSession `if (_added)` branch removed (the temporaries go back to the pool, and
        //         a launch overwrites the operands of a later operation)
        var entry = Find(CaptureGateTable.Recorded, name);
        using var operands = new CaptureGateOperands();
        var expected = new List<uint[]>();
        foreach (var round in s_rounds)
        {
            operands.Load(round);
            operands.Spoil();
            entry.Call(operands);
            expected.Add(operands.Read());
        }

        Assert.DoesNotContain(expected, CaptureGateOperands.IsSpoiled);
        operands.Load(s_rounds[0]);
        var nodes = 0;
        using var graph = UserCapture.Record(operands.Workspace, mode,
            () => nodes = operands.CountNodes(entry.Call));

        Assert.Equal(entry.Nodes, nodes);
        for (var i = 0; i < s_rounds.Length; i++)
        {
            operands.Load(s_rounds[i]);
            operands.Spoil();
            graph.Launch();
            Assert.Equal(expected[i], operands.Read());
        }
    }

    [SkippableTheory]
    [MemberData(nameof(RefusedRows))]
    [Scenario(TestScenario.SadPath)]
    public void Operation_DuringUserCapture_IsRefusedAndTheCaptureGoesOn(string name)
    {
        // mutant: CaptureGate.cs:ThrowIfCannotRead body removed (the read breaks the record with a driver error)
        // mutant: CaptureGate.cs:ThrowIfCannotUpload body removed (the upload is recorded: nothing is thrown)
        // mutant: GpuBigIntDivRem.cs:DivRem the operands copied before `CaptureGate.Run(` (nodes for an operand under an
        //         output)
        // mutant: UserCaptureRecord.cs:Dispose the record added to the graph of the user also after a failure (nodes)
        var entry = Find(CaptureGateTable.Refused, name);
        using var operands = new CaptureGateOperands();
        entry.Call(operands); // the operation itself is right, and its kernels are loaded
        operands.Spoil();
        Exception? thrown = null;
        (CUstreamCaptureStatus Status, int Nodes) before = default;
        (CUstreamCaptureStatus Status, int Nodes) after = default;

        using var graph = UserCapture.Record(operands.Workspace, () =>
        {
            GpuBigIntMath.Add(operands.A, operands.B, operands.Result17);
            before = UserCapture.State(operands.Workspace.Stream);
            thrown = Record.Exception(() => entry.Call(operands));
            after = UserCapture.State(operands.Workspace.Stream);
            GpuBigIntMath.Sub(operands.A, operands.B, operands.Result8);
        });

        Assert.IsType(entry.Exception ?? typeof(NotSupportedException), thrown);
        Assert.Contains("captur", thrown.Message);
        Assert.Equal(1, before.Nodes);
        Assert.Equal(before, after);

        // The operations around the refused one are recorded, and the refused one works again outside the capture
        operands.Spoil();
        graph.Launch();
        var (a, b) = (operands.A.ToBigInteger(), operands.B.ToBigInteger());
        Assert.Equal(a + b, operands.Result17.ToBigInteger());
        Assert.Equal(a - b, operands.Result8.ToBigInteger());
        entry.Call(operands);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Table_CoversTheMembersThatTheListClassifies()
    {
        // CaptureGateMemberTests compares the list with the sources, so a new member needs a line there and, when it
        // enqueues or reads, an entry here
        var recorded = new SortedSet<string>(StringComparer.Ordinal);
        var refused = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "BigNum", "TestData",
            "CaptureMembers.txt")))
        {
            var (kind, member) = SplitLine(line);
            if (kind is "recorded" or "either")
            {
                recorded.Add(member);
            }

            if (kind is "refused" or "either")
            {
                refused.Add(member);
            }
        }

        Assert.NotEmpty(recorded);
        Assert.Equal(recorded, MembersOf(CaptureGateTable.Recorded));
        Assert.Equal(refused, MembersOf(CaptureGateTable.Refused));
    }

    private static (string Kind, string Member) SplitLine(string line)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? ("", line) : (line[..space], line[(space + 1)..]);
    }

    private static SortedSet<string> MembersOf(IReadOnlyList<CaptureGateTable.Entry> entries)
    {
        var members = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            members.Add(entry.Member);
        }

        return members;
    }

    private static CaptureGateTable.Entry Find(IReadOnlyList<CaptureGateTable.Entry> entries, string name)
    {
        foreach (var entry in entries)
        {
            if (entry.Name == name)
            {
                return entry;
            }
        }

        throw new ArgumentException("No such entry: " + name, nameof(name));
    }
}
