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
    private static readonly string[] AllowedGrants = ["Darkraise.Imaging.Testing", "Darkraise.Imaging.Tests"];

    // D-IM2: Windows system libraries only, never a third-party native library.
    private static readonly string[] AllowedNativeLibraries = ["dwrite", "kernel32", "ole32", "shlwapi"];

    // D-IM7
    [Fact]
    public void ReferencesOnlyDotNet()
    {
        var offenders = Imaging
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(name =>
                !(
                    name == "System"
                    || name.StartsWith("System.", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
                    || name == "netstandard"
                )
            );

        Assert.Empty(offenders);
    }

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
