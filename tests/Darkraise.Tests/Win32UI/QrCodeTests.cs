namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class QrCodeTests
{
    public QrCodeTests() => ThemeManager.Initialize();

    private static List<RecordingDrawingContext.RecordedRect> Paint(QrCode qr, int box = 200)
    {
        var ctx = new RecordingDrawingContext();
        qr.PaintContentForTest(ctx, new Rectangle(0, 0, box, box));
        return ctx.Rects;
    }

    [Fact]
    public void Layout_CentersTheCode_WithQuietZone()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            QuietZone = 4,
        };
        var (ox, oy, ms) = qr.LayoutForTest(200, 200);
        int total = 21 + 2 * 4; // v1 matrix + quiet zone
        int rendered = total * ms;
        Assert.Equal((200 - rendered) / 2, ox);
        Assert.Equal((200 - rendered) / 2, oy);
        Assert.True(ms >= 1);
    }

    [Fact]
    public void Paint_FillsBackgroundAndDrawsDarkModules()
    {
        var qr = new QrCode { Text = "HELLO", Size = 200 };
        var rects = Paint(qr);
        // First op fills the whole box with the (Classic) white background.
        var bg = rects[0];
        Assert.Equal(new Color(255, 255, 255), bg.Color);
        // Dark modules are black squares.
        Assert.Contains(rects, r => r.Op == "FillRectangle" && r.Color.Equals(new Color(0, 0, 0)));
    }

    [Fact]
    public void Paint_EmptyText_DrawsBackgroundOnly()
    {
        var qr = new QrCode { Text = "", Size = 200 };
        var rects = Paint(qr);
        Assert.DoesNotContain(rects, r => r.Color.Equals(new Color(0, 0, 0)));
    }

    [Fact]
    public void Paint_OverCapacityText_DoesNotThrow_DrawsBackgroundOnly()
    {
        var qr = new QrCode
        {
            Text = new string('A', 5000),
            ErrorCorrection = QrEcc.H,
            Size = 200,
        };
        var rects = Paint(qr); // must not throw
        Assert.DoesNotContain(rects, r => r.Color.Equals(new Color(0, 0, 0)));
    }

    private static bool HasOp(QrCode qr, string op)
    {
        var ctx = new RecordingDrawingContext();
        qr.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 200));
        return ctx.Rects.Any(r => r.Op == op);
    }

    [Fact]
    public void ModuleShape_Square_UsesFillRectangle()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            ModuleShape = QrModuleShape.Square,
        };
        Assert.True(HasOp(qr, "FillRectangle"));
    }

    [Fact]
    public void ModuleShape_Dots_UsesFillEllipse()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            ModuleShape = QrModuleShape.Dots,
        };
        Assert.True(HasOp(qr, "FillEllipse"));
    }

    [Fact]
    public void ModuleShape_Rounded_UsesRoundedRect()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            ModuleShape = QrModuleShape.Rounded,
        };
        Assert.True(HasOp(qr, "FillRoundedRect"));
    }

    [Fact]
    public void EyeStyle_Rounded_DrawsRoundedFinders()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            EyeStyle = QrEyeStyle.Rounded,
        };
        // Rounded eyes emit FillRoundedRect even when data modules are squares.
        var ctx = new RecordingDrawingContext();
        qr.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 200));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect");
    }

    [Fact]
    public void Palette_Accent_UsesPrimaryForeground()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            Palette = QrPalette.Accent,
        };
        var ctx = new RecordingDrawingContext();
        qr.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 200));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color.Equals(ThemeManager.Current.Primary.Base));
    }

    [Fact]
    public void Foreground_Override_BeatsPalette()
    {
        var orange = new Color(255, 140, 0);
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            Palette = QrPalette.Classic,
            Foreground = orange,
        };
        var ctx = new RecordingDrawingContext();
        qr.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 200));
        Assert.Contains(ctx.Rects, r => r.Color.Equals(orange));
    }

    private static List<RecordingDrawingContext.RecordedRect> PaintForeground(QrCode qr, int box = 200)
    {
        var ctx = new RecordingDrawingContext();
        qr.PaintForegroundForTest(ctx, new Rectangle(0, 0, box, box));
        return ctx.Rects;
    }

    [Fact]
    public void Center_GetReturnsSetControl()
    {
        var logo = new Label { Text = "DR" };
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            Center = logo,
        };
        Assert.Same(logo, qr.Center);
    }

    [Fact]
    public void Center_WithBacking_DrawsKnockoutPatchOverCenter()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            ErrorCorrection = QrEcc.H,
            Center = new Label { Text = "DR" },
        };

        var rects = PaintForeground(qr);

        // A Background-colored rounded patch covering the box center (100,100).
        Assert.Contains(
            rects,
            r =>
                r.Op == "FillRoundedRect"
                && r.Color.Equals(new Color(255, 255, 255))
                && r.X <= 100
                && 100 <= r.X + r.W
                && r.Y <= 100
                && 100 <= r.Y + r.H
        );
    }

    [Fact]
    public void NoCenter_DrawsNoForegroundKnockout()
    {
        var qr = new QrCode { Text = "HELLO", Size = 200 };
        Assert.DoesNotContain(PaintForeground(qr), r => r.Op == "FillRoundedRect");
    }

    [Fact]
    public void CenterBacking_False_DrawsNoKnockout()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            Center = new Label { Text = "DR" },
            CenterBacking = false,
        };
        Assert.DoesNotContain(PaintForeground(qr), r => r.Op == "FillRoundedRect" && r.Color.Equals(new Color(255, 255, 255)));
    }

    [Fact]
    public void Center_SizedToRatioOfRenderedQr()
    {
        var qr = new QrCode
        {
            Text = "HELLO",
            Size = 200,
            CenterRatio = 0.2f,
            Center = new Label { Text = "DR" },
        };
        var (_, _, ms) = qr.LayoutForTest(200, 200);
        int rendered = (21 + 2 * 4) * ms;
        Assert.Equal(0.2f * rendered, qr.CenterRectForTest(200, 200).Side, 1f);
    }
}
