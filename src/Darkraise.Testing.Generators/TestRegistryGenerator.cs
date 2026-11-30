using Darkraise.Testing.Generators.Emit;
using Darkraise.Testing.Generators.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Testing.Generators;

/// <summary>
/// Turns the methods that carry <c>Darkraise.Testing.FactAttribute</c> or an attribute derived from it into
/// <c>DarkraiseTestRegistry.Build()</c> and, for an application without an entry point, a <c>Main</c> that runs them.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class TestRegistryGenerator : IIncrementalGenerator
{
    /// <summary>Registers the generator's pipeline.</summary>
    /// <param name="context">The context the pipeline is registered on.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValueProvider<EquatableArray<TestClassModel>> classes = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax declaration && ModelBuilder.HasAttributedMethod(declaration),
                ModelBuilder.Build
            )
            .Collect()
            .Select(static (models, _) => ModelBuilder.Merge(models));

        IncrementalValueProvider<bool> needsMain = context.CompilationProvider.Select(
            static (compilation, cancellationToken) =>
                compilation.Options.OutputKind is OutputKind.ConsoleApplication or OutputKind.WindowsApplication
                && compilation.GetEntryPoint(cancellationToken) is null
        );

        context.RegisterSourceOutput(classes.Combine(needsMain), static (output, input) => Emit(output, input.Left, input.Right));
    }

    private static void Emit(SourceProductionContext output, EquatableArray<TestClassModel> classes, bool needsMain)
    {
        if (classes.Count == 0)
            return;
        foreach (TestClassModel model in classes)
        {
            if (model.Methods.Count > 0)
                output.AddSource(Names.ClassHint(model.FullName), ClassEmitter.Emit(model));
        }
        output.AddSource(RegistryEmitter.RegistryHint, RegistryEmitter.EmitRegistry(classes));
        if (needsMain)
            output.AddSource(RegistryEmitter.ProgramHint, RegistryEmitter.EmitProgram());
    }
}
