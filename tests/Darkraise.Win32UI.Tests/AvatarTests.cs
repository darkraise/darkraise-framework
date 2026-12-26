namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// T-3.5: Avatar image content. Geometry rides the same software-DC residency harness as
// ImageControlTests — RecordingDrawingContext hands GetBitmap a REAL retained bitmap through a
// standalone target so the paint path (clip + blit) can be asserted headlessly.
[Collection("ThemeManager")]
public class AvatarTests
{
    public AvatarTests() => ThemeManager.Initialize();

    // Solid 3-byte RGB PNG at the requested size; decodes to an ImageSource whose Width/Height drive fit.
    private static byte[] SolidPng(int w, int h)
    {
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = 120;
            rgb[i + 1] = 160;
            rgb[i + 2] = 200;
        }
        return PngEncoder.EncodeRgb(rgb, w, h);
    }

    // ── Precedence: Source > Initials > icon fallback ────────────────────────────────────────────

    [Fact]
    public void Precedence_SourceWinsOverInitials()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;
        var avatar = new Avatar
        {
            Source = source,
            Initials = "AB",
            Size = Avatar.AvatarSize.Md,
        };

        avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32));

        Assert.Single(ctx.Images);
        Assert.Empty(ctx.Texts);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Precedence_InitialsWinOverIconFallback_WhenSourceIsNull()
    {
        var avatar = new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Md };
        var ctx = new RecordingDrawingContext();

        avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32));

        var text = Assert.Single(ctx.Texts);
        Assert.Equal("AB", text.Text);
        Assert.Empty(ctx.Images);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void IconFallback_PaintsWhenSourceAndInitialsAreBothAbsent()
    {
        var avatar = new Avatar { Size = Avatar.AvatarSize.Md }; // Source null, Initials ""
        var ctx = new RecordingDrawingContext();

        avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32));

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Empty(ctx.Texts);
        Assert.Empty(ctx.Images);
    }

    // ── Icon fallback sizes: 12/16/20 for Sm/Md/Lg (status.md Avatar anatomy) ───────────────────

    [Fact]
    public void IconFallback_SizesScaleAtSpecRatios_12_16_20ForSmMdLg()
    {
        var area = new Rectangle(0, 0, 200, 200); // large enough that centering never clips the glyph

        var smCtx = new RecordingDrawingContext();
        new Avatar { Size = Avatar.AvatarSize.Sm }.PaintContentForTest(smCtx, area);
        float smWidth = Assert.Single(smCtx.Rects, r => r.Op == "StrokePath").W;

        var mdCtx = new RecordingDrawingContext();
        new Avatar { Size = Avatar.AvatarSize.Md }.PaintContentForTest(mdCtx, area);
        float mdWidth = Assert.Single(mdCtx.Rects, r => r.Op == "StrokePath").W;

        var lgCtx = new RecordingDrawingContext();
        new Avatar { Size = Avatar.AvatarSize.Lg }.PaintContentForTest(lgCtx, area);
        float lgWidth = Assert.Single(lgCtx.Rects, r => r.Op == "StrokePath").W;

        Assert.True(smWidth > 0f);
        // IconPainter.Stroke scales the glyph's raw path uniformly by size/24, so the painted bounding-box
        // width scales at exactly the same ratio as the requested sizes (12 : 16 : 20 == 1 : 4/3 : 5/3),
        // regardless of the User glyph's own raw geometry.
        Assert.Equal(4f / 3f, mdWidth / smWidth, 0.02);
        Assert.Equal(5f / 3f, lgWidth / smWidth, 0.02);
    }

    // ── Image path: cover-fit (Fill) + circular clip ────────────────────────────────────────────

    [Fact]
    public void Source_PaintsCoverFitImage_ClippedToRoundedRect_NotPlainClip()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!; // wide image -> Fill crops horizontally
        var avatar = new Avatar { Source = source, Size = Avatar.AvatarSize.Md };

        avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32));

        // THE NAMED TRAP: SetClipRoundedRect records into RoundedClips, NOT Clips.
        Assert.Empty(ctx.Clips);
        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(0f, clip.X, 0.01);
        Assert.Equal(0f, clip.Y, 0.01);
        Assert.Equal(32f, clip.W, 0.01);
        Assert.Equal(32f, clip.H, 0.01);
        Assert.True(clip.Radius > 0f); // circular, not a square clip

        var blit = Assert.Single(ctx.Images);
        Assert.Equal("DrawRetainedBitmap", blit.Op);
        // Fill (cover): dest fills the box exactly...
        Assert.Equal(0f, blit.DestX, 0.01);
        Assert.Equal(0f, blit.DestY, 0.01);
        Assert.Equal(32f, blit.DestW, 0.01);
        Assert.Equal(32f, blit.DestH, 0.01);
        // ...and src is cropped to the box's aspect ratio (16x8 image into a 32x32 box -> crop the wide
        // axis to 8, matching the narrow axis) rather than letterboxed.
        Assert.Equal(4f, blit.SrcX, 0.01);
        Assert.Equal(0f, blit.SrcY, 0.01);
        Assert.Equal(8f, blit.SrcW, 0.01);
        Assert.Equal(8f, blit.SrcH, 0.01);
        Assert.Equal(BitmapInterpolation.Linear, blit.Interpolation);
    }

    // ── GetBitmap throw guard: clip balance + fallthrough ───────────────────────────────────────

    [Fact]
    public void Source_GetBitmapThrows_NoExceptionEscapes_ClipBalanced_FallsThroughToInitials()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            // A 2x2 bitmap cannot take the 16x8 shadow upload: GetBitmap's full-surface CopyFromMemory
            // throws, exercising the paint guard exactly like ImageControlTests.Paint_GetBitmapThrows.
            RetainedBitmapFactory = (_, _) => manager.CreateRetainedBitmap(scope.RenderTarget, 2, 2),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;
        var avatar = new Avatar
        {
            Source = source,
            Initials = "AB",
            Size = Avatar.AvatarSize.Md,
        };

        var ex = Record.Exception(() => avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32)));

        Assert.Null(ex); // the throw was swallowed, never escaping into the paint handler
        Assert.Empty(ctx.Images); // no blit recorded — the image attempt was abandoned
        Assert.Single(ctx.RoundedClips); // the clip WAS pushed once for the attempt...
        var text = Assert.Single(ctx.Texts); // ...and Initials painted after it, proving it popped cleanly
        Assert.Equal("AB", text.Text);

        // Balance check: RecordingDrawingContext only filters DrawBoxShadow by the active clip stack, so a
        // shadow drawn well outside the tiny avatar box must still record — if the circular clip from the
        // failed image attempt had leaked past RestoreState, this would be silently dropped instead.
        ctx.DrawBoxShadow(1000, 1000, 10, 10, 4, default);
        Assert.Single(ctx.Shadows);
    }

    [Fact]
    public void Source_GetBitmapThrows_NoInitials_FallsThroughToIconFallback()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (_, _) => manager.CreateRetainedBitmap(scope.RenderTarget, 2, 2),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;
        var avatar = new Avatar { Source = source, Size = Avatar.AvatarSize.Md }; // no Initials

        var ex = Record.Exception(() => avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32)));

        Assert.Null(ex);
        Assert.Empty(ctx.Images);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    // ── ResolveFill/ResolveForeground untouched: Source must not change the disc's box style ───────

    [Fact]
    public void Source_DoesNotChangeComputeBoxStyle()
    {
        using var plain = new Avatar { Initials = "AB" };
        using var withSource = new Avatar { Initials = "AB", Source = ImageSource.FromBytes(SolidPng(4, 4)) };

        Assert.Equal(plain.CurrentBoxStyle.Background, withSource.CurrentBoxStyle.Background);
        Assert.Equal(plain.CurrentBoxStyle.BorderColor, withSource.CurrentBoxStyle.BorderColor);
        Assert.Equal(plain.CurrentBoxStyle.Radius, withSource.CurrentBoxStyle.Radius);
    }

    // ── Draml/Builder parity ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void ViewAvatar_ImageOverload_SetsSourceAndSize()
    {
        using var source = ImageSource.FromBytes(SolidPng(4, 4))!;
        var avatar = View.Avatar(source, Avatar.AvatarSize.Lg);

        Assert.Same(source, avatar.Source);
        Assert.Equal(Avatar.AvatarSize.Lg, avatar.Size);
    }

    [Fact]
    public void Shape_defaults_to_a_circle_and_square_uses_the_small_radius()
    {
        var circle = new Avatar { Initials = "AB" };
        var square = new Avatar { Initials = "AB", Shape = AvatarShape.Square };

        Assert.Equal(AvatarShape.Circle, circle.Shape);
        Assert.Equal(new CornerRadius(ThemeTokens.RadiusPill), circle.CurrentBoxStyle.Radius);
        Assert.Equal(new CornerRadius(ThemeManager.Current.RadiusSm), square.CurrentBoxStyle.Radius);
    }

    [Theory]
    [InlineData(AvatarShape.Circle)]
    [InlineData(AvatarShape.Square)]
    public void A_photo_is_clipped_to_the_avatar_shape(AvatarShape shape)
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 16))!;
        var avatar = new Avatar { Source = source, Shape = shape };

        avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32));

        Assert.Single(ctx.Images);
        var expected = shape == AvatarShape.Square ? ThemeManager.Current.RadiusSm : ThemeTokens.RadiusPill;
        Assert.Equal(new CornerRadius(expected), Assert.Single(ctx.RoundedClips).Corners);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void IdentityColorFor_is_the_colour_an_avatar_with_the_same_key_paints(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        try
        {
            var colors = new HashSet<Color>();
            foreach (var key in new[] { "ada lovelace", "grace hopper", "alan turing", "barbara liskov", "x" })
            {
                using var avatar = new Avatar
                {
                    Initials = "AB",
                    IdentityKey = key,
                    UseIdentityColor = true,
                };
                var ctx = new RecordingDrawingContext();
                avatar.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 32));

                var color = Avatar.IdentityColorFor(ThemeManager.Current, key);

                Assert.Equal(Assert.Single(ctx.Texts).Color, color);
                Assert.Equal(avatar.CurrentBoxStyle.Background, color.WithAlpha(36));
                colors.Add(color);
            }
            Assert.True(colors.Count > 1, "the keys share one colour");
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}
