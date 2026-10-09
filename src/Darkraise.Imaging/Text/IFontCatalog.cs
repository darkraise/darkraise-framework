using System.Collections.Immutable;

namespace Darkraise.Imaging.Text;

public readonly record struct FontFamilyInfo(string Name);

public readonly record struct FontResolution(string ResolvedFamily, bool IsSubstitute);

/// <summary>The fonts text can be set in, set on <see cref="EngineOptions.Fonts"/>.</summary>
public interface IFontCatalog
{
    FontResolution Resolve(string family, FontWeight weight, FontStyle style);

    Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken);
}
