using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What an application hears of the transfer of one file: how often, on which thread, and which numbers.
internal sealed class SftpProgressTests
{
    private const int Piece = SftpTransferFace.Piece;
    private const int Length = (5 * Piece) + 17;

    private const string Download = "download";
    private const string Upload = "upload";
    private const string Copy = "copy";
    private const string CopyByClient = "copy by the client";

    public static TheoryData<string> Kinds => [Download, Upload, Copy, CopyByClient];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The clock goes on by 60 ms with each piece, so two pieces take more than 100 ms and one does not.
    [Theory(Timeout = 30_000)]
    [InlineData(Download)]
    [InlineData(Upload)]
    public async Task A_report_comes_every_100_ms_at_the_most_and_at_the_end(string kind)
    {
        var clock = new ManualClock();
        await using SftpPair pair = await OpenAsync(kind, clock);
        List<TimeSpan> times = [];
        var progress = new ProgressLog(_ => times.Add(clock.Elapsed));
        await TransferAsync(pair, kind, progress, _ => clock.Advance(TimeSpan.FromMilliseconds(60)), Token);
        SftpProgress[] reports = progress.Reports;
        Assert.True(reports.Length > 3, $"There were {reports.Length} reports.");
        for (int i = 1; i < reports.Length - 1; i++)
        {
            Assert.InRange((times[i] - times[i - 1]).TotalMilliseconds, 100, 120);
        }

        Assert.All(reports[..^1], static report => Assert.Equal(0, report.FilesCompleted));
        Assert.Equal(Moved(kind == Upload ? "target" : "file", Length) with { FilesCompleted = 1 }, reports[^1]);
    }

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Kinds))]
    public async Task What_an_application_throws_over_a_report_ends_nothing(string kind)
    {
        await using SftpPair pair = await OpenAsync(kind);
        var progress = new ProgressLog(static _ => throw new InvalidOperationException("The window is gone."));
        SftpTransferResult result = await TransferAsync(pair, kind, progress, before: null, Token);
        Assert.Equal(new SftpTransferResult { Length = Length }, result);

        // It hears of the end although it has thrown before.
        Assert.True(progress.Reports.Length > 1, "There was one report at the most.");
        Assert.Equal(1, progress.Reports[^1].FilesCompleted);
    }

    // The application calls from the thread of its window. Neither the bytes nor the reports may hold that one up, although the
    // server of this test answers inside the call that asks.
    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Kinds))]
    public async Task Nothing_happens_on_the_callers_thread(string kind)
    {
        await using SftpPair pair = await OpenAsync(kind);
        var threads = new ConcurrentQueue<bool>();
        var progress = new ProgressLog(_ => Note());
        CancellationToken token = Token;
        Task? call = null;
        var caller = new Thread(() => call = TransferAsync(pair, kind, progress, _ => Note(), token));
        caller.Start();
        caller.Join();
        await call!;
        Assert.NotEmpty(threads);
        Assert.All(threads, static isOfThePool => Assert.True(isOfThePool, "The caller's thread did some of the work."));

        void Note() => threads.Enqueue(Thread.CurrentThread.IsThreadPoolThread);
    }

    // What was sent can still be lost, and who counted it would show a file as whole when the line goes dead.
    [Fact(Timeout = 30_000)]
    public async Task An_upload_counts_what_the_server_has_acknowledged()
    {
        const int Whole = 3 * Piece;
        var clock = new ManualClock();
        var acknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Time = clock,
            Script = request => request.Type == SftpMessageType.Write ? PipelineRig.Held(request, acknowledged.Task) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        using var source = new SftpPatternStream(Whole, _ => clock.Advance(TimeSpan.FromSeconds(1)));
        var progress = new ProgressLog();
        Task<SftpTransferResult> call = pair.Client.UploadFileAsync(source, "target", null, progress, Token);
        while (pair.Sent(SftpMessageType.Write).Length < 3 && !call.IsCompleted)
        {
            await Task.Delay(1, Token);
        }

        Assert.Empty(progress.Reports);
        acknowledged.SetResult();
        await call;
        Assert.Equal(Moved("target", Whole, Whole) with { FilesCompleted = 1 }, progress.Reports[^1]);
    }

    // The bar of the file goes on where it stood, and a speed that is made of BytesTransferred is that of this call.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_an_earlier_call_has_moved_counts_for_the_file_alone(bool isUpload)
    {
        const int Whole = 20 * Piece;
        SftpMessageType moves = isUpload ? SftpMessageType.Write : SftpMessageType.Read;
        using var folder = new SftpTransferFolder();
        folder.Write("source", SftpTransferFace.Pattern(Whole));
        var files = new SftpPeerFiles();
        files.AddPattern("source", Whole);
        var dying = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == moves && request.Offset == 18 * Piece)
                {
                    SftpTransferFace.Die();
                }

                return null;
            },
        };
        await using (SftpPair cut = await SftpPair.OpenAsync(files, dying))
        {
            await Assert.ThrowsAsync<RemoteConnectionException>(() => MoveAsync(cut, new ProgressLog()));
        }

        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var progress = new ProgressLog();
        SftpTransferResult result = await MoveAsync(pair, progress);
        Assert.InRange(result.ResumedFrom, 1, Whole - Piece);
        SftpProgress[] reports = progress.Reports;
        Assert.All(reports, report => Assert.Equal(result.ResumedFrom, report.FileBytes - report.BytesTransferred));
        Assert.Equal(Whole, reports[^1].FileBytes);
        Assert.Equal(1, reports[^1].FilesCompleted);

        Task<SftpTransferResult> MoveAsync(SftpPair pairOfCall, ProgressLog log)
        {
            SftpTransferOptions resuming = SftpTransferFace.Resuming;
            return isUpload
                ? pairOfCall.Client.UploadFileAsync(folder.At("source"), "target", resuming, log, Token)
                : pairOfCall.Client.DownloadFileAsync("source", folder.At("target"), resuming, log, Token);
        }
    }

    // A server that copies says nothing until it is through with what it was asked for, which is 32 MiB at the most. The one of this
    // test copies nothing.
    [Fact(Timeout = 30_000)]
    public async Task A_copy_by_the_server_is_told_slice_by_slice()
    {
        const long Slice = 32 * 1024 * 1024;
        const long Whole = (2 * Slice) + 5;
        var clock = new ManualClock();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Whole);
        var options = new SftpServerPeerOptions
        {
            Time = clock,
            Script = request =>
            {
                if (request.Extension == "copy-data")
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    return new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.None));
                }

                bool measures = request is { Type: SftpMessageType.Stat, Path: not "file" };
                return measures ? request.Show(new SftpAttributes { Length = Whole }) : null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        var progress = new ProgressLog();
        await pair.Client.CopyFileAsync("file", "target", false, progress, Token);
        SftpProgress whole = Moved("file", Whole, Whole);
        Assert.Equal(
            [Moved("file", Slice, Whole), Moved("file", 2 * Slice, Whole), whole, whole with { FilesCompleted = 1 }],
            progress.Reports
        );
    }

    [Fact(Timeout = 30_000)]
    public async Task A_report_names_the_file_on_the_side_that_is_read_and_its_length_if_it_has_one()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", SftpTransferFace.Pattern(3));
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, source);
        using var begun = new SftpPatternStream(5) { Position = 2 };
        using var pipe = new SftpPatternStream(3, canSeek: false);
        using var destination = new SftpPatternStream(3);
        var files = new SftpPeerFiles();
        files.AddPattern("file", 3);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpClient client = pair.Client;
        List<(string Path, long? Length, Func<ProgressLog, Task> Transfer)> transfers =
        [
            (Path.GetFullPath(source), 3, progress => client.UploadFileAsync(relative, "a", null, progress, Token)),
            ("./b", 3, progress => client.UploadFileAsync(begun, "./b", null, progress, Token)),
            ("c", null, progress => client.UploadFileAsync(pipe, "c", null, progress, Token)),
            ("./file", 3, progress => client.DownloadFileAsync("./file", folder.At("d"), null, progress, Token)),
            ("file", 3, progress => client.DownloadFileAsync("file", destination, progress, Token)),
            ("file", 3, progress => client.CopyFileAsync("file", "e", false, progress, Token)),
        ];
        foreach ((string path, long? length, Func<ProgressLog, Task> transfer) in transfers)
        {
            var progress = new ProgressLog();
            await transfer(progress);
            Assert.All(progress.Reports, report => Assert.Equal(path, report.Path));
            Assert.Equal(Moved(path, 3) with { FileLength = length, FilesCompleted = 1 }, progress.Reports[^1]);
        }
    }

    // FilesCompleted is what an application counts by, so a file that has failed must not be in it. The clock stands still.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_fails_is_told_once_more_and_not_counted()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        var options = new SftpServerPeerOptions
        {
            Time = new ManualClock(),
            Script = static request =>
                request is { Type: SftpMessageType.Read, Offset: 2 * Piece } ? request.Refuse(SftpError.Failure) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        var progress = new ProgressLog();
        await Assert.ThrowsAsync<SftpException>(() => TransferAsync(pair, Download, progress, before: null, Token));
        Assert.Equal([Moved("file", Piece), Moved("file", 2 * Piece)], progress.Reports);
    }

    [Fact(Timeout = 30_000)]
    public async Task An_empty_file_is_told_once()
    {
        var files = new SftpPeerFiles();
        files.AddFile("empty", []);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var progress = new ProgressLog();
        using var destination = new MemoryStream();
        await pair.Client.DownloadFileAsync("empty", destination, progress, Token);
        Assert.Equal([Moved("empty", 0, 0) with { FilesCompleted = 1 }], progress.Reports);
    }

    // The files of a tree move at the same time. One that is on its way passes by while the application is still at a report, and
    // one that ends waits, because nobody would hear of its end otherwise.
    [Fact(Timeout = 30_000)]
    public async Task Reports_come_one_at_a_time_and_no_end_is_left_out()
    {
        var clock = new ManualClock();
        CancellationToken token = Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var leave = new ManualResetEventSlim();
        int inside = 0;
        int most = 0;
        var progress = new ProgressLog(report =>
        {
            most = Math.Max(most, Interlocked.Increment(ref inside));
            if (report.Path == "slow")
            {
                entered.TrySetResult();
                leave.Wait(token);
            }

            Interlocked.Decrement(ref inside);
        });
        var meter = new SftpProgressMeter(progress, clock);
        SftpFileMeter slow = meter.Begin("slow", 100, resumedFrom: 0);
        SftpFileMeter quick = meter.Begin("quick", length: null, resumedFrom: 7);
        Task moving = RunAlone(() => slow.Add(10));
        await entered.Task.WaitAsync(token);
        clock.Advance(TimeSpan.FromSeconds(1));
        quick.Add(5);
        Task ending = RunAlone(() => quick.End(completed: true));

        // A meter that does not wait has the time to show it. One that does is still at it, however long this takes.
        await Task.Delay(30, token);
        bool hasWaited = !ending.IsCompleted;
        leave.Set();
        await moving;
        await ending;
        Assert.True(hasWaited, "The end of a file has not waited for the report before it.");
        Assert.Equal(1, most);
        SftpProgress[] expected =
        [
            new("slow")
            {
                FileBytes = 10,
                FileLength = 100,
                BytesTransferred = 10,
            },
            new("quick")
            {
                FileBytes = 12,
                FilesCompleted = 1,
                BytesTransferred = 15,
            },
        ];
        Assert.Equal(expected, progress.Reports);

        // On a thread of its own, because it stands still meanwhile.
        static Task RunAlone(Action action) =>
            Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    // As when it cancels the transfer: what waits for that ends on the same thread, inside the handler. It hears of the end when
    // it has returned.
    [Fact]
    public void A_handler_that_ends_files_is_not_called_inside_itself()
    {
        int inside = 0;
        int most = 0;
        SftpFileMeter? other = null;
        var progress = new ProgressLog(report =>
        {
            most = Math.Max(most, ++inside);
            if (report.Path == "first")
            {
                other!.End(completed: true);
            }

            inside--;
        });
        var meter = new SftpProgressMeter(progress, new ManualClock());
        other = meter.Begin("other", length: null, resumedFrom: 0);
        meter.Begin("first", 100, resumedFrom: 0).Add(10);
        Assert.Equal(1, most);
        Assert.Equal(
            [("first", 0), ("other", 1)],
            progress.Reports.Select(static report => (report.Path, report.FilesCompleted))
        );
    }

    // A server with the file "file", which leaves the copying to the client in a "copy by the client".
    private static Task<SftpPair> OpenAsync(string kind, ManualClock? clock = null)
    {
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        var options = new SftpServerPeerOptions
        {
            Extensions = SftpFace.AllExtensions & ~(kind == CopyByClient ? SftpExtensions.CopyData : SftpExtensions.None),
            Time = clock ?? TimeProvider.System,
        };
        return SftpPair.OpenAsync(files, options);
    }

    // Downloads "file" into a stream, uploads a stream to "target", or copies the one to the other. `before` hears of each piece
    // that such a stream takes or gives.
    private static async Task<SftpTransferResult> TransferAsync(
        SftpPair pair,
        string kind,
        ProgressLog progress,
        Action<long>? before,
        CancellationToken token
    )
    {
        using var stream = new SftpPatternStream(Length, before);
        return kind switch
        {
            Download => await pair.Client.DownloadFileAsync("file", stream, progress, token),
            Upload => await pair.Client.UploadFileAsync(stream, "target", null, progress, token),
            _ => await pair.Client.CopyFileAsync("file", "target", false, progress, token),
        };
    }

    // So many bytes of a file that an only call transfers from its beginning on, and that is not complete.
    private static SftpProgress Moved(string path, long bytes, long length = Length) =>
        new(path)
        {
            FileBytes = bytes,
            FileLength = length,
            BytesTransferred = bytes,
        };

    // Keeps what it is told, and does `then` with it.
    private sealed class ProgressLog(Action<SftpProgress>? then = null) : IProgress<SftpProgress>
    {
        private readonly ConcurrentQueue<SftpProgress> _reports = new();

        public SftpProgress[] Reports => [.. _reports];

        public void Report(SftpProgress value)
        {
            _reports.Enqueue(value);
            then?.Invoke(value);
        }
    }
}

// What an application gives to a transfer and gets back from it.
internal sealed class SftpTransferValueTests
{
    [Fact]
    public void Nothing_that_is_counted_is_negative()
    {
        var progress = new SftpProgress("file");
        List<(string Property, Func<object> Make)> wrong =
        [
            (nameof(SftpProgress.FileBytes), () => progress with { FileBytes = -1 }),
            (nameof(SftpProgress.FileLength), () => progress with { FileLength = -1 }),
            (nameof(SftpProgress.FilesCompleted), () => progress with { FilesCompleted = -1 }),
            (nameof(SftpProgress.BytesTransferred), () => progress with { BytesTransferred = -1 }),
            (nameof(SftpTransferResult.Length), () => new SftpTransferResult { Length = -1 }),
            (nameof(SftpTransferResult.ResumedFrom), () => new SftpTransferResult { ResumedFrom = -1 }),
        ];
        foreach ((string property, Func<object> make) in wrong)
        {
            Assert.Equal(property, Assert.Throws<ArgumentOutOfRangeException>(make).ParamName);
        }
    }

    [Fact]
    public void A_report_without_a_path_is_refused()
    {
        var progress = new SftpProgress("file");
        List<Func<object>> wrong = [() => new SftpProgress(null!), () => progress with { Path = null! }];
        foreach (Func<object> make in wrong)
        {
            Assert.Equal(nameof(SftpProgress.Path), Assert.Throws<ArgumentNullException>(make).ParamName);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void Both_ends_of_the_range_of_files_at_once_are_in_it(int count)
    {
        var options = new SftpTransferOptions { MaxConcurrentFiles = count };
        Assert.Equal(count, SftpTransferOptions.Checked(options, isUpload: false, isStream: false).MaxConcurrentFiles);
    }

    // Whoever gives no options replaces what is there, and nothing else happens that he did not ask for.
    [Fact]
    public void The_defaults_are_the_same_with_options_and_without()
    {
        foreach (SftpTransferOptions? given in new[] { null, new SftpTransferOptions() })
        {
            SftpTransferOptions options = SftpTransferOptions.Checked(given, isUpload: true, isStream: true);
            Assert.True(options.Overwrite);
            Assert.Equal(8, options.MaxConcurrentFiles);
            bool[] others =
            [
                options.Resume,
                options.InPlace,
                options.PreserveTimes,
                options.PreservePermissions,
                options.FlushToDisk,
                options.FollowLinks,
            ];
            Assert.All(others, static isOn => Assert.False(isOn));
        }
    }
}
