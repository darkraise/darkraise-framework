using System.Collections.Immutable;
using System.Composition;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace Darkraise.Testing.CodeFixes;

/// <summary>Awaits discarded assertions and promotes synchronous void facts to async Task tests.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AwaitAssertionFix)), Shared]
public sealed class AwaitAssertionFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("DRTEST015");

    /// <inheritdoc/>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root?.FindNode(context.Span, getInnermostNodeForTie: true) is not InvocationExpressionSyntax call)
            return;

        // Only change a statement directly owned by the test or an existing async method.
        // In particular, never change a void helper's public contract or cross a nested lambda.
        while (
            call.Parent
                is MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: "ConfigureAwait" or "AsTask",
                    Parent: InvocationExpressionSyntax wrapper
                }
        )
            call = wrapper;
        ExpressionSyntax expression = call;
        if (call.Parent is AssignmentExpressionSyntax assignment && assignment.Right == call)
            expression = assignment;
        var method = expression.Parent switch
        {
            ExpressionStatementSyntax { Parent: BlockSyntax { Parent: MethodDeclarationSyntax owner } } => owner,
            ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax owner } => owner,
            _ => null,
        };
        if (method is null)
            return;
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (model?.GetDeclaredSymbol(method, context.CancellationToken) is not IMethodSymbol symbol)
            return;
        if (!symbol.IsAsync && (!symbol.ReturnsVoid || symbol.IsOverride || !IsTest(symbol, model.Compilation)))
            return;

        var awaited = SyntaxFactory.AwaitExpression(call.WithoutLeadingTrivia()).WithTriviaFrom(expression);
        var updated = method.ReplaceNode(expression, awaited);
        if (!symbol.IsAsync)
        {
            updated = updated
                .AddModifiers(SyntaxFactory.Token(SyntaxKind.AsyncKeyword))
                .WithReturnType(
                    SyntaxFactory.ParseTypeName("global::System.Threading.Tasks.Task").WithTriviaFrom(method.ReturnType)
                );
        }
        var replacement = updated.WithAdditionalAnnotations(Formatter.Annotation);
        context.RegisterCodeFix(
            CodeAction.Create(
                "Await the asynchronous assertion",
                _ => Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(method, replacement))),
                nameof(AwaitAssertionFix)
            ),
            context.Diagnostics
        );
    }

    private static bool IsTest(IMethodSymbol method, Compilation compilation)
    {
        var fact = compilation.GetTypeByMetadataName("Darkraise.Testing.FactAttribute");
        foreach (var attribute in method.GetAttributes())
        {
            for (var type = attribute.AttributeClass; type is not null; type = type.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(type, fact))
                    return true;
            }
        }
        return false;
    }
}
