using System.Collections.Generic;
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

        classes = classes
            .Combine(definitions)
            .Select(
                static (input, _) =>
                    new EquatableArray<TestClassModel>([.. input.Left.Select(c => ModelBuilder.BindFixtures(c, input.Right))])
            );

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

        // Each class is its own output, and so are the registry's list, the diagnostics and the entry point: an edit
        // to one class leaves every file it does not change as it was.
        context.RegisterSourceOutput(
            classes.Combine(definitions).SelectMany(static (input, _) => Runnable(input.Left, input.Right)),
            static (output, runnable) =>
                output.AddSource(Names.ClassHint(runnable.Model.FullName), ClassEmitter.Emit(runnable.Model, runnable.RunsAlone))
        );

        context.RegisterSourceOutput(
            classes.Select(
                static (models, _) =>
                    models.Count == 0
                        ? (EquatableArray<string>?)null
                        : new EquatableArray<string>([
                            .. models.Where(model => model.Methods.Count > 0).Select(model => model.FullName),
                        ])
            ),
            static (output, registered) =>
            {
                if (registered is { } names)
                    output.AddSource(RegistryEmitter.RegistryHint, RegistryEmitter.EmitRegistry(names));
            }
        );

        // A base class's problem is found once per concrete class that inherits it.
        context.RegisterSourceOutput(
            classes.Select(
                static (models, _) =>
                    new EquatableArray<DiagnosticModel>([.. models.SelectMany(model => model.Diagnostics).Distinct()])
            ),
            static (output, diagnostics) =>
            {
                foreach (DiagnosticModel diagnostic in diagnostics)
                    output.ReportDiagnostic(diagnostic.ToDiagnostic());
            }
        );

        context.RegisterSourceOutput(
            classes.Select(static (models, _) => models.Count > 0).Combine(needsMain.Combine(platform).Combine(platformTypes)),
            static (output, input) =>
            {
                if (input.Left)
                    EmitProgram(output, input.Right.Left.Left, input.Right.Left.Right ? input.Right.Right : null);
            }
        );
    }

    private static IEnumerable<(TestClassModel Model, bool RunsAlone)> Runnable(
        EquatableArray<TestClassModel> classes,
        EquatableArray<CollectionDefinitionModel> definitions
    )
    {
        foreach (TestClassModel model in classes)
        {
            if (model.Methods.Count > 0)
                yield return (
                    model,
                    definitions.Any(definition => definition.DisableParallelization && definition.Name == model.Collection)
                );
        }
    }

    private static void EmitProgram(
        SourceProductionContext output,
        bool needsMain,
        EquatableArray<PlatformTypeModel>? platformTypes
    )
    {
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
