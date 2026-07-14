namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Marks a member as a reviewed, sanctioned exception to the DRUI020 hardcoded-theme-literal
/// analyzer (design-system.md §12). Reserved for the design-polish roadmap's named categories —
/// 1px hairline strokes, 0.5px pixel-snap offsets, focus-geometry constants, gradient/premultiply
/// math, and transparent-color endpoints — not a general-purpose "forgot to token this" escape
/// hatch. Every use should read as a deliberate, reviewed decision, not a shortcut.
/// </summary>
/// <remarks>
/// <para>
/// Scope is member-level: DRUI020 walks up from the flagged literal to the nearest field,
/// property, method, constructor, indexer, event, or local function and checks that declaration
/// (falling back to the containing class/struct for a type-wide exemption). There is no
/// statement-level granularity — a single exempt expression inside an otherwise-flagged method
/// with other non-exempt literals should either be extracted to its own small member (a `const`
/// field or a one-line local function) so the attribute scopes tightly, or bracketed with
/// <c>#pragma warning disable DRUI020</c> / <c>#pragma warning restore DRUI020</c> around just
/// that line, which Roslyn honors independently of this attribute.
/// </para>
/// <para>
/// NativeAOT/trim note: this attribute carries no reflection-based consumer — it exists purely
/// for the build-time analyzer to read via <c>ISymbol.GetAttributes()</c> — so it never appears
/// in a runtime reflection path and imposes no trim/AOT risk.
/// </para>
/// </remarks>
[AttributeUsage(
    AttributeTargets.Field
        | AttributeTargets.Property
        | AttributeTargets.Method
        | AttributeTargets.Constructor
        | AttributeTargets.Class
        | AttributeTargets.Struct,
    AllowMultiple = true,
    Inherited = false
)]
public sealed class ThemeExemptAttribute(string reason) : Attribute
{
    /// <summary>Why this literal is a sanctioned exception rather than a missing token.</summary>
    public string Reason { get; } = reason;
}
