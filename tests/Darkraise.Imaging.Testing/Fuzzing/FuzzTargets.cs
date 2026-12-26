namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>Every fuzz target, by id.</summary>
public static class FuzzTargets
{
    public static IReadOnlyList<FuzzTarget> All { get; } =
    [
        PngDecodeTarget.Target,
        JpegDecodeTarget.Target,
        JxlDecodeTarget.Target,
        JxlJbrdTarget.Target,
        JxlEncodeTarget.Target,
        GifDecodeTarget.Target,
        DdsDecodeTarget.Target,
        WebPDecodeTarget.Target,
        BmpDecodeTarget.Target,
        IcoDecodeTarget.Target,
        TgaDecodeTarget.Target,
        PnmDecodeTarget.Target,
        QoiDecodeTarget.Target,
        IccProfileTarget.Target,
        TiffIfdTarget.Target,
        RiffTarget.Target,
        IsoBmffTarget.Target,
        GltfReadTarget.Target,
        ObjReadTarget.Target,
        FbxReadTarget.Target,
        SvgReadTarget.Target,
        UnityMetaTarget.Target,
        AudioDecodeTarget.Wav,
        AudioDecodeTarget.Vorbis,
        PostgresMessagesTarget.Target,
        PostgresValuesTarget.Target,
        PostgresScramTarget.Target,
        PostgresConnectionStringTarget.Target,
        MySqlConnectionStringTarget.Target,
        MySqlPacketsTarget.Target,
        MySqlValuesTarget.Target,
        MySqlAuthTarget.Target,
        SqlServerConnectionStringTarget.Target,
        SqlServerTokensTarget.Target,
        SqlServerValuesTarget.Target,
        SqliteFileTarget.Target,
        SqliteJournalTarget.Target,
        KtexDecodeTarget.Target,
        KtexFileTarget.Target,
        ZlUnpackTarget.Target,
        Zl01Target.Target,
        ZlChunksTarget.Target,
        MetadataReadTarget.Target,
        MetadataRewriteTarget.Target,
        XmpTarget.Target,
        JxlHeaderTarget.Target,
        ServingTarget.Target,
        AvifEncodeTarget.Target,
        AvifDecodeTarget.Target,
        Av1FrameTarget.Target,
        HeicDecodeTarget.Target,
        HeicEncodeTarget.Target,
        HevcStreamTarget.Target,
        FontSfntTarget.Target,
        FontWoff2Target.Target,
        FontCharstringsTarget.Target,
        HtmlParseTarget.Target,
        CssParseTarget.Target,
        WebLayoutTarget.Target,
        TextShapingTarget.Target,
        TextParagraphTarget.Target,
        TiffDecodeTarget.Target,
        CcittFaxTarget.Target,
        Jbig2DecodeTarget.Target,
        RawDngTarget.Target,
        RawLosslessJpegTarget.Target,
        Jpeg2000DecodeTarget.Target,
        .. SelfTestTargets.All,
    ];

    /// <summary>The target with <paramref name="id"/>, or null when there is none.</summary>
    public static FuzzTarget? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return All.FirstOrDefault(target => string.Equals(target.Id, id, StringComparison.Ordinal));
    }
}
