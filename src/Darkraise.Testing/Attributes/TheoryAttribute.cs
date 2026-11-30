namespace Darkraise.Testing;

/// <summary>Marks a method as a test run once per row of its data attributes.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class TheoryAttribute : FactAttribute;
