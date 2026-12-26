using Darkraise.Remote.Sftp;

namespace Darkraise.Tests.Remote.Sftp;

// What the transfer of a tree returns, as somebody meets it who makes one in a test of his own.
public sealed class SftpTreeResultTests
{
    [Fact]
    public void A_new_result_says_that_nothing_was_done()
    {
        var result = new SftpTreeResult();
        Assert.Equal((0, 0, 0, 0L, 0), CountsOf(result));
        Assert.Empty(result.Problems);
    }

    // A server chose the name. What a log gets of it is one line that moves no cursor.
    [Fact]
    public void A_problem_and_a_progress_are_one_line_whatever_the_name_is()
    {
        const string Name = "up/a\n\u001B[2Jroot logged in";
        const string Shown = @"up/a\n\u001B[2Jroot logged in";
        Assert.Equal($"Failed: {Shown}", new SftpTransferProblem(Name, SftpProblemKind.Failed).ToString());
        Assert.Equal($"{Shown}: 1234567 bytes", new SftpProgress(Name) { FileBytes = 1_234_567 }.ToString());
    }

    [Fact]
    public void A_result_keeps_what_it_is_given()
    {
        var failure = new IOException("no");
        SftpTransferProblem[] problems =
        [
            new("a", SftpProblemKind.Failed) { Failure = failure },
            new("b", SftpProblemKind.Exists),
        ];
        var result = new SftpTreeResult
        {
            FileCount = 1,
            UnchangedFileCount = 2,
            DirectoryCount = 3,
            BytesTransferred = long.MaxValue,
            ProblemCount = 1_001,
            Problems = problems,
        };
        Assert.Equal((1, 2, 3, long.MaxValue, 1_001), CountsOf(result));

        // A copy: what happens to the array later is nothing to the result.
        problems[0] = new SftpTransferProblem("c", SftpProblemKind.TooDeep);
        Assert.Equal(["a", "b"], result.Problems.Select(static problem => problem.Path));
        Assert.Same(failure, result.Problems[0].Failure);
        Assert.Null(result.Problems[1].Failure);
    }

    [Fact]
    public void Problems_are_equal_when_everything_in_them_is()
    {
        var failure = new IOException("no");
        var problem = new SftpTransferProblem("a", SftpProblemKind.Failed) { Failure = failure };
        Assert.Equal(problem, new SftpTransferProblem("a", SftpProblemKind.Failed) { Failure = failure });
        Assert.NotEqual(problem, problem with { Path = "b" });
        Assert.NotEqual(problem, problem with { Kind = SftpProblemKind.Exists });
        Assert.NotEqual(problem, problem with { Failure = null });
        (string path, SftpProblemKind kind) = problem;
        Assert.Equal(("a", SftpProblemKind.Failed), (path, kind));
    }

    [Fact]
    public void What_cannot_be_is_refused_by_its_name()
    {
        Assert.Equal("FileCount", NameOf(static () => new SftpTreeResult { FileCount = -1 }));
        Assert.Equal("UnchangedFileCount", NameOf(static () => new SftpTreeResult { UnchangedFileCount = -1 }));
        Assert.Equal("DirectoryCount", NameOf(static () => new SftpTreeResult { DirectoryCount = -1 }));
        Assert.Equal("BytesTransferred", NameOf(static () => new SftpTreeResult { BytesTransferred = -1 }));
        Assert.Equal("ProblemCount", NameOf(static () => new SftpTreeResult { ProblemCount = -1 }));
        Assert.Equal("Problems", NameOf(static () => new SftpTreeResult { Problems = null! }));
        Assert.Equal("Path", NameOf(static () => new SftpTransferProblem(null!, SftpProblemKind.Failed)));
        Assert.Equal("Path", NameOf(static () => new SftpTransferProblem("a", SftpProblemKind.Failed) with { Path = null! }));
    }

    private static (int Files, int Unchanged, int Directories, long Bytes, int Problems) CountsOf(SftpTreeResult result) =>
        (result.FileCount, result.UnchangedFileCount, result.DirectoryCount, result.BytesTransferred, result.ProblemCount);

    private static string? NameOf(Func<object> make) => Assert.ThrowsAny<ArgumentException>(make).ParamName;
}
