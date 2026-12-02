using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;
using static Darkraise.Data.Testing.Model.ScannerEntities;

namespace Darkraise.Data.Testing.Model;

/// <summary>Server-less checks of the member reads, run in both hosts as rows of server <c>local</c>.</summary>
public static class ScannerChecks
{
    // What PropertyScannerTests asserts under the JIT: name, shape, declaring type, the setter's declaring type, nullability.
    private static readonly (string Entity, string[] Lines)[] Expected =
    [
        (
            nameof(Shapes),
            [
                "Plain Settable Shapes setter Shapes NotNull",
                "PrivateSet Settable Shapes setter Shapes NotNull",
                "ProtectedSet Settable Shapes setter Shapes NotNull",
                "InitOnly Settable Shapes setter Shapes NotNull",
                "GetOnly GetOnlyAuto Shapes no setter NotNull",
                "Computed Computed Shapes no setter NotNull",
                "Ignored NotMapped Shapes setter Shapes NotNull",
            ]
        ),
        (
            nameof(Derived),
            [
                "Label Settable Derived setter Derived NotNull",
                "Id Settable KeyedBase`1 setter KeyedBase`1 NotNull",
                "Code Settable KeyedBase`1 setter KeyedBase`1 NotNull",
            ]
        ),
        (nameof(Over), ["Name Settable Over setter Base NotNull"]),
        (nameof(Hiding), ["Value Computed Hiding no setter NotNull"]),
        (
            nameof(Annotated),
            [
                "Required Settable Annotated setter Annotated NotNull",
                "Optional Settable Annotated setter Annotated Nullable",
                "Count Settable Annotated setter Annotated Nullable",
                "Oblivious Settable Annotated setter Annotated Unknown",
            ]
        ),
    ];

    public static Task Member_reads_match_the_jit(DatabaseServer server, CancellationToken cancellation)
    {
        NullabilityReader nullability = NullabilityReaders.Create();
        foreach ((string entity, string[] lines) in Expected)
            Check.Equal(string.Join("\n", lines), string.Join("\n", Scan(entity, nullability)), $"{entity}: the scanned members");
        return Task.CompletedTask;
    }

    private static IEnumerable<string> Scan(string entity, NullabilityReader nullability) =>
        PropertyScanner.Scan(EntityType(entity), nullability).Select(Describe);

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
    private static Type EntityType(string entity) =>
        entity switch
        {
            nameof(Shapes) => typeof(Shapes),
            nameof(Derived) => typeof(Derived),
            nameof(Over) => typeof(Over),
            nameof(Hiding) => typeof(Hiding),
            _ => typeof(Annotated),
        };

    private static string Describe(ScannedProperty property) =>
        $"{property.Name} {property.Shape} {property.DeclaringType.Name} "
        + (property.Setter is null ? "no setter" : $"setter {property.Setter.DeclaringType!.Name}")
        + $" {property.Nullability?.ToString() ?? "none"}";
}
