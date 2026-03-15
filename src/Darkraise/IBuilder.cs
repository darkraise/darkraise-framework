namespace Darkraise;

/// <summary>
/// Builder pattern interface for constructing objects of type T.
/// </summary>
public interface IBuilder<T>
    where T : class
{
    T Build();
}
