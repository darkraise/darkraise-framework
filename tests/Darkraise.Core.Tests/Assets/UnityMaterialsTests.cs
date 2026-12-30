using System.Numerics;
using Darkraise.Assets;
using Darkraise.Models;

namespace Darkraise.Tests.Assets;

public sealed class UnityMaterialsTests : IDisposable
{
    private const string MatGuid = "aa000000000000000000000000000001";
    private const string OtherMatGuid = "aa000000000000000000000000000002";
    private const string BarkGuid = "bb000000000000000000000000000001";
    private const string NormalGuid = "bb000000000000000000000000000002";
    private const string ModelPath = "Assets/Models/box.fbx";

    private readonly AssetFolder _folder = new();
    private readonly AssetFolder _cache = new();
    private readonly List<AssetCatalog> _catalogs = [];

    public UnityMaterialsTests()
    {
        _folder.WriteText("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.0.0f1\n");
        Directory.CreateDirectory(_folder.PathOf("Assets"));
    }

    public void Dispose()
    {
        foreach (AssetCatalog catalog in _catalogs)
            catalog.Dispose();
        _folder.Dispose();
        _cache.Dispose();
    }

    private async Task<Model> ApplyAsync(Model model, ModelLimits? limits = null, string modelPath = ModelPath)
    {
        AssetCatalog catalog = await AssetCatalog.ScanAsync(
            _folder.Root,
            new AssetCatalogOptions { IndexPath = Path.Combine(_cache.Root, "assets.index") }
        );
        _catalogs.Add(catalog);
        return UnityMaterials.Apply(model, _folder.PathOf(modelPath), catalog, limits);
    }

    private static Model Model(params ModelMaterial[] materials) => new() { Materials = materials };

    private static ModelMaterial Material(string name) =>
        new() { Name = name, BaseColorFactor = new Vector4(0.8f, 0.8f, 0.8f, 1) };

    private void ModelMeta(string materials = "", string remap = "{}", string modelPath = ModelPath) =>
        _folder.WriteText(
            modelPath + ".meta",
            "fileFormatVersion: 2\nguid: cc000000000000000000000000000001\nModelImporter:\n  serializedVersion: 24600\n"
                + "  internalIDToNameTable: []\n"
                + $"  externalObjects: {remap}\n"
                + "  materials:\n"
                + (
                    materials.Length > 0
                        ? materials
                        : "    materialImportMode: 2\n    materialName: 0\n    materialSearch: 1\n    materialLocation: 1\n"
                )
                + "  animations:\n    legacyGenerateAnimations: 4\n"
        );

    private static string Remap(params (string Name, string Guid)[] entries) =>
        "\n"
        + string.Concat(
            entries.Select(entry =>
                "  - first:\n      type: UnityEngine:Material\n      assembly: UnityEngine.CoreModule\n"
                + $"      name: {entry.Name}\n    second: {{fileID: 2100000, guid: {entry.Guid}, type: 2}}\n"
            )
        );

    private static string Legacy(int nameRule, int search) =>
        $"    importMaterials: 1\n    materialName: {nameRule}\n    materialSearch: {search}\n";

    private string Mat(string relativePath, string guid, string properties, string keywords = "  m_ValidKeywords: []\n")
    {
        _folder.WriteText(
            relativePath + ".meta",
            $"fileFormatVersion: 2\nguid: {guid}\nNativeFormatImporter:\n  mainObjectFileID: 2100000\n"
        );
        return _folder.WriteText(
            relativePath,
            "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!21 &2100000\nMaterial:\n  serializedVersion: 8\n"
                + $"  m_Name: {Path.GetFileNameWithoutExtension(relativePath)}\n"
                + "  m_Shader: {fileID: 4800000, guid: 933532a4fcc9baf4fa0491de14d08ed7, type: 3}\n"
                + keywords
                + "  m_SavedProperties:\n    serializedVersion: 3\n"
                + properties
                + "  m_BuildTextureStacks: []\n"
        );
    }

    private static string Textures(params (string Name, string? Guid)[] textures) =>
        "    m_TexEnvs:\n"
        + string.Concat(
            textures.Select(texture =>
                $"    - {texture.Name}:\n"
                + (
                    texture.Guid is null
                        ? "        m_Texture: {fileID: 0}\n"
                        : $"        m_Texture: {{fileID: 2800000, guid: {texture.Guid}, type: 3}}\n"
                )
                + "        m_Scale: {x: 1, y: 1}\n        m_Offset: {x: 0, y: 0}\n"
            )
        );

    private static string Floats(params (string Name, double Value)[] floats) =>
        "    m_Floats:\n" + string.Concat(floats.Select(f => FormattableString.Invariant($"    - {f.Name}: {f.Value}\n")));

    private static string Colors(params (string Name, string Value)[] colors) =>
        "    m_Colors:\n" + string.Concat(colors.Select(c => $"    - {c.Name}: {c.Value}\n"));

    private void Png(string relativePath, string guid)
    {
        _folder.WriteFile(relativePath, AssetFolder.EncodeImage("png", 2, 2));
        _folder.WriteText(
            relativePath + ".meta",
            $"fileFormatVersion: 2\nguid: {guid}\nTextureImporter:\n  serializedVersion: 13\n"
        );
    }

    private static float Linear(float gamma) => MathF.Pow((gamma + 0.055f) / 1.055f, 2.4f);

    private static void Near(float expected, float actual) => Assert.InRange(actual, expected - 1e-4f, expected + 1e-4f);

    private static IEnumerable<string> Notes(Model model, ModelLoadNoteKind kind) =>
        model.Report.Notes.Where(note => note.Kind == kind).Select(note => note.Message);

    [Fact]
    public async Task A_remapped_material_is_read_from_the_mat_of_its_guid_and_the_others_stay_the_models_own()
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            Textures(("_MainTex", BarkGuid)) + Colors(("_Color", "{r: 0.5, g: 1, b: 0, a: 0.75}"))
        );
        ModelMaterial lid = Material("lid");

        Model result = await ApplyAsync(Model(Material("crate"), lid));

        ModelMaterial crate = result.Materials[0];
        Assert.Equal("Assets/Materials/crate.mat", crate.Source);
        Near(Linear(0.5f), crate.BaseColorFactor.X);
        Assert.Equal(new Vector4(crate.BaseColorFactor.X, 1, 0, 0.75f), crate.BaseColorFactor);
        TextureSlot slot = Assert.IsType<TextureSlot>(crate.BaseColorTexture);
        ModelImage image = result.Images[result.Textures[slot.Texture].Image!.Value];
        Assert.Equal("Assets/Textures/bark.png", image.Uri);
        Assert.Equal("image/png", image.MimeType);
        Assert.Same(lid, result.Materials[1]);
        Assert.Empty(result.Report.Notes);
    }

    [Fact]
    public async Task URP_Lit_names_come_before_the_Standard_ones()
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            Textures(("_BaseMap", BarkGuid), ("_MainTex", null))
                + Floats(("_Glossiness", 0.1), ("_Metallic", 0.3), ("_Smoothness", 0.8))
                + Colors(("_BaseColor", "{r: 1, g: 1, b: 1, a: 1}"), ("_Color", "{r: 0, g: 0, b: 0, a: 1}"))
        );

        ModelMaterial crate = (await ApplyAsync(Model(Material("crate")))).Materials[0];

        Assert.Equal(Vector4.One, crate.BaseColorFactor);
        Assert.NotNull(crate.BaseColorTexture);
        Near(0.3f, crate.MetallicFactor);
        Near(0.2f, crate.RoughnessFactor);
    }

    [Fact]
    public async Task Standard_names_set_roughness_the_normal_map_and_occlusion()
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Png("Assets/Textures/bark-normal.png", NormalGuid);
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            Textures(("_BumpMap", NormalGuid), ("_OcclusionMap", BarkGuid))
                + Floats(("_BumpScale", 2), ("_Glossiness", 0.25), ("_OcclusionStrength", 0.5))
        );

        Model result = await ApplyAsync(Model(Material("crate")));

        ModelMaterial crate = result.Materials[0];
        Near(0.75f, crate.RoughnessFactor);
        Assert.Equal(2f, crate.NormalScale);
        Assert.Equal(0.5f, crate.OcclusionStrength);
        Assert.Equal(
            "Assets/Textures/bark-normal.png",
            result.Images[result.Textures[crate.NormalTexture!.Value.Texture].Image!.Value].Uri
        );
        Assert.Equal(
            "Assets/Textures/bark.png",
            result.Images[result.Textures[crate.OcclusionTexture!.Value.Texture].Image!.Value].Uri
        );
    }

    [Fact]
    public async Task An_empty_texture_property_clears_the_models_own_texture()
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Mat("Assets/Materials/crate.mat", MatGuid, Textures(("_MainTex", null)));

        ModelMaterial crate = (
            await ApplyAsync(Model(Material("crate") with { BaseColorTexture = new TextureSlot(0, 0) }))
        ).Materials[0];

        Assert.Null(crate.BaseColorTexture);
    }

    [Theory]
    [InlineData("_Surface: 1", AlphaMode.Blend)]
    [InlineData("_Surface: 0|_AlphaClip: 1", AlphaMode.Mask)]
    [InlineData("_Surface: 0|_AlphaClip: 0", AlphaMode.Opaque)]
    [InlineData("_Mode: 0", AlphaMode.Opaque)]
    [InlineData("_Mode: 1", AlphaMode.Mask)]
    [InlineData("_Mode: 2", AlphaMode.Blend)]
    [InlineData("_Mode: 3", AlphaMode.Blend)]
    public async Task The_alpha_mode_follows_URPs_surface_and_clip_or_Standards_rendering_mode(string floats, AlphaMode mode)
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            "    m_Floats:\n" + string.Concat(floats.Split('|').Select(f => $"    - {f}\n")) + "    - _Cutoff: 0.3\n"
        );

        ModelMaterial crate = (await ApplyAsync(Model(Material("crate") with { AlphaMode = AlphaMode.Blend }))).Materials[0];

        Assert.Equal(mode, crate.AlphaMode);
        Assert.Equal(0.3f, crate.AlphaCutoff);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public async Task Cull_off_draws_both_sides(int cull, bool doubleSided)
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Mat("Assets/Materials/crate.mat", MatGuid, Floats(("_Cull", cull)));

        ModelMaterial crate = (await ApplyAsync(Model(Material("crate") with { DoubleSided = !doubleSided }))).Materials[0];

        Assert.Equal(doubleSided, crate.DoubleSided);
    }

    [Theory]
    [InlineData("  m_ValidKeywords:\n  - _EMISSION\n  - _NORMALMAP\n", true)]
    [InlineData("  m_ValidKeywords: [_EMISSION]\n", true)]
    [InlineData("  m_ShaderKeywords: _EMISSION _NORMALMAP\n", true)]
    [InlineData("  m_ValidKeywords: []\n", false)]
    public async Task Emission_shows_only_with_its_keyword(string keywords, bool emits)
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            Textures(("_EmissionMap", BarkGuid)) + Colors(("_EmissionColor", "{r: 1, g: 0.5, b: 0, a: 1}")),
            keywords
        );

        ModelMaterial crate = (
            await ApplyAsync(
                Model(Material("crate") with { EmissiveFactor = Vector3.One, EmissiveTexture = new TextureSlot(0, 0) })
            )
        ).Materials[0];

        Assert.Equal(emits ? new Vector3(1, Linear(0.5f), 0) : Vector3.Zero, crate.EmissiveFactor);
        Assert.Equal(emits, crate.EmissiveTexture is not null);
    }

    [Fact]
    public async Task The_older_first_and_second_layout_reads()
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            "    m_TexEnvs:\n    - first:\n        name: _MainTex\n      second:\n"
                + $"        m_Texture: {{fileID: 2800000, guid: {BarkGuid}, type: 3}}\n"
                + "        m_Scale: {x: 1, y: 1}\n        m_Offset: {x: 0, y: 0}\n"
                + "    m_Floats:\n    - first:\n        name: _Glossiness\n      second: 0.4\n"
                + "    m_Colors:\n    - first:\n        name: _Color\n      second: {r: 0, g: 1, b: 0, a: 1}\n"
        );

        ModelMaterial crate = (await ApplyAsync(Model(Material("crate")))).Materials[0];

        Assert.NotNull(crate.BaseColorTexture);
        Near(0.6f, crate.RoughnessFactor);
        Assert.Equal(new Vector4(0, 1, 0, 1), crate.BaseColorFactor);
    }

    [Fact]
    public async Task A_shader_without_Standard_or_URP_names_changes_only_the_source_and_is_reported()
    {
        ModelMeta(remap: Remap(("leaf", MatGuid)));
        Mat(
            "Assets/Materials/plant.leaf.mat",
            MatGuid,
            Floats(("_VeinCount", 7)) + Colors(("_ColBase", "{r: 1, g: 0, b: 0, a: 1}"))
        );
        ModelMaterial leaf = Material("leaf");

        Model result = await ApplyAsync(Model(leaf));

        Assert.Equal(leaf with { Source = "Assets/Materials/plant.leaf.mat" }, result.Materials[0]);
        Assert.Contains(
            "'plant.leaf.mat' uses a shader whose properties are not Standard or URP Lit",
            Assert.Single(Notes(result, ModelLoadNoteKind.UnresolvedMaterial))
        );
    }

    [Fact]
    public async Task Material_creation_mode_None_gives_every_material_Unitys_default()
    {
        ModelMeta(materials: "    materialImportMode: 0\n    materialLocation: 1\n", remap: Remap(("crate", MatGuid)));
        Mat("Assets/Materials/crate.mat", MatGuid, Floats(("_Metallic", 1)));

        Model result = await ApplyAsync(
            Model(Material("crate") with { BaseColorTexture = new TextureSlot(0, 0) }, Material("lid"))
        );

        Assert.All(
            result.Materials,
            material =>
            {
                Assert.Equal(Vector4.One, material.BaseColorFactor);
                Assert.Null(material.BaseColorTexture);
                Assert.Equal(0f, material.MetallicFactor);
                Assert.Equal(0.5f, material.RoughnessFactor);
                Assert.Equal(UnityMaterials.DefaultMaterialSource, material.Source);
            }
        );
        Assert.Equal(["crate", "lid"], result.Materials.Select(m => m.Name));
    }

    [Fact]
    public async Task An_older_meta_that_does_not_import_materials_gives_the_default_too()
    {
        ModelMeta(materials: "    importMaterials: 0\n    materialName: 0\n    materialSearch: 1\n");

        Model result = await ApplyAsync(Model(Material("crate")));

        Assert.Equal(UnityMaterials.DefaultMaterialSource, result.Materials[0].Source);
    }

    [Theory]
    [InlineData(1, 0, "Assets/Models/Materials/crate.mat", true)]
    [InlineData(1, 0, "Assets/Materials/crate.mat", false)]
    [InlineData(1, 1, "Assets/Materials/crate.mat", true)]
    [InlineData(1, 1, "Assets/Other/Materials/crate.mat", false)]
    [InlineData(1, 2, "Assets/Other/Materials/crate.mat", true)]
    [InlineData(1, 2, "Assets/Other/crate.mat", true)]
    [InlineData(2, 0, "Assets/Models/Materials/box-crate.mat", true)]
    [InlineData(2, 0, "Assets/Models/Materials/crate.mat", false)]
    [InlineData(0, 0, "Assets/Models/Materials/bark.mat", true)]
    [InlineData(0, 0, "Assets/Models/Materials/crate.mat", false)]
    [InlineData(3, 0, "Assets/Models/Materials/bark.mat", true)]
    public async Task The_legacy_mode_looks_for_the_mat_by_Unitys_name_and_search_rules(
        int nameRule,
        int search,
        string matPath,
        bool found
    )
    {
        ModelMeta(materials: Legacy(nameRule, search));
        Mat(matPath, MatGuid, Floats(("_Metallic", 1)));
        var bark = new ModelImage { Name = "Texture", Uri = "textures/bark.png" };
        Model model = new()
        {
            Materials = [Material("crate") with { BaseColorTexture = new TextureSlot(0, 0) }],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [bark],
        };

        Model result = await ApplyAsync(model);

        Assert.Equal(found ? matPath : null, result.Materials[0].Source);
        Assert.Equal(found ? 0 : 1, Notes(result, ModelLoadNoteKind.UnresolvedMaterial).Count());
    }

    [Fact]
    public async Task By_texture_name_a_material_without_a_texture_uses_its_own_name()
    {
        ModelMeta(materials: Legacy(0, 0));
        Mat("Assets/Models/Materials/crate.mat", MatGuid, Floats(("_Metallic", 1)));

        Model result = await ApplyAsync(Model(Material("crate")));

        Assert.Equal("Assets/Models/Materials/crate.mat", result.Materials[0].Source);
    }

    [Fact]
    public async Task A_remap_comes_before_the_legacy_search()
    {
        ModelMeta(materials: Legacy(1, 0), remap: Remap(("crate", OtherMatGuid)));
        Mat("Assets/Models/Materials/crate.mat", MatGuid, Floats(("_Metallic", 1)));
        Mat("Assets/Elsewhere/remapped.mat", OtherMatGuid, Floats(("_Metallic", 0.5)));

        Model result = await ApplyAsync(Model(Material("crate")));

        Assert.Equal("Assets/Elsewhere/remapped.mat", result.Materials[0].Source);
    }

    [Fact]
    public async Task What_does_not_resolve_is_reported_after_the_models_own_notes()
    {
        ModelMeta(remap: Remap(("gone", "dd000000000000000000000000000001"), ("crate", MatGuid), ("broken", OtherMatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        _folder.WriteText("Assets/Textures/rough.tga", "not a png");
        _folder.WriteText("Assets/Textures/rough.tga.meta", "fileFormatVersion: 2\nguid: bb000000000000000000000000000009\n");
        Mat(
            "Assets/Materials/crate.mat",
            MatGuid,
            "    m_TexEnvs:\n"
                + "    - _BumpMap:\n        m_Texture: {fileID: 2800000, guid: dd000000000000000000000000000002, type: 3}\n"
                + "    - _EmissionMap:\n        m_Texture: {fileID: 10300, guid: 0000000000000000f000000000000000, type: 0}\n"
                + $"    - _MainTex:\n        m_Texture: {{fileID: 2800000, guid: {BarkGuid}, type: 3}}\n"
                + "        m_Scale: {x: 2, y: 2}\n        m_Offset: {x: 0, y: 0}\n"
                + $"    - _MetallicGlossMap:\n        m_Texture: {{fileID: 2800000, guid: {BarkGuid}, type: 3}}\n"
                + "    - _OcclusionMap:\n        m_Texture: {fileID: 2800000, guid: bb000000000000000000000000000009, type: 3}\n",
            "  m_ValidKeywords: [_EMISSION]\n"
        );
        _folder.WriteText("Assets/Materials/broken.mat", "%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  m_Name: x\n");
        _folder.WriteText("Assets/Materials/broken.mat.meta", $"fileFormatVersion: 2\nguid: {OtherMatGuid}\n");
        var own = new ModelLoadNote(ModelLoadNoteKind.SkippedCamera, "own");
        Model model = new()
        {
            Materials = [Material("gone"), Material("crate"), Material("broken")],
            Report = new ModelLoadReport([own]),
        };

        Model result = await ApplyAsync(model);

        Assert.Same(own, result.Report.Notes[0]);
        Assert.Equal(
            [
                (
                    ModelLoadNoteKind.UnresolvedMaterial,
                    "The material 'gone' is remapped to dd000000000000000000000000000001, which is not in the project."
                ),
                (
                    ModelLoadNoteKind.UnresolvedMaterial,
                    "'crate.mat' tiles or offsets '_MainTex', which is drawn untiled and unmoved."
                ),
                (
                    ModelLoadNoteKind.SkippedTexture,
                    "'crate.mat' sets '_MetallicGlossMap', whose channels the metallic-roughness material does not read."
                ),
                (
                    ModelLoadNoteKind.MissingFile,
                    "The texture dd000000000000000000000000000002 that 'crate.mat' sets as '_BumpMap' is not in the project."
                ),
                (ModelLoadNoteKind.UnsupportedImage, "The image 'Assets/Textures/rough.tga' is neither PNG nor JPEG."),
                (
                    ModelLoadNoteKind.MissingFile,
                    "'crate.mat' sets a built-in Unity texture as '_EmissionMap', which is not read."
                ),
                (
                    ModelLoadNoteKind.UnresolvedMaterial,
                    "'broken.mat' could not be read: it holds no material; the material 'broken' is the model's own."
                ),
            ],
            result.Report.Notes.Skip(1).Select(note => (note.Kind, note.Message))
        );
        Assert.NotNull(result.Materials[1].BaseColorTexture);
        Assert.Null(result.Materials[1].NormalTexture);
        Assert.Null(result.Materials[1].EmissiveTexture);
    }

    [Fact]
    public async Task A_texture_two_materials_share_is_read_once()
    {
        ModelMeta(remap: Remap(("crate", MatGuid), ("lid", OtherMatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Mat("Assets/Materials/crate.mat", MatGuid, Textures(("_MainTex", BarkGuid)));
        Mat("Assets/Materials/lid.mat", OtherMatGuid, Textures(("_MainTex", BarkGuid)));

        Model result = await ApplyAsync(Model(Material("crate"), Material("lid")));

        Assert.Single(result.Images);
        Assert.Equal(result.Materials[0].BaseColorTexture, result.Materials[1].BaseColorTexture);
    }

    [Fact]
    public async Task A_texture_past_the_image_limits_is_reported_and_left_out()
    {
        ModelMeta(remap: Remap(("crate", MatGuid)));
        Png("Assets/Textures/bark.png", BarkGuid);
        Mat("Assets/Materials/crate.mat", MatGuid, Textures(("_MainTex", BarkGuid)));
        Model model = new() { Materials = [Material("crate")], Images = [new ModelImage { Data = new byte[4] }] };

        Model result = await ApplyAsync(model, new ModelLimits { MaxImages = 1 });

        Assert.Null(result.Materials[0].BaseColorTexture);
        Assert.Single(result.Images);
        Assert.Equal(
            "'bark.png', which 'crate.mat' sets as '_MainTex', is past the model's image limits.",
            Assert.Single(Notes(result, ModelLoadNoteKind.MissingFile))
        );
    }

    [Fact]
    public async Task A_model_outside_a_project_without_a_meta_or_with_nothing_to_change_is_returned_as_it_is()
    {
        _folder.WriteText(
            "loose/box.fbx.meta",
            "fileFormatVersion: 2\nguid: cc000000000000000000000000000002\nModelImporter:\n  materials:\n    materialImportMode: 0\n"
        );
        ModelMeta(remap: Remap(("other", MatGuid)));
        Mat("Assets/Materials/other.mat", MatGuid, Floats(("_Metallic", 1)));
        Model model = Model(Material("crate"));

        Assert.Same(model, await ApplyAsync(model, modelPath: "loose/box.fbx"));
        Assert.Same(model, await ApplyAsync(model, modelPath: "Assets/Models/none.fbx"));
        Assert.Same(model, await ApplyAsync(model));
    }
}
