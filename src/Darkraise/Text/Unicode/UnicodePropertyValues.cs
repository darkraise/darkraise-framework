namespace Darkraise.Text.Unicode;

// The members are the Unicode Character Database's short value names; tools/unicode/generate.py writes the tables in
// these orders, and UnicodePropertyTests reads every code point's value back by name.

/// <summary>General_Category, in HarfBuzz's <c>hb_unicode_general_category_t</c> order.</summary>
internal enum GeneralCategory : byte
{
    Cc,
    Cf,
    Cn,
    Co,
    Cs,
    Ll,
    Lm,
    Lo,
    Lt,
    Lu,
    Mc,
    Me,
    Mn,
    Nd,
    Nl,
    No,
    Pc,
    Pd,
    Pe,
    Pf,
    Pi,
    Po,
    Ps,
    Sc,
    Sk,
    Sm,
    So,
    Zl,
    Zp,
    Zs,
}

/// <summary>Bidi_Class (UAX #9, table 4).</summary>
internal enum BidiClass : byte
{
    L,
    R,
    AL,
    EN,
    ES,
    ET,
    AN,
    CS,
    NSM,
    BN,
    B,
    S,
    WS,
    ON,
    LRE,
    LRO,
    RLE,
    RLO,
    PDF,
    LRI,
    RLI,
    FSI,
    PDI,
}

/// <summary>Bidi_Paired_Bracket_Type.</summary>
internal enum BidiBracketType : byte
{
    None,
    Open,
    Close,
}

/// <summary>Line_Break (UAX #14, table 1).</summary>
internal enum LineBreakClass : byte
{
    BK,
    CR,
    LF,
    CM,
    NL,
    SG,
    WJ,
    ZW,
    GL,
    SP,
    ZWJ,
    B2,
    BA,
    BB,
    HY,
    CB,
    CL,
    CP,
    EX,
    IN,
    NS,
    OP,
    QU,
    IS,
    NU,
    PO,
    PR,
    SY,
    AI,
    AK,
    AL,
    AP,
    AS,
    CJ,
    EB,
    EM,
    H2,
    H3,
    HL,
    ID,
    JL,
    JV,
    JT,
    RI,
    SA,
    VF,
    VI,
    XX,
}

/// <summary>Grapheme_Cluster_Break (UAX #29, table 2).</summary>
internal enum GraphemeClusterBreak : byte
{
    Other,
    CR,
    LF,
    Control,
    Extend,
    ZWJ,
    RegionalIndicator,
    Prepend,
    SpacingMark,
    L,
    V,
    T,
    LV,
    LVT,
}

/// <summary>Indic_Conjunct_Break (UAX #44, DerivedCoreProperties.txt).</summary>
internal enum IndicConjunctBreak : byte
{
    None,
    Linker,
    Consonant,
    Extend,
}

/// <summary>Vertical_Orientation, in the order of <c>tools/unicode/generate.py</c>.</summary>
internal enum VerticalOrientation : byte
{
    /// <summary>R: turned with the line.</summary>
    Rotated,

    /// <summary>Tr: upright in a glyph for vertical text, else turned.</summary>
    TransformedRotated,

    /// <summary>U: upright.</summary>
    Upright,

    /// <summary>Tu: upright, best in a glyph for vertical text.</summary>
    TransformedUpright,
}
