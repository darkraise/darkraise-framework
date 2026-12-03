using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Data.Metadata;

/// <summary>
/// The value a binder refused, kept beside its exception rather than in it, so that only a message built under
/// sensitive data logging quotes it and nothing that prints the exception does.
/// </summary>
[Experimental("DRDATA001")]
internal static class RefusedValues
{
    private static readonly ConditionalWeakTable<Exception, string> Values = new();

    public static TException Attach<TException>(TException exception, string valueText)
        where TException : Exception
    {
        Values.AddOrUpdate(exception, valueText);
        return exception;
    }

    public static bool TryGet(Exception exception, [NotNullWhen(true)] out string? valueText) =>
        Values.TryGetValue(exception, out valueText);
}
