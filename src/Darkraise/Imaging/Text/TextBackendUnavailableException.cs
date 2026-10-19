namespace Darkraise.Imaging.Text;

/// <summary>
/// Thrown when text editing is asked of an engine whose <see cref="EngineOptions.Text"/> is null. It derives from
/// <see cref="NotSupportedException"/>, so a host that already catches that type keeps working, while a host that
/// must tell this refusal from any other unsupported operation catches this type instead of reading the message.
/// </summary>
public sealed class TextBackendUnavailableException : NotSupportedException
{
    public TextBackendUnavailableException()
        : base("Text editing needs a text backend; set EngineOptions.Text.") { }

    public TextBackendUnavailableException(string message)
        : base(message) { }
}
