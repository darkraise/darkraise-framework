using System.Text;

namespace Darkraise.Tests.Dlender;

/// <summary>The error output of a command that makes several things: does something when one of them is done.</summary>
internal sealed class OnLine(Action act) : StringWriter
{
    public override Encoding Encoding => Encoding.UTF8;

    public override void WriteLine(string? value) => act();
}
