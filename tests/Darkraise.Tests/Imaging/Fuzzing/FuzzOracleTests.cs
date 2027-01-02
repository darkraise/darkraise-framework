using Darkraise.Data.Drivers;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class FuzzOracleTests
{
    private const long KiB = 1024;
    private const long MiB = 1024 * KiB;
    private const long GiB = 1024 * MiB;

    private static readonly string[] Figures = ["MaxRequest", "IdentifyBudget", "BufferBudget", "HeapCeiling"];
    private static readonly TimeSpan Deadline = FuzzOracle.TheoryDeadline;

    private volatile bool _release;

    private static FuzzBudgets Budgets(long maxRequest = GiB, long identify = GiB, long buffer = GiB, long heap = GiB) =>
        new(maxRequest, identify, buffer, heap);

    private static FuzzTarget Target(Action<ReadOnlyMemory<byte>, FuzzContext> run, FuzzBudgets? budgets = null) =>
        new("test", [], [], budgets ?? new FuzzBudgets(MiB, MiB, MiB, 64 * MiB), null, true, run);

    private static void Request(long bytes) => CodecBuffers.Return(CodecBuffers.Rent((int)bytes));

    private static FuzzVerdict Evaluate(FuzzTarget target)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, new byte[] { 1, 2, 3 }, Deadline);
    }

    [Theory]
    [InlineData("malformed", FuzzKind.Pass, "Darkraise.Imaging.MalformedFileException")]
    [InlineData("limit", FuzzKind.Pass, "Darkraise.IO.LimitExceededException")]
    [InlineData("codec fault", FuzzKind.Crash, "Darkraise.Imaging.CodecFaultException")]
    [InlineData("index", FuzzKind.Crash, "System.IndexOutOfRangeException")]
    [InlineData("io", FuzzKind.Crash, "System.IO.IOException")]
    [InlineData("out of memory", FuzzKind.Crash, "System.OutOfMemoryException")]
    [InlineData("invalid operation", FuzzKind.Crash, "System.InvalidOperationException")]
    [InlineData("foreign cancellation", FuzzKind.Crash, "System.OperationCanceledException")]
    public void Typed_format_errors_pass_and_everything_else_crashes(string error, FuzzKind kind, string type)
    {
        using var foreign = new CancellationTokenSource();
        foreign.Cancel();
        FuzzVerdict verdict = Evaluate(Target((_, _) => throw Error(error, foreign.Token)));

        Assert.Equal(kind, verdict.Kind);
        Assert.Equal(type, verdict.ExceptionType);
        Assert.False(string.IsNullOrEmpty(verdict.StackTrace));
    }

    // The oracle must classify these exact runtime types, reserved ones included.
#pragma warning disable CA2201
    private static Exception Error(string error, CancellationToken foreign) =>
        error switch
        {
            "malformed" => new MalformedFileException("bad chunk"),
            "limit" => new LimitExceededException("too wide"),
            "codec fault" => new CodecFaultException("png", new IndexOutOfRangeException()),
            "index" => new IndexOutOfRangeException(),
            "io" => new IOException(),
            "out of memory" => new OutOfMemoryException(),
            "invalid operation" => new InvalidOperationException(),
            "foreign cancellation" => new OperationCanceledException(foreign),
            _ => new ArgumentOutOfRangeException(nameof(error)),
        };
#pragma warning restore CA2201

    [Theory]
    [InlineData("MaxRequest")]
    [InlineData("IdentifyBudget")]
    [InlineData("BufferBudget")]
    [InlineData("HeapCeiling")]
    [InlineData("MaxRequest then malformed")]
    [InlineData("MaxRequest before BufferBudget")]
    public void Each_budget_figure_is_overcap(string row)
    {
        FuzzBudgets budgets;
        Action<ReadOnlyMemory<byte>, FuzzContext> run;
        switch (row)
        {
            case "MaxRequest":
                budgets = Budgets(maxRequest: MiB);
                run = (_, _) => Request(2 * MiB);
                break;
            case "IdentifyBudget":
                budgets = Budgets(identify: MiB);
                run = (_, _) =>
                {
                    for (int i = 0; i < 4; i++)
                        Request(512 * KiB);
                };
                break;
            case "BufferBudget":
                budgets = Budgets(buffer: 4 * MiB);
                run = (_, context) =>
                {
                    context.MarkIdentifyDone();
                    for (int i = 0; i < 10; i++)
                        Request(512 * KiB);
                };
                break;
            case "HeapCeiling":
                budgets = Budgets(heap: 64 * MiB);
                run = (_, _) => GC.KeepAlive(new byte[128 * MiB]);
                break;
            case "MaxRequest then malformed":
                budgets = Budgets(maxRequest: MiB);
                run = (_, _) =>
                {
                    Request(2 * MiB);
                    throw new MalformedFileException("after the request");
                };
                break;
            case "MaxRequest before BufferBudget":
                budgets = Budgets(maxRequest: MiB, buffer: MiB);
                run = (_, _) => Request(2 * MiB);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row));
        }

        FuzzVerdict verdict = Evaluate(Target(run, budgets));

        Assert.Equal(FuzzKind.Overcap, verdict.Kind);
        Assert.NotNull(verdict.Message);
        if (row == "MaxRequest before BufferBudget")
        {
            int maxRequest = verdict.Message.IndexOf("MaxRequest", StringComparison.Ordinal);
            Assert.True(maxRequest >= 0, verdict.Message);
            Assert.True(verdict.Message.IndexOf("BufferBudget", StringComparison.Ordinal) > maxRequest, verdict.Message);
            return;
        }
        string figure = row.Split(' ')[0];
        Assert.Contains(figure, verdict.Message, StringComparison.Ordinal);
        foreach (string other in Figures.Where(f => f != figure))
            Assert.DoesNotContain(other, verdict.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Request_verdicts_ignore_the_pool_state()
    {
        FuzzTarget target = Target((_, _) => Request(2 * MiB), Budgets(maxRequest: MiB));
        byte[] input = [1, 2, 3];

        FuzzVerdict fresh = Evaluate(target);
        Assert.Equal(FuzzKind.Overcap, fresh.Kind);
        Assert.Equal(2 * MiB, fresh.MaxRequestBytes);

        using var oracle = new FuzzOracle();
        for (int i = 0; i < 20; i++)
        {
            FuzzVerdict verdict = oracle.Evaluate(target, input, Deadline);
            Assert.Equal(FuzzKind.Overcap, verdict.Kind);
            Assert.Equal(2 * MiB, verdict.MaxRequestBytes);
        }
    }

    [Fact]
    public void A_sink_violation_is_contract()
    {
        using var oracle = new FuzzOracle();
        byte[] input = [1, 2, 3];
        ContractSink? used = null;

        FuzzVerdict returned = oracle.Evaluate(
            Target(
                (_, context) =>
                {
                    used = context.UseSink(false);
                    used.WriteRows(0, 0, 1, new byte[4], 4);
                }
            ),
            input,
            Deadline
        );
        Assert.Equal(FuzzKind.Contract, returned.Kind);
        Assert.Same(used, oracle.LastSink);

        FuzzVerdict thrown = oracle.Evaluate(
            Target(
                (_, context) =>
                {
                    context.UseSink(false).WriteRows(0, 0, 1, new byte[4], 4);
#pragma warning disable CA2201 // a crash after the violation, of the type a decoder bug throws
                    throw new IndexOutOfRangeException();
#pragma warning restore CA2201
                }
            ),
            input,
            Deadline
        );
        Assert.Equal(FuzzKind.Contract, thrown.Kind);
        Assert.Equal("System.IndexOutOfRangeException", thrown.ExceptionType);

        FuzzVerdict none = oracle.Evaluate(Target((_, _) => { }), input, Deadline);
        Assert.Equal(FuzzKind.Pass, none.Kind);
        Assert.Null(oracle.LastSink);

        FuzzVerdict twice = oracle.Evaluate(
            Target(
                (_, context) =>
                {
                    context.UseSink(false);
                    context.UseSink(false);
                }
            ),
            input,
            Deadline
        );
        Assert.Equal(FuzzKind.Crash, twice.Kind);
        Assert.Equal("System.InvalidOperationException", twice.ExceptionType);
    }

    [Fact(Timeout = 30000)]
    public async Task A_run_past_its_deadline_is_hang()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var oracle = new FuzzOracle();
        byte[] input = [1, 2, 3];
        TimeSpan deadline = TimeSpan.FromMilliseconds(200);
        try
        {
            FuzzTarget spin = Target(
                (_, _) =>
                {
                    while (!_release)
                        Thread.SpinWait(100);
                }
            );
            FuzzVerdict spun = await Task.Run(() => oracle.Evaluate(spin, input, deadline), token);
            Assert.Equal(FuzzKind.Hang, spun.Kind);
            Assert.Null(spun.StackTrace);
            Assert.NotNull(spun.Message);
            Assert.Contains("identify: no", spun.Message, StringComparison.Ordinal);
            Assert.Contains("rows:", spun.Message, StringComparison.Ordinal);
        }
        finally
        {
            _release = true;
        }

        FuzzTarget polling = Target(
            (_, context) =>
            {
                while (true)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    Thread.Sleep(1);
                }
            }
        );
        FuzzVerdict cancelled = await Task.Run(() => oracle.Evaluate(polling, input, deadline), token);
        Assert.Equal(FuzzKind.Hang, cancelled.Kind);

        // Returns inside the oracle's grace period, ignoring the token: still past its deadline.
        FuzzTarget late = Target((_, _) => Thread.Sleep(deadline + TimeSpan.FromMilliseconds(300)));
        FuzzVerdict overran = await Task.Run(() => oracle.Evaluate(late, input, deadline), token);
        Assert.Equal(FuzzKind.Hang, overran.Kind);
        Assert.Null(overran.StackTrace);
    }

    [Fact(Timeout = 30000)]
    public async Task Verdicts_follow_hang_contract_overcap_crash_precedence()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var oracle = new FuzzOracle();
        byte[] input = [1, 2, 3];
        FuzzBudgets budgets = Budgets(maxRequest: MiB);

        FuzzVerdict contract = oracle.Evaluate(
            Target(
                (_, context) =>
                {
                    context.UseSink(false).WriteRows(0, 0, 1, new byte[4], 4);
                    Request(2 * MiB);
                },
                budgets
            ),
            input,
            Deadline
        );
        Assert.Equal(FuzzKind.Contract, contract.Kind);

        FuzzVerdict overcap = oracle.Evaluate(
            Target(
                (_, _) =>
                {
                    Request(2 * MiB);
#pragma warning disable CA2201 // a crash after the over-cap request, of the type a decoder bug throws
                    throw new IndexOutOfRangeException();
#pragma warning restore CA2201
                },
                budgets
            ),
            input,
            Deadline
        );
        Assert.Equal(FuzzKind.Overcap, overcap.Kind);

        try
        {
            FuzzTarget violatesThenSpins = Target(
                (_, context) =>
                {
                    context.UseSink(false).WriteRows(0, 0, 1, new byte[4], 4);
                    while (!_release)
                        Thread.SpinWait(100);
                }
            );
            FuzzVerdict hang = await Task.Run(
                () => oracle.Evaluate(violatesThenSpins, input, TimeSpan.FromMilliseconds(200)),
                token
            );
            Assert.Equal(FuzzKind.Hang, hang.Kind);
        }
        finally
        {
            _release = true;
        }
    }

    [Fact]
    public void Finding_exception_carries_kind_and_message()
    {
        var verdict = new FuzzVerdict(FuzzKind.Overcap, "MaxRequest 2097152 > 1048576", null, null, 0, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal("overcap: MaxRequest 2097152 > 1048576", new FuzzFindingException(verdict).Message);
    }

    [Theory]
    [InlineData("database exception", FuzzKind.Pass, "Darkraise.Data.Drivers.DatabaseProtocolException")]
    [InlineData("index", FuzzKind.Crash, "System.IndexOutOfRangeException")]
    [InlineData("format exception", FuzzKind.Crash, "Darkraise.Imaging.MalformedFileException")]
    [InlineData("database buffer over MaxRequest", FuzzKind.Overcap, null)]
    public void Expected_family_is_honoured(string row, FuzzKind kind, string? type)
    {
        Action<ReadOnlyMemory<byte>, FuzzContext> run = row switch
        {
            "database exception" => (_, _) => throw new DatabaseProtocolException("malformed"),
            "index" => (_, _) => throw Error("index", CancellationToken.None),
            "format exception" => (_, _) => throw new MalformedFileException("a codec's refusal"),
            _ => (_, _) => DatabaseBuffers.Return(DatabaseBuffers.Rent((int)(2 * MiB))),
        };
        FuzzTarget target = Target(run, Budgets(maxRequest: MiB)) with { Expected = e => e is DatabaseException };

        FuzzVerdict verdict = Evaluate(target);

        Assert.Equal(kind, verdict.Kind);
        Assert.Equal(type, verdict.ExceptionType);
        if (kind == FuzzKind.Overcap)
            Assert.Equal(2 * MiB, verdict.MaxRequestBytes);
    }
}
