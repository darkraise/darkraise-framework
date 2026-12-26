using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// What a tree has done so far. The walk and the files that move beside it tell it at the same time.
[Experimental("DRREMOTE001")]
internal sealed class SftpTreeReport(SftpSessionSettings settings)
{
    // A server can have a problem for every name it lists, so the others are only counted.
    private const int MostProblems = 1_000;

    private readonly Lock _gate = new();
    private readonly List<SftpTransferProblem> _problems = [];
    private int _files;
    private int _filesUnchanged;
    private int _directories;
    private long _bytes;
    private int _problemCount;

    // To be read when nothing tells the report anything any more.
    public SftpRefusedNames RefusedNames { get; } = new();

    // What goes wrong with one file or directory alone: the server refused it, this system did, or its path is none that can be
    // sent. A refusal stands inside another exception when it stopped a replacement in several steps. Everything else concerns
    // the whole tree, first of all the end of the connection, which is an IOException too.
    public static bool IsOfOneEntry(Exception failure) =>
        failure switch
        {
            SftpException or SftpReplaceException { InnerException: SftpException } or UnauthorizedAccessException => true,
            RemoteException or ArgumentNullException or ArgumentOutOfRangeException => false,
            IOException or ArgumentException => true,
            _ => false,
        };

    public void AddDirectory()
    {
        lock (_gate)
        {
            _directories++;
        }
    }

    public void AddUnchanged()
    {
        lock (_gate)
        {
            _filesUnchanged++;
        }
    }

    public void AddFile(string path, SftpTransferResult result)
    {
        lock (_gate)
        {
            _files++;
            _bytes += Math.Max(0, result.Length - result.ResumedFrom);
        }

        if (result.SourceChanged)
        {
            Add(path, SftpProblemKind.SourceChanged);
        }

        if (result.AttributesRefused)
        {
            Add(path, SftpProblemKind.AttributesRefused);
        }
    }

    // `path` is the one on the side that is read.
    public void Add(string path, SftpProblemKind kind, Exception? failure = null)
    {
        lock (_gate)
        {
            if (_problems.Count < MostProblems)
            {
                _problems.Add(new SftpTransferProblem(path, kind) { Failure = failure });
            }

            if (_problemCount < int.MaxValue)
            {
                _problemCount++;
            }
        }
    }

    // One for which IsOfOneEntry is true.
    public void AddFailure(string path, string name, Exception failure)
    {
        if (failure is ArgumentException)
        {
            AddRefusedName(path, name, failure);
        }
        else
        {
            Add(path, failure is SftpNameTakenException ? SftpProblemKind.NameCollision : SftpProblemKind.Failed, failure);
            SftpLog.ReplacementStopped(settings, failure);
        }
    }

    public void AddRefusedName(string path, string name, Exception? failure = null)
    {
        lock (_gate)
        {
            RefusedNames.Add(name);
        }

        Add(path, SftpProblemKind.NameRefused, failure);
    }

    public SftpTreeResult ToResult()
    {
        lock (_gate)
        {
            return new SftpTreeResult
            {
                FileCount = _files,
                UnchangedFileCount = _filesUnchanged,
                DirectoryCount = _directories,
                BytesTransferred = _bytes,
                ProblemCount = _problemCount,
                Problems = _problems,
            };
        }
    }
}
