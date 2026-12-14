using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Darkraise.Testing.Generators;

internal static class Diagnostics
{
    private const string Category = "Darkraise.Testing";

    public static readonly DiagnosticDescriptor GenericMethod = new(
        "DRTEST001",
        "Generic test method",
        "Test method '{0}' is generic, so the registry cannot choose its type arguments",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor GenericClass = new(
        "DRTEST002",
        "Open generic test class",
        "Test class '{0}' is generic and not abstract, so the registry cannot choose its type arguments",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor Parameter = new(
        "DRTEST003",
        "Parameter the registry cannot pass",
        "Test method '{0}' has the parameter '{1}', which is params, ref, out, in, a pointer or a ref struct",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor AsyncVoid = new(
        "DRTEST004",
        "Async void test method",
        "Test method '{0}' is async void; return Task or ValueTask instead",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor Unreachable = new(
        "DRTEST005",
        "Test the registry cannot reach",
        "Test {0} '{1}' is private or protected; the registry reaches only public and internal declarations",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor Constructor = new(
        "DRTEST006",
        "Test class the registry cannot construct",
        "Test class '{0}' cannot be constructed: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateName = new(
        "DRTEST007",
        "Two test methods with one name",
        "Test class '{0}' has more than one test method named '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NoData = new(
        "DRTEST008",
        "Theory without data",
        "Theory '{0}' has no InlineData or MemberData attribute",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InlineRow = new(
        "DRTEST009",
        "InlineData row that does not fit",
        "An InlineData row of '{0}' does not fit its parameters: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MemberData = new(
        "DRTEST010",
        "MemberData member the registry cannot read",
        "MemberData '{0}' of '{1}' cannot be read: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReturnType = new(
        "DRTEST011",
        "Unsupported test return type",
        "Test method '{0}' returns '{1}'; a test returns void, Task or ValueTask",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor FactParameters = new(
        "DRTEST012",
        "Fact with parameters",
        "Fact '{0}' has parameters; a method that takes data is a Theory",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor StructTest = new(
        "DRTEST013",
        "Test method in a struct",
        "Test method '{0}' is declared in a struct; the registry runs the tests of classes only",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor PlatformEntryPoint = new(
        "DRTEST014",
        "Platform entry point present",
        "Set GenerateTestingPlatformEntryPoint to false: the platform's own entry point leaves no Main for the test registry",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidPolicy = new(
        "DRTEST017",
        "Invalid test execution policy",
        "Test '{0}' requires Retry >= 0, Repeat >= 1 and at most one accessible static Boolean SkipWhen or SkipUnless member",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly IReadOnlyList<DiagnosticDescriptor> All =
    [
        GenericMethod,
        GenericClass,
        Parameter,
        AsyncVoid,
        Unreachable,
        Constructor,
        DuplicateName,
        NoData,
        InlineRow,
        MemberData,
        ReturnType,
        FactParameters,
        StructTest,
        PlatformEntryPoint,
        InvalidPolicy,
    ];
}
