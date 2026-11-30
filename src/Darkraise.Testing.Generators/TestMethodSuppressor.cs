using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Testing.Generators;

// A test method is an instance method because the registry constructs its class per case, so CA1822 does not apply;
// xUnit's analyzers suppress the rule on their test methods for the same reason.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TestMethodSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor MemberCanBeStatic = new(
        "DRTESTSPR1822",
        "CA1822",
        "A test method is an instance method: the registry creates its class for each case"
    );

    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } =
        ImmutableArray.Create(MemberCanBeStatic);

    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        if (context.Compilation.GetTypeByMetadataName("Darkraise.Testing.FactAttribute") is not { } fact)
            return;
        foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
        {
            if (diagnostic.Location.SourceTree is not { } tree)
                continue;
            SyntaxNode node = tree.GetRoot(context.CancellationToken).FindNode(diagnostic.Location.SourceSpan);
            if (node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not { } declaration)
                continue;
            SemanticModel model = context.GetSemanticModel(tree);
            if (
                model.GetDeclaredSymbol(declaration, context.CancellationToken) is { } method
                && method.GetAttributes().Any(attribute => DerivesFrom(attribute.AttributeClass, fact))
            )
                context.ReportSuppression(Suppression.Create(MemberCanBeStatic, diagnostic));
        }
    }

    private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;
        }
        return false;
    }
}
