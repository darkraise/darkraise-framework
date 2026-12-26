#pragma warning disable CA1819, CA1822 // Each member breaks a rule on purpose.

namespace Darkraise.Win32UI.Tests.Remote.Surface;

// What the rules of the public face have to find in the Windows half: one fault for each of S1, S2, S4 and S10.
public class SerialBroken
{
    public byte[] Received => [];

    public Task OpenAsync() => Task.CompletedTask;

    public void Ask(Func<string, CancellationToken, ValueTask<bool>> confirm) => ArgumentNullException.ThrowIfNull(confirm);
}
