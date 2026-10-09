using System.Collections.Immutable;

namespace Darkraise.Imaging.Text;

/// <summary>One installed font family.</summary>
public readonly record struct FontFamilyInfo(string Name);

/// <summary>The family a request resolved to and whether it is a stand-in for the one asked for.</summary>
public readonly record struct FontResolution(string ResolvedFamily, bool IsSubstitute);

/// <summary>The fonts text can be set in, set on <see cref="EngineOptions.Fonts"/>.</summary>
public interface IFontCatalog
{
    /// <summary>The installed family that would draw the request.</summary>
    FontResolution Resolve(string family, FontWeight weight, FontStyle style);

    /// <summary>Every installed font family.</summary>
    Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken);
}
