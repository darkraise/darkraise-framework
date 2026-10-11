using System.Collections.Immutable;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Testing;

/// <summary>The font catalog that goes with <see cref="FakeTextBackend"/>: every family resolves to itself.</summary>
public sealed class FakeFontCatalog : IFontCatalog
{
    public const string Family = "Fake Sans";

    public static FakeFontCatalog Instance { get; } = new();

    public FontResolution Resolve(string family, FontWeight weight, FontStyle style)
    {
        ArgumentNullException.ThrowIfNull(family);
        return new FontResolution(family, IsSubstitute: false);
    }

    public Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(ImmutableArray.Create(new FontFamilyInfo(Family)));
}
