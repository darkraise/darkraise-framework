using Darkraise.AotTests.Modules;

namespace Darkraise.AotTests;

internal static class CheckRegistry
{
    public static IReadOnlyList<Check> All { get; } = Build();

    private static List<Check> Build()
    {
        List<Check> checks = [];
        IoChecks.Register(checks);
        CodecChecks.Register(checks);
        TiffChecks.Register(checks);
        AvifChecks.Register(checks);
        HeifChecks.Register(checks);
        HeicChecks.Register(checks);
        JpegXlChecks.Register(checks);
        ServingChecks.Register(checks);
        PixelChecks.Register(checks);
        EngineChecks.Register(checks);
        SimdChecks.Register(checks);
        ResamplingChecks.Register(checks);
        ColorChecks.Register(checks);
        MetadataChecks.Register(checks);
        FontChecks.Register(checks);
        UnicodeChecks.Register(checks);
        ShapingChecks.Register(checks);
        SettingsChecks.Register(checks);
        ConfigurationsChecks.Register(checks);
        NetChecks.Register(checks);
        ExtensionsChecks.Register(checks);
        BusinessChecks.Register(checks);
        JobsChecks.Register(checks);
        AudioChecks.Register(checks);
        ModelsChecks.Register(checks);
        FigureChecks.Register(checks);
        PolygonChecks.Register(checks);
        NamedChecks.Register(checks);
        ClipChecks.Register(checks);
        AssetsChecks.Register(checks);
        SvgChecks.Register(checks);
        CssChecks.Register(checks);
        LayoutChecks.Register(checks);
        WebChecks.Register(checks);
        ScriptingChecks.Register(checks);
        RemoteChecks.Register(checks);
        CryptographyChecks.Register(checks);
        MlKemChecks.Register(checks);
        KeyDerivationChecks.Register(checks);
        FiniteFieldChecks.Register(checks);
        return checks;
    }
}
