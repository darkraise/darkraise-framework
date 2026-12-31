using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Pdf.Objects;

/// <summary>A value that the first thread to ask for it makes, and that the others wait for.</summary>
/// <remarks>
/// A failure is not kept, and concerns only the caller whose token or limit it comes from: the others try again.
/// </remarks>
internal sealed class SharedValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>
{
    private Lazy<T>? _value;

    internal T Get(Func<T> create, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Volatile.Read(ref _value) is { IsValueCreated: true } known ? known.Value : Make(create, cancellationToken);
    }

    private T Make(Func<T> create, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool isOwn = false;
            var made = new Lazy<T>(() =>
            {
                isOwn = true;
                return create();
            });
            Lazy<T> value = Interlocked.CompareExchange(ref _value, made, null) ?? made;
            try
            {
                return value.Value;
            }
            catch
            {
                Interlocked.CompareExchange(ref _value, null, value);
                if (isOwn)
                    throw;
            }
        }
    }
}
