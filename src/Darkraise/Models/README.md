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
- `Model.Skins` lists each `ModelSkin`'s joints (node indices) and inverse bind matrices; a skinned node names its skin,
  and a skinned primitive holds four `JointInfluences` per vertex. `Model.Animations` lists the clips: each
  `AnimationChannel` moves one node's translation, rotation or scale, or its mesh's morph target weights
  (`AnimationPath.Weights`, one value per target per key), through keyed times with step, linear or cubic-spline
  interpolation; a node whose transform a channel moves keeps its parts as a `Rest` `NodeTransform`.
- A `MeshPrimitive`'s `Targets` are its morph targets (blend shapes): each `MorphTarget` holds what weight 1 adds to
  every position, normal and tangent, one delta per vertex, an attribute it does not move being empty. Every primitive
  of a mesh has the same targets in the same order; `ModelMesh.TargetNames` names them when the file does,
  `ModelMesh.Weights` holds their rest weights (empty for all zero) and `TargetIndex(name)` finds one.
- `Model.Report` lists what was skipped and why: ignored optional extensions, points and lines, joint influences past
  the strongest four (`ReducedInfluences`), animation channels of nodes given as a matrix or of weights for a mesh
  without morph targets, cameras, texture coordinate sets past eight, missing external files, images neither PNG nor
  JPEG and material textures with no slot (`SkippedTexture`).

## glTF

`GltfReader` reads glTF 2.0 from `.gltf` (buffers and images as base64 data URIs or external files) and `.glb`. It
reads every accessor component type, normalised or not, strides and sparse accessors. `KHR_mesh_quantization` is
and `KHR_materials_emissive_strength` (multiplied into the emissive factor) are
supported; any other required extension fails with `UnsupportedModelExtensionException`, which names it.

A primitive's `targets` are read as its morph targets (`POSITION`, `NORMAL` and `TANGENT` deltas, sparse accessors
included, which Blender writes for them when asked), `mesh.weights` as the rest weights and `mesh.extras.targetNames`
as the names when it holds one string per target. Every primitive of a mesh must have the same number of targets. An
animation channel of path `weights` is an `AnimationPath.Weights` channel of its node, whose output holds one scalar
per target per key. A node's own `weights`, which glTF lets override its mesh's, are not read.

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

## FBX

`FbxReader` reads binary FBX, versions 7000 to 7999 (32-bit offsets before 7500, 64-bit from it, arrays raw or
zlib-compressed); an ASCII file is refused as unsupported by name. Each `Model` object is a node, its parent the first
model it is connected under. A node's transform is the FBX SDK's, for row vectors `Sp⁻¹ · S · Sp · Soff · Rp⁻¹ ·
Rpost⁻¹ · R · Rpre · Rp · Roff · T`: pivots and offsets always, pre- and post-rotation and the rotation order only when
`RotationActive` is set, as in the SDK. A geometric transform moves the geometry and not the children, so an unnamed
child node carries it and the mesh. The whole model is converted to Y up, Z front and metres from the file's
`GlobalSettings` axes and `UnitScaleFactor`, through an unnamed root node when the conversion is not the identity (a
Blender export in metres needs none); a mirroring conversion rewinds the triangles. Property values a model, material
or texture does not set come from its type's template in `Definitions`.

A `Mesh` geometry's polygons are split as OBJ's are, one primitive per material slot of the model (its `Material`
connections in order). Normals, texture coordinate sets (up to four, past which they are reported), colours and
material slots are read in each mapping mode (`ByPolygonVertex`, `ByVertice`, `ByPolygon`, `AllSame`) and reference
mode (`Direct`, `IndexToDirect`); an index outside its data gives the default value. Texture coordinates turn to a
top-left origin, and colours, which FBX writers store in sRGB, to linear. A geometry two models share is read once.

Materials are read as Blender reads its own exporter's: base colour `DiffuseColor × DiffuseFactor` (a diffuse texture
replaces the colour), roughness `1 − √Shininess / 10`, metalness `ReflectionFactor`, alpha `1 − TransparencyFactor`
or, when that is 0 or 1, `Opacity`, emissive `EmissiveColor × EmissiveFactor`; alpha below 1, or a texture on the
transparency, blends. Textures on the diffuse colour, the normal map or bump, and the emissive colour fill their
slots; any other is reported. A texture's image is its `Video`'s embedded content, or else the file at its relative
path, else its file name beside the model; a missing one is reported. Cameras, lights and curve geometry are reported
and not loaded.

A geometry's `BlendShape` deformers are its mesh's morph targets: one per `BlendShapeChannel`, named as the channel
(without a `Class::` prefix), its rest weight the channel's `DeformPercent` over 100, its deltas those of the channel's
`Shape` (the last, reached at full weight, when it has in-between shapes) given to every vertex made from a control
point the shape lists. Normal deltas are kept when the shape has any that is not zero.

A geometry's `Skin` deformer is a `ModelSkin`: a joint per cluster whose bone is a model, its inverse bind matrix the
cluster's `Transform`, which the file stores in the bone's space (the bone's bind matrix inverted times the mesh's),
although the FBX SDK presents it globally, as Blender reads it. Each control point keeps its strongest four weights,
normalised (`ReducedInfluences` when it had more); a control point no cluster weighs follows the mesh's node, added as
a joint with an identity inverse bind matrix.

Each `AnimationStack` is a clip, named as the stack, starting at 0 at the stack's start. Its layers blend in order: the
first is the base; an override layer moves each value towards its own by its weight (an axis it has no curve for
towards its curve node's default), an additive one adds its value times its weight, or for scale multiplies; a muted
layer is skipped, and when any layer is solo only solo layers count. Curves on `Lcl Translation`, `Lcl Rotation` and
`Lcl Scaling` evaluate as the SDK does: a constant key holds its value (or the next one's), a linear key runs straight,
a cubic key is a Bézier segment along its stored slopes, with its weights when it is weighted, and a TCB key takes its
slopes from tension, continuity and bias. Each animated node is sampled through its whole transform (pivots, pre- and
post-rotation, rotation order) at its keys' times and every 1/30 s where a curve is cubic, and each sample is
decomposed into translation, rotation and scale, which linear channels join; animation of any other property is
reported. Curves on a blend shape channel's `DeformPercent` are sampled at the same times into one linear weights
channel for each node whose mesh has the blend shapes; an additive layer adds its percent times its weight.

## Writing GLB

```csharp
using var output = File.Create(target);
GlbWriteResult result = GlbWriter.Write(model, output);
string[] changed = [.. result.Notes.Select(note => $"{note.Kind}: {note.Message}")];
```

`GlbWriter` (namespace `Darkraise.Models.Gltf`) writes any `Model` as one self-contained GLB: the scene, nodes (a
`Rest` transform as translation, rotation and scale, any other as a matrix), meshes (16-bit indices up to 65,535
vertices, 32-bit past it, morph targets as dense accessors with the rest weights and `extras.targetNames`), materials,
textures with deduplicated samplers, every image embedded, skins and clips, weights channels included. Floats
are written so that `GltfReader` reads each back bit for bit; a node with a `Rest` reads back with `Rest.ToMatrix()` as
its local transform, and skin weights within 1e-6, because the reader divides them by their sum. An emissive colour
above 1 is written through `KHR_materials_emissive_strength` with a power-of-two strength, which keeps it exact.
`ModelExport.WriteGlb` writes a file through a temporary one, so a failed or cancelled write leaves the target as it
was.

What glTF cannot hold is left out and listed in `GlbWriteResult.Notes`: an image neither PNG nor JPEG is converted to
PNG when a codec of `GlbWriteOptions.Codecs` decodes it (`ConvertedImage`), and otherwise its textures' material slots
are left out (`LeftOutImage`), as are those of an image without data and of a texture without an image
(`LeftOutTexture`); a primitive without a triangle, and a mesh left with none (`LeftOutPrimitive`); the channels of a
node given as a matrix, and a clip left with none (`LeftOutAnimation`). A matrix with shear, which glTF forbids, is
written as it is and reported (`NonTrsMatrix`). A normal scale or occlusion strength without its texture, and an
alpha cutoff outside `Mask` mode, are not written: glTF keeps them only where they apply. A model that refers to a part it does not hold, holds NaN or infinity
where JSON needs a number, or needs more than GLB's 4 GiB, is refused with `ArgumentException`.

## Writing FBX

```csharp
PolygonMesh mesh = PolygonMeshFile.Read(path).Mesh;
using var output = File.Create(target);
FbxWriter.Write(mesh, output);
```

`FbxWriter` (namespace `Darkraise.Models.Fbx`) writes one `PolygonMesh` as binary FBX 7400, as game engines and modelling
programs read it: faces with as many corners as they have, normals, every UV and colour layer and the materials by name,
and the empty nodes as children of the mesh with place, turn and scale. The mesh is Z up; the file is Y up, Z to the front
and in metres. Colours go in linear as they are, which suits an engine that takes them for data such as shade; `FbxReader`
takes FBX colours for sRGB and gives other values back. A mesh without normals gets its own by point, marks are left out,
and the same mesh gives the same bytes. A mesh with bones brings its skeleton under an empty node named by
`PolygonSkin.Armature`, the weights and the bind pose; both nodes are turned upright then, and the points stay Z up. Its clips
become takes, one key a frame; `FbxWriter.WriteClip` writes one of them with the skeleton alone. A mesh without clips gives the same
bytes as before there were any.

## Working on a mesh of any faces

```csharp
PolygonMeshFile file = PolygonMeshFile.Read(path);
PolygonMesh mesh = file.Mesh;
foreach (PolygonStep step in file.Steps)
    mesh = step.Run(mesh);

int triangles = mesh.TriangleCount;
Model drawn = mesh.ToModel();
```

`PolygonMesh` (namespace `Darkraise.Models.Polygons`) is a mesh as a modelling tool holds it: metres, Z up, faces of any
number of corners that share points, and UVs, colours and normals for each corner. `PolygonMeshFile` reads and writes it as
JSON, together with steps to do to it. `PolygonFormat.Overview` is the short page that lists the others,
`PolygonFormat.PageOf(name)` gives one of `PolygonFormat.Names`, a page for each step (`Steps`) and some by subject,
`PolygonFormat.Page` all of them, and `PolygonFormat.Example` is a whole small file. A row of numbers may be a list or base64
of little-endian 32-bit values, which rounds nothing. `ToModel()` gives the triangles, Y up, to everything here that takes a
`Model`.

Each step gives a new mesh and leaves the old one as it is:

- `SoftenStep` rounds by Catmull-Clark, with the points on the surface that endless levels would reach. Rims bend along
  themselves and corners of a rim stay; UV layers stay straight at their seams. Normals are dropped.
- `EvenNormalsStep` evens normals out over folds and coarse faces, for the materials it names.
- `ShadeStep` darkens the first colour layer by rays where the mesh stands in its own light; the fourth channel stays.
- `ReduceStep` pulls edges together, the cheapest first, until at most `Triangles` are left. Unlike `Decimator`, which leaves
  borders and seams untouched, it moves rims and seams along themselves and leaves loose pieces out whole where others of their
  material lie close by, so that petals and leaves get small too. The outer size stays, and each material keeps a twelfth
  of what was asked for, as long as the number can be reached so. It never turns a face over nor drops the last face of a
  material: compare `TriangleCount` with what was asked.

`Rounded` is there to match a file that a modelling program made before: the second step then keeps its normals in 16 bits, as
such programs do, and the third reckons the points' normals in single precision and often leaves a card with front and back on
the same points dark in the open, as they do. Leave it out for anything new. The same mesh and steps give the same bytes on
any number of threads. Every type is
`[Experimental("DRMODEL001")]`.

### Making a finished model lighter

```csharp
PolygonMeshFile file = PolygonMeshFile.Read(path);
var work = new PolygonWork(file.Mesh);
foreach (PolygonStep step in file.Steps)
    work.Do(step);

using (FileStream output = File.Create(Path.Combine(folder, "new.fbx")))
    FbxWriter.Write(work.Mesh, output);
BakedPictures pictures = work.Baked!;
File.WriteAllBytes(Path.Combine(folder, "new-colour.png"), pictures.Colour.Span);
File.WriteAllBytes(Path.Combine(folder, "new-normals.png"), pictures.Normals.Span);
```

A mesh file may name a finished model, `"model": "chair.glb"`, in place of points and faces; `PolygonModel.Open` does the same
to any `Model`. All its meshes become one `PolygonMesh`, with the pictures of its materials; `PolygonMeshFile.Notes` tells what
was left out, such as a picture that is not there. `PolygonFormat.ModelExample` is a whole file for the sample. `PolygonWork` runs the steps where one needs what another left behind:

- `SplitStep` cuts one thing out of several that stand in a row; small loose pieces go with the nearest. `TurnStep` turns about
  the up axis, and `PlaceStep` scales to a height and stands the mesh on the floor.
- `WeldStep` joins points that lie close together; `Bare` drops everything but the shape. `MendStep` also closes small holes and
  takes fins, walls inside and loose scraps. `TurnOutStep` turns closed pieces outwards and makes the faces of open ones agree.
- `KeepStep` keeps the mesh under a name, `UnwrapStep` lays it out on one square sheet, and `BakeStep` makes `Baked`: colours,
  a normal map and a mask of what they cover, taken by rays from the kept mesh, the normal map of its materials and its first
  colour layer included; the mesh's own colour layers go. How metallic it is does not count. A mesh without normals gets those of the kept one, with an edge where that has one. The map is
  for tangents as MikkTSpace gives them (`MikkTangents`), which are Unity's; those of `ModelGeometry.ComputeTangents` differ.

### Changing a model with bones

```csharp
PolygonMeshFile file = PolygonMeshFile.Read(path);
var work = new PolygonWork(file.Mesh);
foreach (PolygonStep step in file.Steps)
    work.Do(step);

PolygonSkin skin = work.Mesh.Skin!;
int loose = skin.Unweighted;
using (FileStream output = File.Create(Path.Combine(folder, "new.fbx")))
    FbxWriter.Write(work.Mesh, output);
using (FileStream output = File.Create(Path.Combine(folder, "new.glb")))
    GlbWriter.Write(work.Mesh.ToModel(), output);
```

A model with a skin brings it along as `PolygonMesh.Skin`: the bones, each with its place and turn in the mesh's space, and for
each point up to four with their weights. Every step keeps both right, those above too: a place between points goes with the
bones as they do on the mean. `PolygonFormat.GuardExample` is a whole file for the sample. The steps for it:

- `BonesStep` drops bones with the pieces they carry, merges them into the bone above, renames them, hangs them elsewhere and
  adds new ones. `PoseStep` turns bones, or aims them at a direction, and makes that the new rest. `CutStep` takes out pieces
  by where their UVs lie.
- `MarkStep` names faces by their bones, their material or their UVs. A mark stays with its faces, and other steps ask for it:
  `ReduceStep.Only` and `But`, the softer edges of `SoftenStep.Crease`, and `SmoothStep.Over`.
- `SmoothStep` makes normals that are smooth but for edges over an angle. `BacksStep` gives a face that can be seen from behind
  a twin, looked for by rays in as many poses as are named; a closed piece gets none, nor does a face with a lining of its own.
- `PolygonModelOptions.Apart` keeps each vertex of the file a point of its own, as rules for pieces of a picture need it, until
  a `WeldStep`; `Leave` keeps meshes out.

### Giving a figure bones

```csharp
PolygonMeshFile file = PolygonMeshFile.Read(path);
var work = new PolygonWork(file.Mesh);
foreach (PolygonStep step in file.Steps)
    work.Do(step);

string[] bones = [.. work.Mesh.Skin!.Bones.Select(bone => bone.Name)];
PolygonMesh bent = file.Views[^1].Posed(work.Mesh);
```

`SkeletonStep` takes marks on a picture of a two-legged figure's front, made by a `PolygonView`: neck, head, and on one side or
both shoulder, elbow, wrist, hip, knee, ankle and toe, in dots. Each joint lies in the middle of the figure at its mark; hips,
spine and collar bones are placed between, and fingers get three bones from marks of knuckle and tip on a picture of the hand.
Nothing is guessed from the shape alone: that does not hold for any figure that comes. `WeightsStep` finds the weights, as
Baran and Popović describe it: each place of the skin goes with the bone that has the shortest way to it inside the figure, and heat
spreads that over the skin. `PolygonFormat.RigExample` is a whole file for the sample.

`PolygonView` is a picture of the mesh from any side, with or without perspective: `ModelOf` gives what is drawn and `CameraOf`
the camera for `SoftwareRenderer`. It may show a pose, be framed by some bones or by a part of the mesh's box, and leave out
faces seen from behind, as a game does. `dlender mesh` draws the bones over it when `Bones` is set.

### Giving a figure clips

```csharp
PolygonMeshFile file = PolygonMeshFile.Read(path);
var work = new PolygonWork(file.Mesh);
foreach (PolygonStep step in file.Steps)
    work.Do(step);

ClipCheck check = work.Checks[0];
double strays = check.Standing.Feet.Max(foot => foot.Strays);
for (int clip = 0; clip < work.Mesh.Clips.Count; clip++)
{
    using FileStream output = File.Create(Path.Combine(folder, $"new@{work.Mesh.Clips[clip].Name}.fbx"));
    FbxWriter.WriteClip(work.Mesh, clip, output);
}
```

`PolygonMesh.Clips` holds clips as `PolygonClip`: a name, frames a second, and for each bone that moves its turn and place in every
frame, in the mesh's space. Those of an opened model come along when `PolygonModelOptions.Clips` names them (`"clips": ["*"]` in a
file), each at its own rate; steps that change the bones change them too, and `PoseStep`, `SkeletonStep` and `WeightsStep` refuse a
mesh that has any. `PolygonFormat.TypedExample` is a whole file for the sample, `PolygonFormat.MovedExample` one with a clip from
another figure. The steps for them:

- `ClipStep` takes the clip of a `ClipSource`: `ClipWay.AsItIs` onto the same skeleton frame for frame, `ClipWay.Moved` onto another
  two-legged figure, whatever its bones are called, however it rests and wherever it looks. Which bone is which comes from the usual
  names (`FigureBones`) or from `Bones`. `Loop` closes one that is to run round.
  `ClipStep.Grip` closes the hands of a figure with fingers when a moved clip has none.
- `AnimateStep` makes a clip of a few typed poses (`PoseKey`): shift of the hips, turns, limbs aimed at a direction, feet in
  leg lengths and how far the fingers close. The numbers are shares of the figure, so one file fits every two-legged figure.
  `PoseFoot.Under` brings a foot under its hip joint, for a run on a figure that stands astride.
- `GroundStep` puts the soles on the ground and holds a standing foot where it came down, or for a walk on the spot where it has to
  be at that speed. On the spot it lets one of two feet that slide or are dragged at once wait until the other is down, so that one
  stands, leaves a jump alone, and lets a foot that turns while it stands all through a loop take a step. `Lies` is for a figure that falls.
- `CheckStep` adds a `ClipCheck` to `PolygonWork.Checks`: the seam of a loop, when each foot stands (`StandingMoments`) and how far
  it slides, the depth of the soles, and torn edges.

`FbxWriter.Write` writes all clips as takes beside the mesh and `FbxWriter.WriteClip` one with the skeleton alone, as Unity takes
them for a Generic figure. For a Humanoid it needs `FbxWriter.WriteHumanoidClip`, which puts a speck of skin at each bone (`--humanoid`
beside `--clips` in `dlender mesh`): without it Unity refuses the character's avatar, and makes a wrong one from the file. Each
character gets files of its own, imported with its own avatar (Copy From Other Avatar), so that the feet stand on the ground. `GlbWriter` writes them with the `Model` of `ToModel()`. A `PolygonView` with a `Clip` and
`Moments` draws one picture a moment. A file that was saved in the middle of a movement shows its figure so: `PolygonModelOptions.Bound` opens it as its skin was bound.

A step that cannot be done throws `MalformedFileException`, and one past `PolygonLimits` `ModelLimitExceededException`; both name
the step by its number.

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
writing depth. `Supersampling = 2` draws 2×2 samples per pixel and averages them in linear light; 4 draws 4×4, in
`SoftwareRenderer` alone.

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

`RenderScene.Of(prepared)` exposes what a model the software renderer prepared draws, for another renderer to draw the
same scene: every drawn instance of every primitive in model space, its vertices in parallel arrays, its triangles in
batches sharing a material, and the materials with their decoded textures. On Windows,
`Darkraise.Win32UI.Rendering.Direct3DRenderer` draws it with Direct3D 11 into an offscreen target read back into the
caller's buffer. It prepares through the software renderer, so bounds, triangle count, limits and report are the same,
and its frames agree with the software renderer's within the tolerance row `models/direct3d` (`Direct3DRendererTests`,
on Windows' WARP rasteriser). `TryCreate` returns null without a Direct3D 11 device or shader compiler, and
`ModelRenderers.CreateDefault()` picks it when it can and the software renderer otherwise. It draws one frame at a time
while preparing may run alongside; dispose it after the models it prepared.

## Animating a model

```csharp
ModelAnimation clip = model.Animations[0];
float time = seconds % clip.Duration;
var local = new Matrix4x4[model.Nodes.Count];
var world = new Matrix4x4[model.Nodes.Count];
ModelPose.Sample(model, clip, time, local);
ModelPose.World(model, local, world);
prepared.Pose(world);
```

`ModelPose.Sample` writes each node's local transform at a time: a node the clip moves takes its rest parts with the
moved ones replaced (linear rotations are spherical, the shorter way), and a time outside a channel's keys holds its
first or last key. `World` composes them down the hierarchy. `IPreparedModel.Pose` moves a prepared model to those
transforms: a mesh follows its node, and a skinned primitive is deformed by linear-blend skinning, each joint's matrix
being its inverse bind matrix then its world transform, which replaces the transform of the node holding the mesh.
`Prepare` draws a skinned primitive in the rest pose. `ModelAnimation.FramesPerSecond()` tells a clip's rate, as an FBX file states
it or as its keys lie. `Bounds` stays the rest pose's, and a model with neither skins,
clips nor morph targets ignores `Pose`. Call it between frames, never while one is drawn. `ModelPose.JointMatrices` and
`Deform` do the skinning for a caller of their own.

Morph targets move a primitive before its node or its skin does. `ModelPose.SampleWeights` writes the weights of a
node's mesh at a time: the mesh's rest weights, replaced by the clip's weights channel for that node.
`ModelMorphWeights` holds the weights a model is drawn with, one array per mesh (`Set`, `SetByName` for a target on
every mesh that names it, `FromRest`), and counts its changes in `Version`. `Pose(world, morphs)` applies them on the
CPU in both renderers, to skinned and unskinned meshes alike: each vertex is its own position, normal and tangent plus
every target's delta times its weight, the normals and tangents normalised again; null, or a mesh without weights,
draws the rest weights, as `Pose(world)` does. A pose with the same transforms and the same `Version` as the last
computes nothing, and the Direct3D renderer uploads its vertices only when a pose moved them. Weights are per mesh: two
nodes drawing one mesh share them. `ModelPose.Morph` does the same for a caller's own arrays, and the `Deform` overload
taking source positions and normals skins what `Morph` wrote.

```csharp
ModelMorphWeights morphs = ModelMorphWeights.FromRest(model);
var weights = new float[model.Meshes.Max(mesh => mesh.TargetCount)];
for (int node = 0; node < model.Nodes.Count; node++)
{
    if (model.Nodes[node].Mesh is not int mesh || model.Meshes[mesh].TargetCount == 0)
        continue;
    ModelPose.SampleWeights(model, clip, time, node, weights);
    morphs.Set(mesh, weights.AsSpan(0, model.Meshes[mesh].TargetCount));
}

morphs.SetByName(model, "Smile", 1);
prepared.Pose(world, morphs);
```

The Khronos models of the glTF conformance set hold the sampling to reference poses
that `tools/assets/gltf_conformance.py` computes independently (every node's world transform and the skinned bounds,
eight times per clip, within 1e-4).

Win32UI's `ModelView` does this for a host: it plays `ClipIndex` (the first clip, looping, once a model is set) with
`IsPlaying`, `Loop`, `Speed`, `Time` and `StepFrame` (1/30 s), poses each frame on its worker just before drawing it, and
draws the skeleton over the model with `ShowSkeleton`. `ModelFacts.Bones` counts the distinct joints of every skin.

## Measuring reference pictures

```csharp
ReferencePicture[] pictures =
[
    new("front", "front.png", File.ReadAllBytes(Path.Combine(folder, "front.png")), Turn: 0),
    new("left", "left.png", File.ReadAllBytes(Path.Combine(folder, "left.png")), Turn: 90),
];
ReferenceSet references = ReferenceSet.FromPictures(pictures, height: 1.7);
PictureMeasures measures = PictureMeasures.Of(references);

string[] rows = [.. measures.Views[0].Rows.Select(row => $"{row.Row}: {string.Join(", ", row.Spans)}")];
string[] disagreements = [.. measures.Disagreements];
File.WriteAllText(Path.Combine(folder, "views.json"), references.ToJson());
```

The namespaces `Darkraise.Models.Comparing`, `.Building`, `.Painting` and `.Rigging` measure a figure's reference pictures,
hold a model against them, and build, paint and rig a figure out of a file of plain numbers. Their public types are marked
`[Experimental("DRMODEL001")]` and may still change; a project that uses them sets `NoWarn` for that id. The program
`dlender` (`src/Darkraise.Dlender`, made by `tools/dlender.sh publish` as one file) does the same from a command line; what it
adds is told in [From the command line](#from-the-command-line).

Everything is measured as it is read off a picture, in dots: x from the figure's middle towards its own left, y towards
its back, rows downwards. A `ReferenceView.Turn` says how far the viewer has walked round the figure: 0 is the front, 90
its own left side, 180 its back, 270 its right side. `ReferenceSet.MetresPerDot` and `GroundRow` turn dots into metres,
and `PlaceOf` turns a model's point back into dots.

`ReferenceSet.FromPictures` proposes scale, ground and middles from the pictures and the figure's height; `ToJson` writes
them as a file to correct by hand, which `ReferenceSet.Read` reads. Its `Hash` covers the numbers and the pictures'
bytes, so two results with one hash were measured against the same pictures. `PictureCutout` tells the figure from the
ground: a picture with transparent pixels is taken as it is, of any other the ground is worked out from its border, so
it needs one figure in front of an even ground. A picture stored on its side with a note how to turn it is turned
upright first. What the cut-out gets wrong is mended by a view's `Fill` and `Cut` polygons, and
`LeaveOut` areas are not compared; `PictureZoom.Draw` enlarges a piece with its columns and rows at the edges.

`PictureMeasures.Of` gives each view's box, the stretches of figure in every row and its colours, and
`Disagreements`, a sentence for each thing in which the views contradict each other. Outlines from two opposite sides are
mirror images, so no model fits two opposite pictures better than they fit each other: `Ceiling` is the best mean these
pictures allow.

## Comparing with pictures

```csharp
ReferenceSet references = ReferenceSet.Read(views);
Model model = ModelReaderRegistry.CreateDefault().ReadFile(path);
OutlineComparison outlines = OutlineComparison.Compare(model, references);
MeshFaults faults = MeshFaults.Find(model);

bool looksTheSame = outlines.Mean > 95 && faults.BadEdges == 0;
string[] wrong = [.. outlines.Views.SelectMany(view => view.Faults).Select(fault => fault.ToString())];
using PixelBuffer sheet = ComparisonSheet.Draw(model, references, outlines);
```

`OutlineComparison.Compare` takes a model from anywhere that stands at the origin in metres, up +Y and front +Z. It draws
the model from each view's side and gives `Agreement`, the area model and figure share in percent of the area either
covers, and `Mean` over the views. An `OutlineFault` is a stretch of rows where the model is too wide or too narrow,
with its side, its dots and the part that lies there. What the model covers beyond the picture counts as too wide too,
also when the figure touches the picture's edge; a view's `LeaveOut` may reach out there. Only a picture that ends above
the ground row, such as a bust, cuts its figure off: below it the model does not count down to the ground. `MeshFaults.Find` names open edges, edges with more than two
triangles, neighbours wound against each other (these three are `BadEdges`) and triangles without area, each with its
part and place; points at one place count as one, so a texture seam is no fault. `ComparisonSheet.Draw` puts the
reference, the model in grey and their difference under each other for a look by eye, and `ModelSheet.Draw` shows a model
alone from five sides. `ModelParts` lists a model's parts and takes one out.

An outline does not see everything: a flat face in front of the right silhouette passes. Look at the sheet too.

`PartSpecks.Find` names the small places where one part comes through another at rest, such as the tip of a lock that went
through a collar: it looks at any model from sixteen sides, and each `PartSpeck` tells both parts, the place, its size and the
turn it is seen best from, the largest first. A button that lies whole on a coat is none, and neither is a neck seen between
two locks. A part is a node, so a model of one mesh is taken apart with `ModelPieces.TakeApart` first. Parts whose
material cuts holes into them, as a card of lashes has, are not judged: `NotJudged` names them. It is a list to look at and
not a verdict: in hair some are meant.

## Building a figure

```csharp
FigureFile file = FigureFile.Read(path);
BuiltFigure figure = FigureBuilder.Build(file);
using (FileStream output = File.Create(target))
    GlbWriter.Write(figure.Model, output);

string[] parts = [.. figure.Parts.Select(part => $"{part.Name}: {part.Triangles} triangles")];
double? mean = file.References is { } references ? OutlineComparison.Compare(figure.Model, references).Mean : null;
```

A parts file is JSON that describes a figure as parts, each a shape with a few numbers and changes made to it:
`FigureFormat.Overview` explains it, `FigureFormat.Page(name)` each shape (`loft`, `tube`, `outlines`, `hair`, `melt`,
`grid`), modifier (`bump`, `crease`, `folds`, `pleats`, `gathers`, `lay`, `thickness`, `mirror`) and layer of paint, the
`views` with every key of a view, the bones and the walk, and `FigureFormat.Doll` is a whole small file. These texts are written from the tables the
reader checks a file with, so they name every key there is, and they end in what figures built with them have taught. A head
of `hair` is two or three parts: one all round, whose locks sweep round the head by `flow`, and over it a fringe, a piece of
the round (`arc`) on a hull of its own whose tips `lean` to one side.

The file's `views` may name the reference pictures, in the file or in one of their own, and then `FigureFile.References`
holds them; without pictures it needs `metresPerDot` and `groundRow` alone. A picture or a file of views is looked for from the
folder of the file that names it, or by a whole path of this computer; a path of the network or of a device is refused.

`FigureBuilder.Build` makes one node a part under a root, in metres, and the same file gives the same bytes. A point's
first texture coordinate is its place in its shape, from 0 to 1 round and down it. `BuiltFigure` counts the triangles
and the typed numbers of each part and the share of raw input (`RawShare`): a grid, outlines with hardly more points than
were typed, and what lies on a guide of that kind. Its `Guides` are the parts that others lie on and that are not in the
model. `RoundLog` keeps each round of building in a folder and says whether it is better or worse than the best one
before that had the same pictures and the same things measured; programs that build into one folder at the same time wait for each other there.

### Values with a name, sums and chance

```csharp
var set = new Dictionary<string, string> { ["wide"] = "24" };
for (int seed = 1; seed <= 3; seed++)
{
    set["seed"] = $"{seed}";
    FigureFile file = FigureFile.Read(bytes, name => ByteSource.FromFile(Path.Combine(folder, name)), set);
    using FileStream output = File.Create(Path.Combine(folder, $"bag-{seed}.glb"));
    GlbWriter.Write(FigureBuilder.Build(file).Model, output);
}
```

A parts file and a mesh file may give names to numbers and texts under a key `named`:
`"named": { "wide": 20, "half": "=wide/2", "lean": "=any(-4, 4)", "cloth": "#5A78B8" }`. Elsewhere in the file a text that begins
with `=` is a sum of numbers and names with `+ - * /` and brackets, also as a key that is a number (`"=top+12": [...]`), and a name
alone may stand for a text. It is worked out before the reader looks at the file, so ranges, refusals and the count of typed numbers
are those of the number typed out, and a file without `named` is read as it always was. `any(a, b)` stands in `named` alone and draws
a number between the two from the value called `seed` and from its own name: the same seed gives the same file on every system, and
another name moves no draw. A part's own `"seed"` takes `"=seed"`.

`FigureFile.Read` and `PolygonMeshFile.Read` take other values for the names of a file, as the sample does, and `UsesSeed` says
whether another seed could change anything. A name the file does not have is refused with the nearest, but for `seed`, which is always
there. `Round.Set` keeps what was set beside a round's file, and `RoundLog.Add` takes several rounds at once, all or none. Pages:
`FigureFormat.Page("named")` and `PolygonFormat.PageOf("named")`.

## Painting a figure

```csharp
FigureFile file = FigureFile.Read(path);
BuiltFigure figure = FigurePainter.Paint(file, FigureBuilder.Build(file));
double copied = figure.Sheet!.CopiedShare;

FigureColours colours = FigureColours.Compare(figure.Model, file.References!, file.Face);
bool looksRight = colours.Mean <= FigureBars.Default.Colours && !(colours.Face?.Difference > FigureBars.Default.Face);
string[] wrong = [.. colours.Parts.Take(3).Select(part => part.ToString())];
```

`FigurePainter.Paint` paints a figure whose file has the key `paint` (`FigureFile.IsPainted`). All parts get their colours
from one picture, the sheet, which the GLB brings along: `TextureLayout.Of` takes the surface of any model apart into pieces,
lays them flat and gives every triangle a place of its own. The colours are layers, one over the other on a part's own
colour, each with a page in `FigureFormat`: `ramp`, `spot`, `strands` (a band of them gets torn edges by `ragged`), `line` (a thin
line along typed points, also on a melt), `picture`, `creases` and `table`; most take keys that say where on the part they
are. `paint.shade` darkens the corners where parts meet.

`PaintedSheet` tells how full the sheet is and which share of the surface was copied out of a
picture or a table instead of being said (`CopiedShare`). In a painted figure the model's texture coordinates are its places
on the sheet; a point's place in its shape is in `BuiltFigure.Places`.

`FigureColours.Compare` holds the colours of any model against the pictures, for each part in each view the mean colour of
both under the same dots, as distances in CIELAB; `Parts` begins with the part that is most in the way. With a `FaceBox` the
face is compared by itself: every small field of the picture's face is looked for in the model, so a face without its eyes is
told. `FaceColours.Difference` is what 95 of 100 fields stay under: one eye or a mouth alone can be missing and it still holds,
and in a box with a side under 60 dots both eyes can (`CanTellMarks`), so read `Worst` and look at the face enlarged.
`FigureBars.Default` holds the numbers above which `dlender` says no.

## Rigging a figure

```csharp
FigureFile file = FigureFile.Read(path);
BuiltFigure figure = FigureBuilder.Build(file);
if (file.IsPainted)
    figure = FigurePainter.Paint(file, figure);
if (file.IsRigged)
    figure = FigureRig.Bind(file, figure);
if (file.IsWalking)
    figure = WalkClip.Make(file, figure);

using (FileStream output = File.Create(target))
    GlbWriter.Write(figure.Model, output);
string[] bones = [.. figure.Bones.Select(bone => bone.Name)];
```

`FigureRig.Bind` gives a figure whose file has the key `rig` its bones and one skin, with at most four bones a point; the
figure stands as it did. `WalkClip.Make` adds the clip `walk`, 32 frames on the spot at 30 a second whose last key is the
first again, and sets the body on its lowest point in every frame. The pages `rig`, `bones` and `walk` of `FigureFormat`
explain the keys. Do it in the order of the sample: paint, bones, walk. A part built alone
(`FigureBuilder.Build(file, "arm.L")`) can be rigged, and has no walk.

## Checking a walk

```csharp
Model model = ModelPieces.TakeApart(ModelReaderRegistry.CreateDefault().ReadFile(path));
ModelAnimation clip = model.Animations[0];
MotionFaults faults = MotionFaults.Find(model, clip, metresPerDot: 0.001);

FigureBars bars = FigureBars.Default;
bool walksWell =
    faults.TornEdges == 0 && faults.GroundGap * 1000 <= bars.GroundGap && faults.PokingShare * 100 <= bars.PokingPercent;
string[] through =
[
    .. faults.Poking.Select(meeting => $"{meeting.Part} through {meeting.Other} at {meeting.Time:0.00} s"),
];
using PixelBuffer moments = MotionSheet.Draw(model, clip);
```

`MotionFaults.Find` looks at a clip of any model that stands at the origin in metres, up +Y, in 32 moments, and at the ground
in 64, from its first key on, and at its last key. It names torn edges (more than three times as long as at rest), the lowest and the highest height of the lowest point,
and the parts that poke through: skin that another part hides at rest and that stands outside of it in the clip, with
both parts, the depth, the place and the moment. `Sinking` is told beside them and is no fault by itself: a part that is seen
at rest and lies inside another in the clip, such as a lock in a shoulder. A part is a node, so a model of one mesh is
taken apart into its connected pieces with `ModelPieces.TakeApart` first. `metresPerDot` says what near and far mean; without
pictures take a thousandth of the figure's height. `MotionSheet.Draw` shows eight moments from the front and from its left:
look at them too, because a stiff or odd walk is no fault that can be measured.

## From the command line

`dlender --help` tells the commands in a few lines and `dlender help <command>` the options of one; `dlender format` and
`dlender format mesh` list the pages on the parts file and the mesh file, of which one call prints as many as it names
(`dlender format mesh animate ground views`). Every answer is JSON. For the work of an agent, which pays for what it reads and for
every call:

- `--since <file>` (`look`, `build`, `compare`, `mesh`) keeps the answer in that file and tells only what changed since the one kept
  there; `"same"` names what did not. What is wrong is told every time, changed or not.
- `--set wide=26` (`build`, `mesh`) takes another value for a name of the file and leaves the file as it is.
- `--variant slim:wide=14 --variant broad:wide=26`, or `--seeds 1-8`, makes several things of one file in one call: up to 16 of
  `build`, each in a folder of its own and a round of its own, up to 64 of `mesh`, each with its name behind that of the files. All
  files are put in place, or none. A line on the error output says when one is done.
- `--sheet <file>` (`mesh`) puts the pictures of all views, moments and variants into one PNG of at most 1,900 by 1,900 pixels,
  numbered, with further files for what does not fit; `build` writes `variants.png` by itself, all figures at one scale.
  `PictureSheet` (`Darkraise.Models.Comparing`) makes such a sheet of any pictures.

## Untrusted input

A read checks every declared size against `ModelLimits` (input and JSON bytes, JSON nesting, nodes, meshes, primitives,
vertices, indices, materials, buffer and image bytes) before the allocation it sizes, and fails only with a `FileFormatException`:
`ModelLimitExceededException` past a limit, `MalformedFileException` for a broken file, `UnsupportedFormatException` for
another glTF version or an ASCII or non-7 FBX file. An FBX read also caps its records (`MaxRecords`) and their nesting,
charges every array's declared size to the buffer bytes before it is inflated, and breaks a cycle of parent connections;
an animated node's samples are charged to the buffer bytes before they are made. An OBJ read also checks each pool of
positions, texture coordinates and normals against the vertex limit and the corners of each face against the index limit
as it reads them. A glTF URI resolves only as a relative path: a scheme, a drive or a leading slash is refused before
the resolver is called. A read checks its `CancellationToken` between the records, lines, meshes, nodes, skins and
clips it goes through. What the file repeats, such as a curve that moves many nodes, is read once, and a report holds 1,000
notes at most. Readers are stateless and safe to call from
several threads at once.

A parts file and the pictures it names are held the same way by `BuildLimits`, whose `References` are the
`ReferenceLimits` of the pictures: bytes, nesting, parts, points of a part and of all, cells of a melt, the side of the
painted sheet, views, the pixels and the sides of a picture and polygon points, each checked before memory is taken for it.
The pictures that layers of paint name share the pixels of the views. A part has at most 64 layers and 32 blends of bones,
a figure 256 bones. `named` holds 256 names, a sum 200 characters and brackets 16 deep, and what the sums come out as may not
be larger than a file may be. What is wrong ends in a `FileFormatException` whose message names the place in the file (such as
`parts[2].rows`) and, for an unknown key, the nearest known one; building, comparing and drawing take a `CancellationToken` as
well. The files a parts file names are opened by the caller's function, or by the path overload beside the file, which does
not keep a path inside that folder: give untrusted files to the overload with the function.

A mesh file is held by `PolygonLimits`: 64 MB, 256 MB and 2,000,000 FBX records for a model it names, 1,000,000 points and corners, after rounding too, 8
UV and 4 colour layers, 64 materials and marks, 4,096 nodes, 512 bones, 16 steps, 64 poses, 3 levels, 1,024 rays, and pictures of 8,192 texels a
side. The inside of a figure is held as 16,777,216 cubes at most, which grow for a larger one. A bake and `dlender mesh --picture` open pictures of 268,435,456 pixels together at most (`PolygonMesh.CheckPictures`). Each is checked before memory is taken for it, an error
names its place in the file (`steps[0].levels`) and, for an unknown key or step, the nearest known one, and every step
hears a `CancellationToken`. The model and the pictures it names are looked for from its own folder, which does not keep a path
inside that folder, or by a whole path of this computer; a path of the network or of a device is refused.

A new format's reader implements `IModelReader` and joins a registry passed to the `ModelReaderRegistry`
constructor (`[.. ModelReaderRegistry.CreateDefault().Readers, reader]`); the steps,
tests and checks it needs are in [Adding a format](../../../docs/assets/adding-a-format.md).
