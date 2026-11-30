namespace Darkraise.Testing;

/// <summary>A theory's rows, read from a static member.</summary>
/// <param name="memberName">The member's name.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class MemberDataAttribute(string memberName) : Attribute
{
    /// <summary>The member's name.</summary>
    public string MemberName { get; } = memberName;

    /// <summary>The type that declares the member; null means the test class.</summary>
    public Type? MemberType { get; set; }
}
