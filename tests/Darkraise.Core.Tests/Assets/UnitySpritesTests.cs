using Darkraise.Assets;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Tests.Assets;

public sealed class UnitySpritesTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private UnitySpriteSheet? Read(string importerBody, int width = 64, int height = 32, string name = "sheet.png")
    {
        _folder.WriteText(name + ".meta", "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n" + importerBody);
        return UnitySprites.Read(_folder.PathOf(name), width, height);
    }

    private static string Importer(int spriteMode, string sprites, string extra = "", int textureType = 8) =>
        "TextureImporter:\n"
        + "  serializedVersion: 13\n"
        + "  mipmaps:\n"
        + "    mipMapMode: 0\n"
        + $"  spriteMode: {spriteMode}\n"
        + "  alignment: 0\n"
        + "  spritePivot: {x: 0.5, y: 0.5}\n"
        + "  spriteBorder: {x: 0, y: 0, z: 0, w: 0}\n"
        + extra
        + $"  textureType: {textureType}\n"
        + "  platformSettings:\n"
        + "  - serializedVersion: 4\n"
        + "    buildTarget: DefaultTexturePlatform\n"
        + "  spriteSheet:\n"
        + "    serializedVersion: 2\n"
        + sprites
        + "    outline: []\n"
        + "    physicsShape: []\n"
        + "    nameFileIdTable:\n"
        + "      a: 1\n"
        + "  userData: \n";

    private static string Sprite(
        string name,
        int x,
        int y,
        int width,
        int height,
        int alignment = 0,
        string pivot = "{x: 0.5, y: 0.5}",
        string border = "{x: 0, y: 0, z: 0, w: 0}",
        string outline = "      outline: []\n"
    ) =>
        "    - serializedVersion: 2\n"
        + $"      name: {name}\n"
        + "      rect:\n"
        + "        serializedVersion: 2\n"
        + $"        x: {x}\n"
        + $"        y: {y}\n"
        + $"        width: {width}\n"
        + $"        height: {height}\n"
        + $"      alignment: {alignment}\n"
        + $"      pivot: {pivot}\n"
        + $"      border: {border}\n"
        + "      customData: \n"
        + outline
        + "      physicsShape: []\n"
        + "      bones: []\n"
        + "      spriteID: c800d916cdb5c6740800000000000000\n"
        + "      internalID: 5146589476266246284\n";

    private static string Sprites(params string[] sprites) => "    sprites:\n" + string.Concat(sprites);

    [Fact]
    public void A_multiple_sheet_lists_its_sprites_with_top_down_rectangles_in_file_order()
    {
        UnitySpriteSheet sheet = Read(Importer(2, Sprites(Sprite("hero_0", 0, 16, 16, 16), Sprite("hero_1", 16, 0, 32, 8))))!;

        Assert.Equal(UnitySpriteMode.Multiple, sheet.Mode);
        Assert.Null(sheet.Error);
        Assert.Equal(["hero_0", "hero_1"], sheet.Sprites.Select(s => s.Name));
        Assert.Equal(new RectI(0, 0, 16, 16), sheet.Sprites[0].Bounds);
        Assert.Equal(new RectI(16, 24, 32, 8), sheet.Sprites[1].Bounds);
    }

    [Theory]
    [InlineData(0, 0.5, 0.5)]
    [InlineData(1, 0.0, 0.0)]
    [InlineData(2, 0.5, 0.0)]
    [InlineData(3, 1.0, 0.0)]
    [InlineData(4, 0.0, 0.5)]
    [InlineData(5, 1.0, 0.5)]
    [InlineData(6, 0.0, 1.0)]
    [InlineData(7, 0.5, 1.0)]
    [InlineData(8, 1.0, 1.0)]
    public void A_preset_alignment_sets_the_pivot_and_the_stored_pivot_is_ignored(int alignment, double x, double y)
    {
        UnitySpriteSheet sheet = Read(Importer(2, Sprites(Sprite("a", 0, 0, 8, 8, alignment, pivot: "{x: 0.2, y: 0.9}"))))!;

        Assert.Equal(new PointD(x, y), sheet.Sprites[0].Pivot);
    }

    [Fact]
    public void A_custom_alignment_uses_the_stored_pivot_measured_from_the_top()
    {
        UnitySpriteSheet sheet = Read(Importer(2, Sprites(Sprite("a", 0, 0, 8, 8, 9, pivot: "{x: 0.25, y: 0.75}"))))!;

        Assert.Equal(new PointD(0.25, 0.25), sheet.Sprites[0].Pivot);
    }

    [Fact]
    public void The_border_maps_x_y_z_w_to_left_bottom_right_top()
    {
        UnitySpriteSheet sheet = Read(Importer(2, Sprites(Sprite("a", 0, 0, 32, 32, border: "{x: 1, y: 2.5, z: 3, w: 4}"))))!;

        Assert.Equal(new SpriteBorder(1, 4, 3, 2.5), sheet.Sprites[0].Border);
    }

    [Fact]
    public void Quoted_names_are_unescaped()
    {
        UnitySpriteSheet sheet = Read(
            Importer(2, Sprites(Sprite("'it''s: here'", 0, 0, 8, 8), Sprite("\"say \\\"hi\\\" \\u00e9\"", 8, 0, 8, 8)))
        )!;

        Assert.Equal(["it's: here", "say \"hi\" é"], sheet.Sprites.Select(s => s.Name));
    }

    // \u escapes are UTF-16 code units, so a pair of them is one character; an 8-digit \U escape that is no Unicode
    // scalar (a surrogate, or FFFFFFFF, which parses as -1) stays as written (unity-meta crash-66189896b3c2).
    [Fact]
    public void Surrogate_and_out_of_range_escapes_never_throw()
    {
        UnitySpriteSheet sheet = Read(
            Importer(
                2,
                Sprites(
                    Sprite("\"\\uD83D\\uDE00\"", 0, 0, 8, 8),
                    Sprite("\"\\U0001F600\"", 8, 0, 8, 8),
                    Sprite("\"a\\UFFFFFFFFb\"", 16, 0, 8, 8),
                    Sprite("\"c\\U0000D800d\"", 24, 0, 8, 8)
                )
            )
        )!;

        Assert.Equal(["\U0001F600", "\U0001F600", "a\\UFFFFFFFFb", "c\\U0000D800d"], sheet.Sprites.Select(s => s.Name));
    }

    [Fact]
    public void Nested_outline_lists_do_not_end_or_confuse_a_sprite()
    {
        const string outline =
            "      outline:\n" + "      - - {x: -4, y: 4}\n" + "        - {x: 4, y: 4}\n" + "      - - {x: 0, y: 0}\n";
        UnitySpriteSheet sheet = Read(
            Importer(
                2,
                Sprites(Sprite("a", 0, 0, 8, 8, outline: outline, border: "{x: 1, y: 1, z: 1, w: 1}"), Sprite("b", 8, 0, 8, 8))
            )
        )!;

        Assert.Equal(["a", "b"], sheet.Sprites.Select(s => s.Name));
        Assert.Equal(new SpriteBorder(1, 1, 1, 1), sheet.Sprites[0].Border);
    }

    [Fact]
    public void A_sprite_reaching_outside_the_texture_is_clipped_and_one_wholly_outside_is_dropped_and_counted()
    {
        UnitySpriteSheet sheet = Read(
            Importer(2, Sprites(Sprite("partly", 56, 24, 16, 16), Sprite("outside", 100, 0, 8, 8), Sprite("kept", 0, 0, 8, 8)))
        )!;

        Assert.Equal(["partly", "kept"], sheet.Sprites.Select(s => s.Name));
        Assert.Equal(new RectI(56, 0, 8, 8), sheet.Sprites[0].Bounds);
        Assert.Equal(1, sheet.DroppedCount);
    }

    [Fact]
    public void Fractional_rectangles_are_rounded_to_pixels()
    {
        UnitySpriteSheet sheet = Read(Importer(2, Sprites(Sprite("a", 0, 0, 8, 8).Replace("x: 0\n", "x: 0.4\n"))))!;

        Assert.Equal(new RectI(0, 24, 8, 8), sheet.Sprites[0].Bounds);
    }

    [Fact]
    public void A_single_sprite_covers_the_texture_with_the_importer_pivot_and_border()
    {
        string extra = "";
        string body = Importer(1, "    sprites: []\n", extra)
            .Replace("  alignment: 0\n", "  alignment: 9\n")
            .Replace("  spritePivot: {x: 0.5, y: 0.5}\n", "  spritePivot: {x: 0.5, y: 0}\n")
            .Replace("  spriteBorder: {x: 0, y: 0, z: 0, w: 0}\n", "  spriteBorder: {x: 10, y: 12, z: 10, w: 8}\n");

        UnitySpriteSheet sheet = Read(body, name: "panel.png")!;

        Assert.Equal(UnitySpriteMode.Single, sheet.Mode);
        UnitySprite sprite = Assert.Single(sheet.Sprites);
        Assert.Equal("panel", sprite.Name);
        Assert.Equal(new RectI(0, 0, 64, 32), sprite.Bounds);
        Assert.Equal(new PointD(0.5, 1), sprite.Pivot);
        Assert.Equal(new SpriteBorder(10, 8, 10, 12), sprite.Border);
    }

    [Fact]
    public void A_polygon_sprite_reads_as_single()
    {
        UnitySpriteSheet sheet = Read(Importer(3, "    sprites: []\n"))!;

        Assert.Equal(UnitySpriteMode.Single, sheet.Mode);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 8)]
    public void A_texture_that_is_not_a_sprite_has_no_sheet(int spriteMode, int textureType)
    {
        Assert.Null(Read(Importer(spriteMode, Sprites(Sprite("a", 0, 0, 8, 8)), textureType: textureType)));
    }

    [Fact]
    public void A_texture_without_a_meta_or_with_another_importer_has_no_sheet()
    {
        Assert.Null(UnitySprites.Read(_folder.PathOf("missing.png"), 8, 8));
        Assert.Null(Read("ModelImporter:\n  serializedVersion: 22\n"));
    }

    [Fact]
    public void A_multiple_sheet_with_no_sprites_is_empty()
    {
        UnitySpriteSheet sheet = Read(Importer(2, "    sprites: []\n"))!;

        Assert.Equal(UnitySpriteMode.Multiple, sheet.Mode);
        Assert.Empty(sheet.Sprites);
        Assert.Null(sheet.Error);
    }

    [Fact]
    public void A_sprite_without_a_readable_rectangle_makes_the_sheet_unreadable()
    {
        UnitySpriteSheet sheet = Read(
            Importer(2, Sprites(Sprite("a", 0, 0, 8, 8).Replace("        width: 8\n", "        width: wide\n")))
        )!;

        Assert.NotNull(sheet.Error);
        Assert.Empty(sheet.Sprites);
    }

    [Fact]
    public void An_older_sprite_entry_without_a_serialized_version_reads()
    {
        string old = Sprite("old", 0, 0, 8, 8).Replace("    - serializedVersion: 2\n      name: old\n", "    - name: old\n");

        UnitySpriteSheet sheet = Read(Importer(2, Sprites(old, Sprite("next", 8, 0, 8, 8))))!;

        Assert.Equal(["old", "next"], sheet.Sprites.Select(s => s.Name));
    }

    [Fact]
    public void Windows_line_endings_read()
    {
        string body = Importer(2, Sprites(Sprite("a", 0, 0, 8, 8))).Replace("\n", "\r\n");

        Assert.Equal("a", Assert.Single(Read(body)!.Sprites).Name);
    }
}
