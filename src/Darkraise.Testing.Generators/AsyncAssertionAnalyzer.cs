using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Darkraise.Testing.Generators;

/// <summary>Detects test failures that would escape the runner because an asynchronous check is discarded.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncAssertionAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Discarded = new(
        "DRTEST015",
        "Discarded asynchronous assertion",
        "Await or return the result of '{0}' so the runner observes failures",
        "Darkraise.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    private static readonly DiagnosticDescriptor AsyncVoid = new(
        "DRTEST016",
        "Asynchronous callback passed to a synchronous check",
        "'{0}' cannot await an async void callback. Use an asynchronous check or await the work before the assertion.",
        "Darkraise.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Discarded, AsyncVoid);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var assert = start.Compilation.GetTypeByMetadataName("Darkraise.Testing.Assert");
            if (assert is null)
                return;
            var record = start.Compilation.GetTypeByMetadataName("Darkraise.Testing.Record");
            var property = start.Compilation.GetTypeByMetadataName("Darkraise.Testing.PropertyCheck");
            bool Framework(IMethodSymbol method) =>
                SymbolEqualityComparer.Default.Equals(method.ContainingType, assert)
                || SymbolEqualityComparer.Default.Equals(method.ContainingType, record)
                || SymbolEqualityComparer.Default.Equals(method.ContainingType, property);

            // Reject unrelated syntax before asking Roslyn to bind a call in a large suite.
            start.RegisterSyntaxNodeAction(
                analysis =>
                {
                    var call = (InvocationExpressionSyntax)analysis.Node;
                    SimpleNameSyntax? name = call.Expression switch
                    {
                        MemberAccessExpressionSyntax member => member.Name,
                        SimpleNameSyntax simple => simple,
                        _ => null,
                    };
                    if (
                        name?.Identifier.ValueText
                        is not (
                            "ThrowsAsync"
                            or "ThrowsAnyAsync"
                            or "ExceptionAsync"
                            or "AllAsync"
                            or "CollectionAsync"
                            or "MultipleAsync"
                        )
                    )
                        return;
                    if (
                        analysis.SemanticModel.GetOperation(call, analysis.CancellationToken) is IInvocationOperation invocation
                        && Framework(invocation.TargetMethod)
                        && IsDiscarded(invocation)
                    )
                        analysis.ReportDiagnostic(Diagnostic.Create(Discarded, call.GetLocation(), invocation.TargetMethod.Name));
                },
                SyntaxKind.InvocationExpression
            );

            start.RegisterSyntaxNodeAction(
                analysis =>
                {
                    var lambda = (AnonymousFunctionExpressionSyntax)analysis.Node;
                    if (
                        lambda.AsyncKeyword.IsKind(SyntaxKind.None)
                        || analysis.SemanticModel.GetOperation(lambda, analysis.CancellationToken)
                            is not IAnonymousFunctionOperation { Symbol.ReturnsVoid: true } function
                    )
                        return;
                    // Expanded params arguments introduce implicit array operations.
                    IOperation? parent = function.Parent;
                    while (
                        parent
                            is IDelegateCreationOperation
                                or IConversionOperation
                                or IArrayInitializerOperation
                                or IArrayCreationOperation
                        || parent?.Syntax is CollectionExpressionSyntax
                    )
                        parent = parent.Parent;
                    // Delegates passed as data (e.g. Assert.Equal<Action>) aren't inspectors.
                    if (
                        parent is not IArgumentOperation { Parameter: { } parameter, Parent: IInvocationOperation consumer }
                        || !Framework(consumer.TargetMethod)
                    )
                        return;
                    ITypeSymbol type = parameter.OriginalDefinition.Type;
                    if (type is IArrayTypeSymbol array)
                        type = array.ElementType;
                    if (type is INamedTypeSymbol { DelegateInvokeMethod.ReturnsVoid: true })
                        analysis.ReportDiagnostic(Diagnostic.Create(AsyncVoid, lambda.GetLocation(), consumer.TargetMethod.Name));
                },
                SyntaxKind.SimpleLambdaExpression,
                SyntaxKind.ParenthesizedLambdaExpression,
                SyntaxKind.AnonymousMethodExpression
            );
        });
    }

    private static bool IsDiscarded(IInvocationOperation invocation)
    {
        IOperation result = invocation;
        while (
            result.Parent is IInvocationOperation { TargetMethod.Name: "ConfigureAwait" or "AsTask" } wrapper
            && wrapper.Instance == result
        )
            result = wrapper;
        return result.Parent is IExpressionStatementOperation or ISimpleAssignmentOperation { Target: IDiscardOperation };
    }
}
