using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Testing.Generators.Model;

// One of the two types the platform's MSBuild targets write into the project: its extension registration, named by
// Extensions, or its own entry point, located by EntryPoint.
internal sealed record PlatformTypeModel(string? Extensions, DiagnosticModel? EntryPoint)
{
    public const string Adapter = "Darkraise.Testing.Platform";
    private const string ExtensionsType = "SelfRegisteredExtensions";
    private const string ExtensionsMethod = "AddSelfRegisteredExtensions";
    private const string EntryPointType = "MicrosoftTestingPlatformEntryPoint";

    public static bool MayBe(SyntaxNode node) =>
        node is TypeDeclarationSyntax { Identifier.ValueText: ExtensionsType or EntryPointType };

    public static PlatformTypeModel? Build(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        TypeDeclarationSyntax declaration = (TypeDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type)
            return null;
        if (type.Name == EntryPointType)
            return new PlatformTypeModel(
                null,
                DiagnosticModel.Create(Diagnostics.PlatformEntryPoint, declaration.Identifier.GetLocation())
            );
        bool registers = type.GetMembers(ExtensionsMethod).Any(member => member is IMethodSymbol { IsStatic: true });
        return registers
            ? new PlatformTypeModel(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + ExtensionsMethod, null)
            : null;
    }
}
