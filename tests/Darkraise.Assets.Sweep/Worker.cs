using Darkraise.Imaging;

namespace Darkraise.Assets.Sweep;

/// <summary>Runs one file through its format's reader; it throws when the file does not load.</summary>
internal delegate void AssetReader(string path);

/// <summary>
/// The child side of a sweep. A request is <c>format TAB path</c>; its reply is <c>ok</c>, <c>failed TAB reason</c>
/// (the reader refused the file within its contract, or the file could not be read) or <c>crashed TAB reason</c>
/// (the reader threw anything else).
/// </summary>
internal static class Worker
{
    public const string Ok = "ok";
    public const string Failed = "failed";
    public const string Crashed = "crashed";

    public static string Request(string format, string path) => $"{format}\t{path}";

    /// <summary>Answers each line of <paramref name="requests"/> until it ends.</summary>
    public static void Run(TextReader requests, TextWriter replies, Func<string, AssetReader?> readers)
    {
        while (requests.ReadLine() is { } request)
        {
            string[] fields = request.Split('\t', 2);
            replies.Write(Check(fields[0], fields.Length == 2 ? fields[1] : "", readers));
            replies.Write('\n');
            replies.Flush();
        }
    }

    private static string Check(string format, string path, Func<string, AssetReader?> readers)
    {
        if (readers(format) is not { } reader)
            return $"{Crashed}\tno reader for '{format}'";

        try
        {
            reader(path);
            return Ok;
        }
        // The registry wraps what a codec threw outside its contract; the sweep is there to find exactly that.
        catch (CodecFaultException fault)
        {
            return Reply(Crashed, fault.InnerException ?? fault);
        }
        catch (Exception refusal) when (refusal is FileFormatException or IOException or UnauthorizedAccessException)
        {
            return Reply(Failed, refusal);
        }
        catch (Exception fault)
        {
            return Reply(Crashed, fault);
        }
    }

    private static string Reply(string outcome, Exception exception)
    {
        string message = string.Join(' ', exception.Message.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return $"{outcome}\t{exception.GetType().Name}: {message}";
    }
}
