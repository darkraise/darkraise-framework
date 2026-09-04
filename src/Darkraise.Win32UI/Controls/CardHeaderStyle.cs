namespace Darkraise.Win32UI.Controls;

/// <summary>How a <see cref="Card"/> draws its <see cref="Card.Header"/>.</summary>
public enum CardHeaderStyle
{
    /// <summary>A muted caption on the first line of the card's content, above the children. The
    /// header takes a row of its own and nothing separates it from the first child.</summary>
    Inset,

    /// <summary>
    /// The header sits ON the card's top border, interrupting it — the classic group-box legend.
    /// <para>
    /// The only style that costs no height: the caption straddles a line the card was drawing anyway
    /// rather than occupying a row inside it. It also separates completely, because the title ends up
    /// outside the content box instead of merely above it.
    /// </para>
    /// </summary>
    Legend,
}
