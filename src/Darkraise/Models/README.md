# Models

`Darkraise.Models` holds 3D models as plain data, the readers that load them and a software renderer that draws them.
It references only .NET and `Darkraise.Imaging` (`FileFormatException`, and for the renderer `PixelBuffer` and the image
codecs); a model's texture images stay encoded until the renderer decodes them.

## Reading a model

```csharp
ModelReaderRegistry readers = ModelReaderRegistry.CreateDefault();
Model model = readers.ReadFile(path);

int triangles = model.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Indices.Length / 3));
string[] skipped = [.. model.Report.Notes.Select(note => $"{note.Kind}: {note.Message}")];
```

`ReadFile` picks the reader by signature, then by extension, and resolves the external files the model names beside
it. `Read` takes an `IByteSource`; give it a `ModelReadOptions.ResolveFile` to reach external files, or each one is
reported missing. `AddModels()` registers the default registry as a singleton.

## The model

- `Model.Nodes` is the hierarchy: each `ModelNode` has a parent (-1 for none), children, a local transform for row
  vectors and an optional mesh. `SceneRoots` lists the shown scene's top nodes; `WorldTransform(node)` composes a
  node's transform with its ancestors'.
- `ModelMesh.Primitives` are triangle lists. `MeshPrimitive` holds positions, and when present normals, tangents, up to
  eight texture coordinate sets and `COLOR_0`, each with one element per position, plus three `uint` indices per
  triangle and a material index (null for the default material). Strips and fans become lists; an unindexed primitive
  gets indices 0 to n-1.
- `ModelMaterial` is metallic-roughness with the glTF defaults. Each `TextureSlot` names a texture and the coordinate
  set it uses; `ModelTexture` names an image and a `TextureSampler`; `ModelImage` holds the encoded bytes, its MIME type
  (from the bytes when they are PNG or JPEG) and, for an external file, its relative URI.
- `Model.Report` lists what was skipped and why: ignored optional extensions, points and lines, skins, animations,
  cameras, morph targets, texture coordinate sets past eight, missing external files and images neither PNG nor JPEG.

## glTF

`GltfReader` reads glTF 2.0 from `.gltf` (buffers and images as base64 data URIs or external files) and `.glb`. It
reads every accessor component type, normalised or not, strides and sparse accessors. `KHR_mesh_quantization` is
supported; any other required extension fails with `UnsupportedModelExtensionException`, which names it.

## OBJ

`ObjReader` reads Wavefront `.obj` (it has no signature, so the extension picks it) with the MTL libraries it names.
Each `o` or `g` statement starts a mesh with a root node of its name, and each material used in it a primitive. Faces
take every corner form (`v`, `v/vt`, `v//vn`, `v/vt/vn`, negative indices count back); a corner of the same position,
texture coordinate and normal is shared, and a primitive keeps texture coordinates, normals or vertex colours (`v x y z
r g b`) only when every corner has them. A convex polygon is fanned and a concave one ear-clipped on its plane, up to
256 corners, past which it is fanned. Texture coordinates turn to glTF's top-left origin. From MTL it reads `Kd`, `d`
or `Tr` (alpha below 1 blends), `Ke` and `map_Kd` (its options skipped), with metallic 0 and roughness 1. A missing
library or texture is reported, not fatal; a library or texture named by an absolute path is looked for by its file
name beside the model. Lines, points and free-form geometry are left out and reported.

## Rendering a model

```csharp
var renderer = new SoftwareRenderer();
using IPreparedModel prepared = renderer.Prepare(model);
ModelCamera camera = ModelCamera.Frame(prepared.Bounds, 1280f / 720);
RenderQuality quality = RenderQuality.For(prepared.TriangleCount, cameraMoving: false);

using PixelBuffer image = PixelBuffer.Allocate(1280, 720, PixelFormat.Bgra8);
renderer.Render(prepared, camera, image, new RenderOptions { Supersampling = quality.Supersampling });
```

`IModelRenderer` (namespace `Darkraise.Models.Rendering`) draws a model with no window. `Prepare` flattens the shown
scene into model space, one copy of a mesh per node that shows it, and decodes the textures; a scene of more than
`SoftwareRenderer.MaxTriangles` (16,777,216) fails with `ModelLimitExceededException`, and a texture that will not decode
or is past `TextureLimits` is drawn without and listed in `IPreparedModel.Report`. `Render` fills the whole `Bgra8`
target, sRGB with straight alpha, behind which `RenderOptions.Background` (transparent by default) shows. A cancelled
frame leaves the target half drawn. `ModelCamera.Frame` places a camera that shows the whole of a bounding box.

`SoftwareRenderer` draws on every core. Vertices are transformed once; triangles are clipped at the near and far planes
and at a guard band around the image, back faces culled unless the material is double-sided, corners snapped to 1/256
pixel, and triangles binned into 64-pixel tiles. Per tile, the nearest triangle wins each pixel centre (the top-left fill
rule on shared edges, ties to the triangle drawn first), and each covered pixel is shaded once. `MASK` materials cut out
in the depth pass; `BLEND` ones are sorted far to near per tile and composited over premultiplied linear colour without
writing depth. `Supersampling = 2` draws 2×2 samples per pixel and averages them in linear light.

Shading interpolates perspective-correctly; texture sampling picks mip levels from each pixel's footprint and applies
the sampler's filters and wrap modes. Base colour and emissive textures are sRGB, the others linear.
`RenderMode.Shaded` lights the metallic-roughness model (Lambert diffuse, GGX specular) with a default rig in view space,
so it turns with the camera: a key light, a fill, a rim light and a sky-to-ground hemisphere, exposed so that a matte
surface facing the camera shows about its base colour. Normal maps use the model's tangents, or tangents generated from
the texture coordinates; occlusion darkens the hemisphere light and emission adds unlit. `RenderMode.Unlit` draws the
base colour alone.

A prepared model keeps its last frame's buffers for the next one, and frames of one model may be drawn on several
threads at once. On the dev host a 2,000,000-triangle model draws at 1280×720 in about 13 ms. `RenderQuality.For` picks
the quality for a frame: 2×2 supersampling when the camera is still; in motion one sample, at half resolution past
2,000,000 triangles. The images of `golden/models` hold the renderer (`RenderGoldenTests`);
`DARKRAISE_MODEL_GOLDENS=record` rewrites them.

## Untrusted input

A read checks every declared size against `ModelLimits` (input and JSON bytes, JSON nesting, nodes, meshes, primitives,
vertices, indices, buffer and image bytes) before the allocation it sizes, and fails only with a
`FileFormatException`: `ModelLimitExceededException` past a limit, `MalformedFileException` for a broken file,
`UnsupportedFormatException` for another glTF version. An OBJ read also checks each pool of positions, texture
coordinates and normals against the vertex limit and the corners of each face against the index limit as it reads
them. A glTF URI resolves only as a relative path: a scheme, a drive or a leading slash is refused before the resolver
is called. A read checks its `CancellationToken` in every loop. Readers
are stateless and safe to call from several threads at once.
