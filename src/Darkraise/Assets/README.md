# Assets

`Darkraise.Assets` lists the files of a folder of game assets, renders their thumbnails, exports images, sprites and
models, and reads what a Unity project's `.meta` files say about them. It references only .NET and the rest of core:
the image codecs and SVG seam of `Darkraise.Imaging`, the readers and renderer of `Darkraise.Models` and the decoders
of `Darkraise.Audio`. Every type is in the namespace `Darkraise.Assets`.

## Cataloguing a folder

```csharp
var options = new AssetCatalogOptions { IndexPath = indexPath };
using AssetCatalog catalog = await AssetCatalog.ScanAsync(root, options);
IReadOnlyList<AssetEntry> largest = catalog.Query(
    new AssetQuery
    {
        Kinds = [AssetKind.Image],
        Sort = AssetSort.Dimensions,
        Descending = true,
    }
);
```

`ScanAsync` lists every file under the root on the thread pool, outside the folders of
`AssetCatalogOptions.IgnoredFolderNames` at any depth (`.git`, `node_modules`, `bin` and `obj` by default), and gives each an
`AssetEntry`: its full and relative path (with `/`), its `AssetKind`, its length and modification time, and for an
image a codec or the raw decoder reads, its width and height. Entries are in file name order, then relative path, both without case.

A file's kind comes from its content first. A camera raw comes before the codecs, since most have a TIFF's structure
around a small first picture: it is named by its signature, a DNG by its version tag, and one that is a plain TIFF by
the maker in it and its extension or a directory of a colour filter array. It is an image; a camera raw that
`RawDecoder` reads has the size of its raw picture (0x0 when that cannot be read), and any other the size a codec gives
it, or 0x0 when none reads it. Next comes an image that a codec of `AssetCatalogOptions.Codecs` (the default registry
when null) detects and identifies, then the signatures of DDS, GLB, binary FBX, WAV, Ogg and ID3-tagged MP3. Otherwise
its extension decides: the codecs' extensions, those of camera raws (but `.raw`, `.fff` and `.ori`, which other programs
use too), `.dds` and `.svg` are images, `.gltf`, `.glb`, `.obj` and `.fbx` models, `.wav`, `.ogg` and `.mp3` audio, and
anything else `Other`. A `.obj`, `.gltf` or `.svg` file whose header is binary is `Other`, since a compiled object file
is `.obj` too. A file that cannot be read is classified by its extension.

`Query` filters and orders a snapshot: `Kinds`, `Extensions` (with or without the dot), `Folder` (below the root, at
any depth) and `NameContains` (the file name only), all without case and all of them required; `Sort` by name, size,
date or pixel count, with ties in name order, and `Descending`. It and `FindByGuid` are safe on any thread, and the list
returned does not change when a later scan does. `AssetScanProgress` reports files found, read and to read.

## Opening a catalogue again

```csharp
using AssetCatalog catalog = await AssetCatalog.OpenAsync(root, options);
Show(catalog.Entries);
catalog.Changed += (_, _) => Show(catalog.Entries);
await catalog.RefreshAsync();
catalog.StartWatching();
```

With an `IndexPath`, a file outside the root, the catalogue keeps its entries there, and `OpenAsync` lists what the last scan found
without scanning, so a large folder shows at once (`Show` stands for the host's own update). A catalogue opened without a
usable index (missing, damaged or written for another root) is empty until it is refreshed. `RefreshAsync` scans again, opening only the files whose length or
modification time changed, and writes the index when the entries changed; a cancelled refresh changes nothing.

`StartWatching` keeps the entries up to date from then on: a file added, removed, renamed or changed is listed, dropped
or read again within about `AssetCatalogOptions.WatchDebounce` (300 ms by default). `Changed` is raised on a
thread-pool thread after each change, by a refresh or by the watcher, so a window marshals it to its own thread. `Dispose`
stops watching and writes the index if it is behind; the entries and `Query` keep answering.

## Thumbnails

```csharp
var thumbnails = new ThumbnailService(
    [new ImagePreviewProvider(CodecRegistry.CreateDefault()), new ModelPreviewProvider()],
    new ThumbnailServiceOptions { CacheDirectory = cacheDirectory }
);
ThumbnailResult result = await thumbnails.GetThumbnailAsync(entry, 128, ThumbnailPriority.Visible, cancellationToken);
using PixelBuffer? pixels = result.Pixels;
string? reason = result.FailureReason;
```

`ThumbnailService` renders on the thread pool, at most `MaxConcurrency` at once (half the cores, 1 to 8, by default).
Waiting requests are served `Visible` before `Background`, each in the order asked; cancelling a request, as for an
item that scrolled away, drops it if it is still waiting and ends its task at once either way. A thumbnail is at most
`maxDimension` on its longer side, never scaled up, in `AssetPreview.Format` (8-bit BGRA, premultiplied), and the
caller owns it. Whatever a provider throws for a file, that it cannot be read or decoded or is past a limit, comes back
as `FailureReason`, not as an exception.

With a `CacheDirectory`, such as `ThumbnailServiceOptions.UserCacheDirectory("my-app")` in the user's profile, each
thumbnail up to `MaxCachedDimension` (512) is kept on disk by the entry's path, length and modification time and the
size asked for, so an unchanged file is not decoded again by this service or a later one. Past `CacheSizeLimit` (1 GiB)
the thumbnails used longest ago are deleted.

The providers are asked in order; the first whose `CanPreview` accepts the entry renders it:

- `ImagePreviewProvider` decodes the raster images of a `CodecRegistry`, within `DefaultLimits` (16,384 pixels a side,
  8,192 × 8,192 in all), well below the codecs' own since several decode at once. Of a camera raw that `RawDecoder`
  reads it draws the preview stored in the file, or, when the decoder finds none, what a codec of the registry makes of
  it: the TIFF codec reads a first picture in another form, such as 16-bit grey, and a host's own codec may read more.
  Without either it fails with `UnsupportedFormatException`, because a raw is not developed here. A raw's preview is
  converted to sRGB from the profile it has, such as Adobe RGB; the pixels of every other image are taken as sRGB,
  whatever profile it embeds.
- `SvgPreviewProvider` draws SVG files through a host's `ISvgRasterizer`, or, when it names none, through the framework's
  own (`SvgRasterizer.Default`, `src/Darkraise/Graphics/README.md`).
- `ModelPreviewProvider` reads a model, frames it and renders it shaded on transparent, always `maxDimension` square.
- `AudioPreviewProvider` draws the waveform, a lane per channel (one past two), twice as wide as high, in a mid grey
  that reads on a dark and a light background.

`AddAssets()` registers a singleton `ThumbnailService` with all four, in that order; its `configure` sets the
options, the SVG rasteriser and the audio decoders (a Windows host adds MP3 there). A provider of its own implements
`IAssetPreviewProvider`: it is called concurrently, returns `AssetPreview.Format` pixels scaled down to fit, and throws
`FileFormatException` or `IOException` for a file it cannot preview. `AssetPreview.Scale` averages a region of a
preview down, as for a sprite's thumbnail cut from its sheet.

## Exporting images

```csharp
CodecRegistry codecs = CodecRegistry.CreateDefault();
ImageExport.WritePng(codecs, sheet.Path, 0, Path.Combine(output, "hero-copy.png"));
ImageBatchResult batch = await ImageExport.ExportBatchAsync(codecs, images, Path.Combine(output, "batch"));
```

`ImageExport` writes PNG files. The source is decoded again at its own depth, so the file keeps straight alpha and a
source of more than 8 bits a sample is written at 16. Each file is written beside its target and moved into place: a
failure leaves no partial file, and an existing one is replaced only by a complete one. An SVG file is drawn by the
rasteriser passed, at its intrinsic size up to `SvgMaxSide` (4,096); without one it fails as unreadable.

`ExportBatchAsync` writes the first frame of each entry, one after another off the caller's thread, to its place among
`BatchTargets`: its relative path under the output folder as `name.png`, or `name.ext.png` when another entry of the
folder has the same name. An image that cannot be decoded or written is listed in `Skipped` with its reason; a
cancelled batch stops between files and sets `Cancelled`.

## Cutting a sprite sheet

```csharp
IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellSize(32, 16, new SpriteGrid(16, 16));
string[] targets = [.. cuts.Select((_, i) => Path.Combine(output, SpriteSlicing.SliceFileName("hero", i, cuts.Count)))];
ImageExport.WriteSlices(codecs, sheet.Path, 0, cuts, targets);
```

`SpriteSlicing` returns rectangles in the sheet's pixels, in reading order. A `SpriteGrid` holds the cell size, the
margins kept on each side and the spacing between cells. `ByCellSize` cuts the whole cells that fit; `ByCellCount`
shares the space among a number of columns and rows; `ByGaps` finds each region of pixels with alpha above 0 (eight
neighbours join, overlapping bounds merge, regions smaller than the minimum on both sides are dropped);
`SkipEmpty` drops the cuts with no visible pixel. `SliceFileName` numbers the files `hero_0.png`, padded to the digits
of the last number so they sort in order. `WriteSlices` writes each cut as `WritePng` writes a whole image.

## Exporting a model

```csharp
Model model = ModelReaderRegistry.CreateDefault().ReadFile(modelPath);
IReadOnlyList<EmbeddedTexture> textures = ModelExport.EmbeddedTextures(model, "triangle");
int extracted = ModelExport.WriteTextures(model, textures, Path.Combine(output, "textures"));
GlbWriteResult glb = ModelExport.WriteGlb(model, Path.Combine(output, "triangle.glb"));
```

`EmbeddedTextures` lists the images whose bytes the model file holds (a GLB buffer or a data URI; an image in a
separate file is not one), each named by its image's name or `<model>-<index>`, with its type's extension, characters
a file name cannot hold as `_` and a repeated name numbered ` (2)`, ` (3)`. `WriteTextures` writes their bytes
unchanged. `WriteGlb` writes the model through `GlbWriter` (see the [Models README](../Models/README.md)) to a
temporary file and replaces the target only once the whole file is written. `RenderView` and `WriteViewPng` render a
prepared model from a camera at up to `MaxDimension` (8,192) a side, with the view's mode and wire colour, on
transparent, with no grid and 2×2 supersampling.

## Unity projects

```csharp
AssetEntry texture = catalog.FindByGuid(guid) ?? throw new FileNotFoundException(guid);
UnitySpriteSheet? sprites = UnitySprites.Read(texture.Path, texture.Width, texture.Height);
Model model = UnityMaterials.Apply(readers.ReadFile(modelPath), modelPath, catalog);
```

A folder holding `Assets` and `ProjectSettings/ProjectVersion.txt` is a Unity project, and the catalogue lists the
roots it finds in `UnityProjects` (empty for the root itself). Inside one, the folders of
`UnityIgnoredFolderNames` (`Library`, `Temp`, `Logs`, `UserSettings`) are skipped at the project's root, `.meta` files
are not listed, and each asset's `UnityGuid` is read from its `.meta`. `FindByGuid` finds an asset by it, without case.

`UnitySprites.Read` reads a texture's sprites from its `.meta`: null when there is none or its importer does not make
the texture a sprite; Single and Polygon modes give one sprite, the whole texture. Each `UnitySprite` has its name, its
rectangle measured from the top-left corner, its pivot as a fraction of it from the top-left, and its nine-slice
`SpriteBorder`. A sprite wholly outside the texture is dropped and counted in `DroppedCount`; a `.meta` that cannot be
read gives no sprites and an `Error`.

`UnityMaterials.Apply` gives a model the materials Unity would. With Material Creation Mode None every material is
Unity's default (`DefaultMaterialSource`); a material the model importer's `externalObjects` remaps is read from the
`.mat` file of that GUID; the legacy external-materials mode looks for the `.mat` file by name in `Materials` folders,
beside the model, then up to `Assets`, then anywhere in the project. A `.mat` file overrides only what it sets under the
Standard or URP Lit property names; any other material stays the model's own. What does not resolve is added to the
model's report as `UnresolvedMaterial`, a texture that cannot be read as `MissingFile`. A model outside every project,
without a model importer `.meta`, or with nothing to change is returned as it is.
