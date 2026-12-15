using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.TrueType;
using Xunit;
using static Darkraise.Tests.Fonts.GlyphBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Each limit lets a font through that just meets it and refuses the same font one past it, before memory is asked for what
/// the limit counts. The floods that only a limit stops are with the tables they are made of:
/// <c>TrueTypeOutlineTests.Repeated_components_are_capped</c>, <c>VariationTests.A_flood_of_variations_stops_at_the_work_limit</c>
/// and the <c>Calls_that_multiply_stop_at_the_work_limit</c> of both PostScript formats.
/// </summary>
public sealed class FontLimitsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A font, or a glyph of one, that needs this much of a limit, and the bytes it asks for at once when it gets it: the
    // buffer of what the limit counts, or the first one after it.
    private sealed record Row(Func<int, FontLimits> With, int Needed, byte[] Font, int? Glyph, long Asked);

    public static TheoryData<string> Names() =>
        [
            .. typeof(FontLimits)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(property => property.Name),
        ];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_font_one_past_a_limit_is_refused_before_memory_is_asked_for_it(string name)
    {
        Row row = Find(name);

        List<long> asked = Read(row, row.With(row.Needed), out Exception? met);
        Assert.Null(met);
        Assert.Contains(row.Asked, asked);

        asked = Read(row, row.With(row.Needed - 1), out Exception? passed);
        Assert.IsType<ImageLimitExceededException>(passed);
        Assert.All(asked, bytes => Assert.True(bytes < row.Asked, $"{bytes} bytes were asked for"));
    }

    // Each way in is cancelled at the first buffer it asks for.
    [Theory]
    [InlineData("Load")]
    [InlineData("ReadAsync")]
    [InlineData("ReadInfo")]
    [InlineData("GetOutline")]
    public async Task A_token_cancelled_on_the_way_stops_the_work(string member)
    {
        byte[] font = new SfntBuilder()
            .Glyphs(Repeated(20_000), Composite(0, Part(Offsets, 0, 0, 0), Part(Offsets, 0, 0, 0)))
            .Set("name", SfntBuilder.Names((3, 1, 0x0409, 1, SfntBuilder.Utf16("Family"))))
            .Build();
        FontInstance instance = FontFile.Load(font, cancellationToken: Token).Faces[0].DefaultInstance;
        using var source = new CancellationTokenSource();
        using IByteSource bytes = ByteSource.FromMemory(font);
        AllocationHook.Requested = _ => source.Cancel();
        try
        {
            Task Run() =>
                member switch
                {
                    "Load" => Task.FromResult(FontFile.Load(font, cancellationToken: source.Token)),
                    // A memory stream is read where it is called, so the hook of this thread sees it.
                    "ReadAsync" => FontFile.ReadAsync(new MemoryStream(font), cancellationToken: source.Token),
                    "ReadInfo" => Task.FromResult(FontFile.ReadInfo(bytes, new FontLoadOptions(), source.Token)),
                    _ => Task.FromResult(instance.GetOutline(1, new OutlineRecorder(), source.Token)),
                };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(Run);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    private static Row Find(string name)
    {
        SfntBuilder plain = new();
        switch (name)
        {
            case nameof(FontLimits.MaxFileBytes):
                byte[] file = plain.Build();
                return new(limit => new() { MaxFileBytes = limit }, file.Length, file, null, file.Length);
            case nameof(FontLimits.MaxDecompressedBytes):
                byte[] packed = new WoffBuilder { Font = plain.Set("GSUB", new byte[3_000]).Build() }.Build();
                int unpacked = (int)
                    FontFile.Load(packed, cancellationToken: Token).Faces[0].Sfnt.Tables.ToArray().Sum(t => t.Length);
                return new(limit => new() { MaxDecompressedBytes = limit }, unpacked, packed, null, unpacked);
            case nameof(FontLimits.MaxTables):
                return new(limit => new() { MaxTables = limit }, plain.Count, plain.Build(), null, Records(plain.Count));
            case nameof(FontLimits.MaxFaces):
                return new(limit => new() { MaxFaces = limit }, 3, plain.BuildCollection(3), null, Records(plain.Count));
            case nameof(FontLimits.MaxCompositeDepth):
                byte[][] chain =
                [
                    Repeated(5_000),
                    .. Enumerable.Range(0, 3).Select(below => Composite(0, Part(Offsets, below, 0, 0))),
                ];
                return new(limit => new() { MaxCompositeDepth = limit }, 3, plain.Glyphs(chain).Build(), 3, Points(5_000));
            case nameof(FontLimits.MaxSubroutineDepth):
                byte[] nested = new CffBuilder
                {
                    Glyphs = [CffBuilder.Code("0 hmoveto -107 callgsubr endchar")],
                    GlobalSubroutines = [CffBuilder.Code("-106 callgsubr return"), CffBuilder.Code("5 hlineto return")],
                }
                    .Wrap()
                    .Build();
                return new(limit => new() { MaxSubroutineDepth = limit }, 2, nested, 0, TwoPoints);
            case nameof(FontLimits.MaxPostScriptNesting):
                byte[] type1 = new Type1Builder
                {
                    Dictionary = "/Deep {{{}}} def",
                    Glyphs = [(".notdef", Type1Builder.Code("0 250 hsbw endchar"))],
                    Trailer = "",
                }.Build();
                int encrypted = type1.Length - (type1.AsSpan().IndexOf("eexec\n"u8) + 6);
                return new(limit => new() { MaxPostScriptNesting = limit }, 3, type1, null, encrypted);
            case nameof(FontLimits.MaxPointsPerGlyph):
                return new(
                    limit => new() { MaxPointsPerGlyph = limit },
                    9_000,
                    plain.Glyphs(Repeated(9_000)).Build(),
                    0,
                    Points(9_000)
                );
            case nameof(FontLimits.MaxGlyphWork):
                byte[] line = new Cff2Builder { Glyphs = [CffBuilder.Code("0 hmoveto 5 hlineto")] }
                    .Wrap()
                    .Build();
                return new(limit => new() { MaxGlyphWork = limit }, 4, line, 0, TwoPoints);
            default:
                throw new ArgumentException($"No font is held to {name}.", nameof(name));
        }

        static long Records(int tables) => tables * (long)Unsafe.SizeOf<TableRecord>();

        static long Points(int count) => count * (long)Unsafe.SizeOf<TrueTypePoint>();
    }

    // What a PostScript outline asks for at its second point.
    private const long TwoPoints = 4 * sizeof(float);

    private static List<long> Read(Row row, FontLimits limits, out Exception? raised)
    {
        var asked = new List<long>();
        AllocationHook.Requested = asked.Add;
        try
        {
            raised = Record.Exception(() =>
            {
                FontFace face = FontFile.Load(row.Font, new FontLoadOptions { Limits = limits }, Token).Faces[0];
                if (row.Glyph is not { } glyph)
                {
                    return;
                }

                asked.Clear();
                face.DefaultInstance.GetOutline((ushort)glyph, new OutlineRecorder(), Token);
            });
            // The file's own copy comes first, whatever the font holds.
            return row.Asked == row.Font.Length || asked is not [var copy, ..] || copy != row.Font.Length ? asked : asked[1..];
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }
}
