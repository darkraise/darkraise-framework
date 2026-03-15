namespace Darkraise.Automation;

public class AutomationException : Exception
{
    public AutomationException()
        : base("Automation exception") { }

    public AutomationException(string message)
        : base(message) { }

    public AutomationException(string message, Exception innerException)
        : base(message, innerException) { }
}
