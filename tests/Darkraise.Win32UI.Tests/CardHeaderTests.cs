namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CardHeaderTests
{
    public CardHeaderTests() => ThemeManager.Initialize();

    private static Card WithRow(string header, CardHeaderStyle style)
    {
        var card = new Card { Header = header, HeaderStyle = style };
        card.Add(new Label { Text = "row" });
        return card;
    }

    private static int Measure(Card card) => card.Measure(new Size(300, int.MaxValue)).Height;

    [Fact]
    public void HeaderContent_SitsInTheLegend_AndOutOfTheContentFlow()
    {
        var card = new Card { HeaderStyle = CardHeaderStyle.Legend, Header = "Owner" };
        card.Add(new Panel { Width = 200, Height = 120 });
        card.HeaderContent = new ToggleSwitch { Size = ControlSize.Sm };
        card.IsVisualNode = true;

        var bare = new Card { HeaderStyle = CardHeaderStyle.Legend, Header = "Owner" };
        bare.Add(new Panel { Width = 200, Height = 120 });
        bare.IsVisualNode = true;

        // Out of the flow: a stacked seat would add its whole height plus the layout gap. Seated on
        // the border it costs only the extra half-strip the taller legend straddles.
        var withSeat = card.MeasureOverride(new Size(600, 600));
        int bareHeight = bare.MeasureOverride(new Size(600, 600)).Height;
        int seatHeight = card.HeaderContent!.Measure(new Size(int.MaxValue, int.MaxValue)).Height;

        Assert.True(
            withSeat.Height < bareHeight + seatHeight,
            $"seat looks stacked: {withSeat.Height} >= {bareHeight} + {seatHeight}"
        );

        // Seated on the border: arranged in the strip the caption straddles, above the content box.
        card.ArrangeOverride(new Rectangle(0, 0, withSeat.Width, withSeat.Height));
        Assert.True(card.HeaderContent!.Width > 0, "the seat must be arranged, not collapsed");
        Assert.True(card.HeaderContent.Y < card.Padding.Top, $"seat Y {card.HeaderContent.Y} should sit in the legend strip");
    }

    [Fact]
    public void HeaderContent_WidensACardTooNarrowForItsOwnLegend()
    {
        var narrow = new Card { HeaderStyle = CardHeaderStyle.Legend, Header = "Owner" };
        narrow.Add(new Panel { Width = 10, Height = 10 });
        narrow.IsVisualNode = true;
        int bare = narrow.MeasureOverride(new Size(600, 600)).Width;

        narrow.HeaderContent = new ToggleSwitch { Size = ControlSize.Sm };

        Assert.True(
            narrow.MeasureOverride(new Size(600, 600)).Width > bare,
            "a caption plus a seat must not be allowed to run past the corner it breaks"
        );
    }

    [Fact]
    public void Card_WithoutHeader_ReservesNothingAndKeepsItsBorder()
    {
        var card = new Card();
        card.Add(new Label { Text = "row" });

        Assert.Equal("", card.Header);
        Assert.Equal(CardHeaderStyle.Inset, card.HeaderStyle);

        // A card with no header is unchanged from before the feature existed: the box model still
        // draws the border, because nothing has to break it.
        Assert.NotNull(card.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Card_LegendHeader_SuppressesTheBoxModelBorderSoItCanBeBroken()
    {
        var legend = WithRow("Ownership", CardHeaderStyle.Legend);
        var inset = WithRow("Ownership", CardHeaderStyle.Inset);

        // The box model can only draw a border whole, so a legend card paints its own with a gap.
        Assert.Null(legend.CurrentBoxStyle.BorderColor);
        Assert.NotNull(inset.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Card_LegendHeader_PaintsItsOwnBoxSoTheFillStopsAtTheBorder()
    {
        var legend = WithRow("Ownership", CardHeaderStyle.Legend);
        var inset = WithRow("Ownership", CardHeaderStyle.Inset);

        // A legend card's bounds are TALLER than its border: the top strip is where the caption
        // straddles, and it has to show what is behind the card. If the box model still filled the
        // whole bounds, a band of card colour would sit above the border and read as the background
        // overflowing the box — so fill, border and shadow are all suppressed and repainted against
        // the bordered rectangle alone.
        Assert.Null(legend.CurrentBoxStyle.Background);
        Assert.Null(legend.CurrentBoxStyle.BackgroundGradient);
        Assert.Equal(0, legend.CurrentBoxStyle.Shadows.Length);

        // An inset card is an ordinary box and keeps all three.
        Assert.NotNull(inset.CurrentBoxStyle.Background);
        Assert.True(inset.CurrentBoxStyle.Shadows.Length > 0);
    }

    [Fact]
    public void Card_LegendHeader_IsShorterThanInset()
    {
        // The point of the style: a legend straddles a border the card was drawing anyway, so it
        // claims half a caption's height, where an inset caption sits wholly inside and claims all
        // of it. A legend card is therefore SHORTER than the same card captioned inside.
        Assert.True(Measure(WithRow("Ownership", CardHeaderStyle.Legend)) < Measure(WithRow("Ownership", CardHeaderStyle.Inset)));
    }

    [Fact]
    public void Card_AnyHeader_CostsMoreThanNone()
    {
        var bare = new Card();
        bare.Add(new Label { Text = "row" });
        int none = Measure(bare);

        Assert.True(none < Measure(WithRow("Ownership", CardHeaderStyle.Legend)));
        Assert.True(none < Measure(WithRow("Ownership", CardHeaderStyle.Inset)));
    }

    [Fact]
    public void Card_Header_IsPaintedNotAChild()
    {
        // Both styles paint the caption, so Children holds exactly what the caller put there. A header
        // that was a Label child would shift every index a caller reasons about.
        foreach (var style in new[] { CardHeaderStyle.Inset, CardHeaderStyle.Legend })
        {
            var card = WithRow("Ownership", style);
            Assert.Single(card.Children);
            Assert.DoesNotContain(card.Children.OfType<Label>(), l => l.Text == "Ownership");
        }
    }

    [Fact]
    public void Card_ClearingTheHeader_GivesBackTheReservedRoom()
    {
        var card = WithRow("Ownership", CardHeaderStyle.Legend);
        int captioned = Measure(card);

        card.Header = "";
        Assert.True(Measure(card) < captioned);

        // And the border comes back, since there is no caption to break it any more.
        Assert.NotNull(card.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Card_SwitchingStyleWhileEmpty_ChangesNothing()
    {
        var card = new Card();
        card.Add(new Label { Text = "row" });
        int before = Measure(card);

        card.HeaderStyle = CardHeaderStyle.Legend;

        // HeaderStyle is meaningless without a header, and must not reserve room or drop the border
        // for a caption that will never be drawn.
        Assert.Equal(before, Measure(card));
        Assert.NotNull(card.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void HeaderContent_SitsInTheInsetHeaderRow_AndOutOfTheContentFlow()
    {
        var card = new Card { HeaderStyle = CardHeaderStyle.Inset, Header = "Actions" };
        card.Add(new Panel { Width = 200, Height = 120 });
        card.HeaderContent = new ToggleSwitch { Size = ControlSize.Sm };
        card.IsVisualNode = true;

        var measured = card.MeasureOverride(new Size(600, 600));
        card.ArrangeOverride(new Rectangle(0, 0, measured.Width, measured.Height));

        var seat = card.HeaderContent!;
        Assert.True(seat.Width > 0, "the seat must be arranged, not collapsed");

        // Inside the header strip the padding reserves, not down in the content flow.
        Assert.True(seat.Y < card.Padding.Top, $"seat Y {seat.Y} should sit in the header strip");

        // Trailing edge: a section header wears its actions at the end of the row, not after the
        // caption the way a legend does.
        Assert.True(seat.X > measured.Width / 2, $"seat X {seat.X} should sit at the trailing edge of {measured.Width}");
    }

    [Fact]
    public void InsetHeader_ReservesTheSeatsHeightSoItCannotOverlapTheFirstRow()
    {
        var text = WithRow("Actions", CardHeaderStyle.Inset);
        int textOnly = text.Padding.Top;

        var seated = WithRow("Actions", CardHeaderStyle.Inset);
        seated.HeaderContent = new Button { Icon = IconKind.PanelLeft, Size = ButtonSize.Sm };

        // A strip sized to the caption alone would let a taller seat hang into the content below it.
        Assert.True(seated.Padding.Top > textOnly, $"seated strip {seated.Padding.Top} should exceed the caption's {textOnly}");
    }

    [Fact]
    public void HeaderContent_WidensACardTooNarrowForItsOwnInsetHeader()
    {
        var narrow = new Card { HeaderStyle = CardHeaderStyle.Inset, Header = "Actions" };
        narrow.Add(new Panel { Width = 10, Height = 10 });
        narrow.IsVisualNode = true;
        int bare = narrow.MeasureOverride(new Size(600, 600)).Width;

        narrow.HeaderContent = new Button { Icon = IconKind.PanelLeft, Size = ButtonSize.Sm };

        Assert.True(
            narrow.MeasureOverride(new Size(600, 600)).Width > bare,
            "a caption plus a seat must widen the card that has to hold both"
        );
    }

    [Fact]
    public void InsetHeaderSeat_StaysInsideACardArrangedNarrowerThanItsHeader()
    {
        var card = new Card { HeaderStyle = CardHeaderStyle.Inset, Header = "Actions" };
        card.Add(new Panel { Width = 200, Height = 120 });
        card.HeaderContent = new Button { Icon = IconKind.PanelLeft, Size = ButtonSize.Sm };
        card.IsVisualNode = true;

        // Forty pixels is narrower than caption plus seat plus padding can ever be, but still wider
        // than the seat: the trailing placement holds on its own here.
        card.ArrangeOverride(new Rectangle(0, 0, 40, 200));
        var seat = card.HeaderContent!;
        Assert.True(seat.X >= 0, $"seat X {seat.X} must not be negative");
        Assert.True(seat.X + seat.Width <= card.Width, $"seat right edge {seat.X + seat.Width} must stay inside {card.Width}");

        // Narrower than the seat itself is where the arithmetic alone goes negative and puts the
        // control off the leading edge — invisible, and past every hit test. It cannot fit at this
        // width, but it must still START inside the card rather than outside it.
        card.ArrangeOverride(new Rectangle(0, 0, 20, 200));
        Assert.True(seat.X >= 0, $"seat X {seat.X} must not be negative at a width below the seat's own");
    }

    [Fact]
    public void InsetHeader_SeatsItsControlWithNoCaptionAtAll()
    {
        var card = new Card { HeaderStyle = CardHeaderStyle.Inset };
        card.Add(new Panel { Width = 200, Height = 120 });
        card.HeaderContent = new Button { Icon = IconKind.PanelLeft, Size = ButtonSize.Sm };
        card.IsVisualNode = true;

        var measured = card.MeasureOverride(new Size(600, 600));
        card.ArrangeOverride(new Rectangle(0, 0, measured.Width, measured.Height));

        // A header row carrying only its actions is an ordinary thing to want, and a caption is not
        // what earns the row — the seat is. Without this the control vanished with the title.
        var seat = card.HeaderContent!;
        Assert.True(seat.Width > 0, "a captionless header must still arrange its seat");
        Assert.True(seat.Y < card.Padding.Top, $"seat Y {seat.Y} should sit in the header strip");
        Assert.True(
            card.Padding.Top > ThemeManager.Current.ContainerPadding,
            "a captionless header row still reserves its own strip"
        );
    }

    [Fact]
    public void CaptionlessHeader_ReservesNoRoomForACaptionThatIsNotThere()
    {
        var titled = new Card { HeaderStyle = CardHeaderStyle.Inset, Header = "Actions" };
        titled.Add(new Panel { Width = 10, Height = 10 });
        titled.HeaderContent = new Button { Icon = IconKind.PanelLeft, Size = ButtonSize.Sm };
        titled.IsVisualNode = true;

        var bare = new Card { HeaderStyle = CardHeaderStyle.Inset };
        bare.Add(new Panel { Width = 10, Height = 10 });
        bare.HeaderContent = new Button { Icon = IconKind.PanelLeft, Size = ButtonSize.Sm };
        bare.IsVisualNode = true;

        Assert.True(
            bare.MeasureOverride(new Size(600, 600)).Width < titled.MeasureOverride(new Size(600, 600)).Width,
            "a header with no caption must not reserve a caption's width or the gap after it"
        );
    }
}
