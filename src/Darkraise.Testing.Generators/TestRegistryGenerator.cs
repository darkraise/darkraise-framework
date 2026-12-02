using System.Linq;
using Darkraise.Testing.Generators.Emit;
using Darkraise.Testing.Generators.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Testing.Generators;

/// <summary>
/// Turns the methods that carry <c>Darkraise.Testing.FactAttribute</c> or an attribute derived from it into
/// <c>DarkraiseTestRegistry.Build()</c> and, for an application without an entry point, a <c>Main</c> that runs them:
/// on <c>Darkraise.Testing.Platform</c> when the application references it, else on <c>TestHost</c>.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class TestRegistryGenerator : IIncrementalGenerator
{
    /// <summary>Registers the generator's pipeline.</summary>
    /// <param name="context">The context the pipeline is registered on.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValueProvider<EquatableArray<TestClassModel>> classes = context
            .SyntaxProvider.CreateSyntaxProvider(static (node, _) => ModelBuilder.MayHoldTests(node), ModelBuilder.Build)
            .Collect()
            .Select(static (models, _) => ModelBuilder.Merge(models));

        IncrementalValueProvider<EquatableArray<CollectionDefinitionModel>> definitions = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => ModelBuilder.MayDefineCollection(node),
                ModelBuilder.BuildDefinition
            )
            .Collect()
            .Select(static (models, _) => ModelBuilder.MergeDefinitions(models));

        IncrementalValueProvider<bool> needsMain = context.CompilationProvider.Select(
            static (compilation, cancellationToken) =>
                compilation.Options.OutputKind is OutputKind.ConsoleApplication or OutputKind.WindowsApplication
                && compilation.GetEntryPoint(cancellationToken) is null
        );

        IncrementalValueProvider<bool> platform = context.CompilationProvider.Select(
            static (compilation, _) => compilation.ReferencedAssemblyNames.Any(name => name.Name == PlatformTypeModel.Adapter)
        );

        IncrementalValueProvider<EquatableArray<PlatformTypeModel>> platformTypes = context
            .SyntaxProvider.CreateSyntaxProvider(static (node, _) => PlatformTypeModel.MayBe(node), PlatformTypeModel.Build)
            .Collect()
            .Select(static (models, _) => new EquatableArray<PlatformTypeModel>([.. models.OfType<PlatformTypeModel>()]));

        context.RegisterSourceOutput(
            classes.Combine(definitions).Combine(needsMain.Combine(platform).Combine(platformTypes)),
            static (output, input) =>
                Emit(
                    output,
                    input.Left.Left,
                    input.Left.Right,
                    input.Right.Left.Left,
                    input.Right.Left.Right ? input.Right.Right : null
                )
        );
    }

    private static void Emit(
        SourceProductionContext output,
        EquatableArray<TestClassModel> classes,
        EquatableArray<CollectionDefinitionModel> definitions,
        bool needsMain,
        EquatableArray<PlatformTypeModel>? platformTypes
    )
    {
        if (classes.Count == 0)
            return;
        // A base class's problem is found once per concrete class that inherits it.
        foreach (DiagnosticModel diagnostic in classes.SelectMany(model => model.Diagnostics).Distinct())
            output.ReportDiagnostic(diagnostic.ToDiagnostic());
        foreach (TestClassModel model in classes)
        {
            if (model.Methods.Count == 0)
                continue;
            bool runsAlone = definitions.Any(definition =>
                definition.DisableParallelization && definition.Name == model.Collection
            );
            output.AddSource(Names.ClassHint(model.FullName), ClassEmitter.Emit(model, runsAlone));
        }
        output.AddSource(RegistryEmitter.RegistryHint, RegistryEmitter.EmitRegistry(classes));
        if (platformTypes is not { } platform)
        {
            if (needsMain)
                output.AddSource(RegistryEmitter.ProgramHint, RegistryEmitter.EmitProgram());
            return;
        }
        if (platform.Select(model => model.EntryPoint).FirstOrDefault(model => model is not null) is { } entryPoint)
        {
            output.ReportDiagnostic(entryPoint.ToDiagnostic());
            return;
        }
        if (needsMain)
            output.AddSource(
                RegistryEmitter.ProgramHint,
                RegistryEmitter.EmitPlatformProgram(
                    platform.Select(model => model.Extensions).FirstOrDefault(name => name is not null)
                )
            );
    }
}
