using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// The rules that keep Darkraise.Imaging a framework assembly rather than a piece of darkfoto.
public sealed class ImagingAssemblyTests
{
    private static readonly Assembly Imaging = typeof(ImagingException).Assembly;

    // D-IM11: internals reach the imaging test projects and nothing else.
    private static readonly string[] AllowedGrants =
    [
        "Darkraise.Imaging.Testing",
        "Darkraise.Tests",
        "Darkraise.Win32UI",
        "Darkraise.Win32UI.Tests",
    ];

    // D-IM2: Windows system libraries only, never a third-party native library.
    private static readonly string[] AllowedNativeLibraries = ["dwrite", "ole32", "shlwapi"];

    // D-IM7
    [Fact]
    public void ReferencesOnlyDotNet()
    {
        var names = Imaging.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();

        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.True(IsInSharedFramework(name), $"{name} is not in the shared framework"));
    }

    // The running shared framework's directory, not a name prefix: a NuGet package named System.* (System.Drawing.Common)
    // carries the same public key token as the framework's own assemblies, so neither prefix nor token tells them apart.
    private static bool IsInSharedFramework(string assemblyName) =>
        File.Exists(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), assemblyName + ".dll"));

    [Theory]
    [InlineData("System.Runtime", true)]
    [InlineData("netstandard", true)]
    [InlineData("System.Collections.Immutable", true)]
    [InlineData("System.Drawing.Common", false)]
    public void TheSharedFrameworkCheck_RefusesANuGetPackageNamedSystem(string name, bool expected) =>
        Assert.Equal(expected, IsInSharedFramework(name));

    [Fact]
    public void GrantsInternalsOnlyToTheAllowedAssemblies()
    {
        var grants = Imaging
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(AllowedGrants, grants);
    }

    [Fact]
    public void CallsOnlyWindowsSystemLibraries()
    {
        const BindingFlags all =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;
        var libraries = Imaging
            .GetTypes()
            .SelectMany(t => t.GetMethods(all))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .OfType<string>()
            .Select(v => Path.GetFileNameWithoutExtension(v).ToUpperInvariant())
            .Distinct();

        Assert.All(libraries, library => Assert.Contains(library, AllowedNativeLibraries.Select(l => l.ToUpperInvariant())));
    }

    [Fact]
    public void EveryRegisteredAssetIsPresent()
    {
        var assets = VerificationAssets.Locate();
        var result = assets.Register.CheckCompleteness(assets.Root);

        Assert.True(result.Ok, string.Join(Environment.NewLine, result.Problems));
    }

    [Fact]
    public void NoEngineInternalTakesTheApplicationNameAsAnOptionalArgument()
    {
        var types = new[] { typeof(ScratchFile), typeof(WorkerPool), typeof(StorageHygiene) };
        var parameters = types
            .SelectMany(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            .SelectMany(c => c.GetParameters())
            .Where(p => p.Name == "applicationName")
            .ToList();

        Assert.Equal(3, parameters.Count);
        Assert.DoesNotContain(parameters, p => p.IsOptional);
    }
}
