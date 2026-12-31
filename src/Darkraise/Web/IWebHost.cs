using System.Security.Cryptography;

namespace Darkraise.Web;

/// <summary>
/// What a <see cref="WebPage"/> needs from the program that shows it: a clock, a way back onto the owner thread, and a
/// place to run background work. Win32UI's host posts through the UI thread's synchronization context and runs
/// background work on the thread pool; tests use <see cref="ManualWebHost"/>.
/// </summary>
public interface IWebHost
{
    /// <summary>Gets the time on a monotonic clock, from any origin.</summary>
    TimeSpan Now { get; }

    /// <summary>Queues a callback to run later on the owner thread, the thread that created the page.</summary>
    /// <param name="callback">The callback.</param>
    void Post(Action callback);

    /// <summary>Queues work to run off the owner thread: file reads and image decodes.</summary>
    /// <param name="work">The work; it reports its result through <see cref="Post"/>.</param>
    void RunBackground(Action work);

    /// <summary>
    /// Puts text on the clipboard for the page's script, which the page allows only just after the user clicked or
    /// pressed a key.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether the clipboard took it.</returns>
    bool SetClipboardText(string text);

    /// <summary>
    /// Shows the user a message from the page's script (<c>alert</c>) and returns once it is closed. The script waits, one
    /// message at a time, and only a few are shown without the user acting on the page. The host may run a message loop
    /// meanwhile: input the page is given then, and a load that finishes, wait for the script to end.
    /// </summary>
    /// <param name="message">The message, whose text is the page's: show it as the page's own words.</param>
    void ShowAlert(string message);

    /// <summary>
    /// Asks the user where to save a file a page gives through a link with a <c>download</c> attribute, and saves it there.
    /// Called on the owner thread, in a call of its own posted through <see cref="Post"/>, at most once for each click or key
    /// press of the user and never while an earlier call has not returned; the host may run a message loop. The bytes and the
    /// name are the page's: a host always asks, writes nothing the user did not agree to and opens nothing it wrote. The
    /// page is told nothing, neither where the file went nor whether it was saved. Unless a host overrides it, no file is
    /// saved, which the page's report says.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns>Whether the host saves files; true also when the user chose not to save this one.</returns>
    bool SaveFile(WebFileDownload file) => false;

    /// <summary>
    /// Asks the user a question from the page's script (<c>confirm</c>) and returns once it is answered, under the same
    /// rules as <see cref="ShowAlert"/>.
    /// </summary>
    /// <param name="message">The question, whose text is the page's: show it as the page's own words.</param>
    /// <returns>Whether the user agreed; false, as after a cancel, from a host that does not ask.</returns>
    bool ShowConfirm(string message) => false;

    /// <summary>
    /// Asks the user for a line of text for the page's script (<c>prompt</c>) and returns once it is given, under the same
    /// rules as <see cref="ShowAlert"/>.
    /// </summary>
    /// <param name="message">The question, whose text is the page's: show it as the page's own words.</param>
    /// <param name="defaultText">The text the page puts there first.</param>
    /// <returns>The text, which the page cuts at 65,536 characters; null, as after a cancel, from a host that does not ask.</returns>
    string? ShowPrompt(string message, string defaultText) => null;

    /// <summary>
    /// Asks the user whether what a form sent may be sent again: the page it gave is loaded anew, by a reload or by going
    /// back or forward. Called on the owner thread; the host may run a message loop. A page that leads there itself has the
    /// user asked once until the next click or key press; what the host loads is asked about each time.
    /// </summary>
    /// <param name="address">The address the form goes to.</param>
    /// <returns>Whether the user agreed; false, which leaves the page shown as it is, from a host that does not ask.</returns>
    bool ConfirmResend(string address) => false;

    /// <summary>
    /// Asks the user whether to leave a page that would lose something, such as a text that is not saved: a script of it wants
    /// that. Called on the owner thread; the host may run a message loop. The page has no word in the question. It is asked once
    /// until the next click or key press; what the host itself loads is asked about each time.
    /// </summary>
    /// <param name="address">The address of the page in the window.</param>
    /// <returns>Whether to go on; true from a host that does not ask.</returns>
    bool ConfirmLeave(string address) => true;

    /// <summary>
    /// Fills bytes at random for the page's script (<c>crypto.randomUUID</c>): with the system's secure random numbers,
    /// unless a host for tests gives others.
    /// </summary>
    /// <param name="bytes">The bytes to fill.</param>
    void FillRandom(Span<byte> bytes) => RandomNumberGenerator.Fill(bytes);
}
