# Models

`Darkraise.Models` holds 3D models as plain data and the readers that load them. It references only .NET and
`Darkraise.Imaging` (for `FileFormatException`); a model's texture images stay encoded until an image codec decodes them.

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

## Untrusted input

A read checks every declared size against `ModelLimits` (input and JSON bytes, JSON nesting, nodes, meshes, primitives,
vertices, indices, buffer and image bytes) before the allocation it sizes, and fails only with a
`FileFormatException`: `ModelLimitExceededException` past a limit, `MalformedFileException` for a broken file,
`UnsupportedFormatException` for another glTF version. A URI resolves only as a relative path: a scheme, a drive or a
leading slash is refused before the resolver is called. A read checks its `CancellationToken` in every loop. Readers
are stateless and safe to call from several threads at once.
