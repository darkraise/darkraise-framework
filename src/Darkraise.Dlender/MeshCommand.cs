using System.Globalization;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;

namespace Darkraise.Dlender;

/// <summary><c>dlender mesh</c>: does the steps of a mesh file and writes the mesh where it is asked for.</summary>
internal static class MeshCommand
{
    private const int PictureSize = 640;

    // So many things that were left out are told one by one.
    private const int MostNotes = 8;

    public static MeshAnswer Run(Arguments arguments, CancellationToken cancellationToken)
    {
        string? meshPath = arguments.Text("--out-mesh");
        string? fbxPath = arguments.Text("--fbx");
        string? glbPath = arguments.Text("--glb");
        string? clipsPath = arguments.Text("--clips");
        bool isHumanoid = arguments.Flag("--humanoid");
        string? picturePath = arguments.Text("--picture");
        string? sheetPath = arguments.Text(Sheets.Option);
        string? colourPath = arguments.Text("--colour");
        string? normalsPath = arguments.Text("--normals");
        string? maskPath = arguments.Text("--mask");
        IReadOnlyDictionary<string, string> set = arguments.Set();
        arguments.RefuseOthers();
        if (arguments.Files.Count != 1 || arguments.Pictures.Count > 0)
            throw new ArgumentsException("one mesh file is expected: dlender mesh <file>");
        if (isHumanoid && clipsPath is null)
            throw new ArgumentsException("--humanoid says how the files of --clips are written, and none are asked for");
        string?[] asked = [meshPath, fbxPath, glbPath, clipsPath, picturePath, sheetPath, colourPath, normalsPath, maskPath];
        string[] targets = [.. asked.OfType<string>().Select(Path.GetFullPath)];
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() < targets.Length)
            throw new ArgumentsException("two of the options that name a file name the same one");
        foreach (string target in targets)
        {
            if (Path.GetDirectoryName(target) is null || Path.GetFileName(target).Length == 0)
                throw new ArgumentsException($"{target} is not the path of a file");
            if (target.Equals(Path.GetFullPath(arguments.Files[0]), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentsException($"{target} is the mesh file itself, which would be lost");
        }

        var steps = new Steps();
        var notes = new List<string>();
        PolygonMeshFile file = PolygonMeshFile.Read(arguments.Files[0], TypedSet.Clips, set, null, cancellationToken);
        // It names those of the clips, and is none itself.
        targets = [.. targets.Where(target => clipsPath is null || target != Path.GetFullPath(clipsPath))];
        // Without any there is one picture, as this view shows it.
        IReadOnlyList<PolygonView> views =
            file.Views.Count > 0 ? file.Views : [new PolygonView("picture") { Size = PictureSize }];
        using Sheets? sheets = sheetPath is null ? null : new Sheets(sheetPath, views);
        if (picturePath is not null && file.Views.Count > 0)
            targets =
            [
                .. targets.Except([Path.GetFullPath(picturePath)]),
                .. file.Views.SelectMany(view => view.ShotNames).Select(ViewPath),
            ];
        if (sheets is not null)
            targets = [.. targets, .. sheets.Files.Skip(1)];
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() < targets.Length)
            throw new ArgumentsException(
                "a picture of the views, or a further sheet, has the name of another file that is written"
            );
        if (targets.Contains(Path.GetFullPath(arguments.Files[0]), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentsException(
                "a picture of the views, or a further sheet, has the name of the mesh file, which would be lost"
            );

        foreach (string read in file.FilesRead)
        {
            if (targets.Contains(read, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentsException($"{read} is a file that is read, which would be lost");
        }

        if ((colourPath ?? normalsPath ?? maskPath) is not null && !file.Steps.Any(step => step is BakeStep))
            throw new ArgumentsException("--colour, --normals and --mask write what the step bake makes, and the file has none");

        var toldBefore = new HashSet<string>(StringComparer.Ordinal);
        AddNotes(file.Notes);
        var work = new PolygonWork(file.Mesh);
        steps.Done("read");
        foreach (PolygonStep step in file.Steps)
        {
            PolygonMesh before = work.Mesh;
            work.Do(step, cancellationToken);
            steps.Done(step.Name);
            if (step is ReduceStep reduce && reduce.Most(before) is int most && work.Mesh.TriangleCount > most)
                notes.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"reduce stopped at {work.Mesh.TriangleCount} triangles, {most} were asked for: fewer would turn a face over, close a tube, take the last piece of a material or move a line that three faces share"
                    )
                );
        }

        // What a step did to the mesh is told whole, however much it is: a motion that was lost is one of these.
        notes.AddRange(work.Notes.Distinct(StringComparer.Ordinal));
        PolygonMesh mesh = work.Mesh;
        PolygonMeasures measures = PolygonMeasures.Of(mesh, cancellationToken);
        steps.Done("measure");
        string[] clipPaths = clipsPath is null ? [] : ClipPaths(clipsPath);
        using var files = new OutputFiles(null);
        if (meshPath is not null)
            files.Write("mesh", meshPath, stream => new PolygonMeshFile(mesh, []).Write(stream, null, cancellationToken));
        if (fbxPath is not null)
        {
            files.Write("fbx", fbxPath, stream => FbxWriter.Write(mesh, stream, cancellationToken));
            double[] rates = [.. mesh.Clips.Select(clip => clip.Rate).Distinct()];
            if (rates.Length > 1)
                notes.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"fbx: its clips have {string.Join(" and ", rates.Select(rate => rate.ToString("0.###", CultureInfo.InvariantCulture)))} frames a second, and such a file states one rate at the most, so none is in it; --clips writes a file for each"
                    )
                );
        }

        if (glbPath is not null)
            files.Write("glb", glbPath, WriteGlb);
        for (int i = 0; i < clipPaths.Length; i++)
        {
            int clip = i;
            files.Write($"clips.{mesh.Clips[clip].Name}", clipPaths[clip], stream => WriteClip(clip, stream));
        }

        WriteBaked("colour", colourPath, work.Baked?.Colour);
        WriteBaked("normals", normalsPath, work.Baked?.Normals);
        WriteBaked("mask", maskPath, work.Baked?.Mask);
        steps.Done("write");
        if ((picturePath ?? sheetPath) is not null)
        {
            mesh.CheckPictures(cancellationToken: cancellationToken);
            if (file.Views.Count == 0)
            {
                using IPreparedModel shown = Prepare(views[0].ModelOf(mesh, cancellationToken));
                using PixelBuffer picture = Draw(
                    shown,
                    ModelCamera.Frame(shown.Bounds, 1),
                    PictureSize,
                    false,
                    false,
                    cancellationToken
                );
                if (picturePath is not null)
                    files.WritePicture("picture", picturePath, picture, cancellationToken);
                sheets?.Show(1, picture, files, cancellationToken);
            }

            // Those that show the same model, in one pose, take it ready from the first.
            List<PolygonView> left = [.. file.Views];
            while (left.Count > 0)
            {
                PolygonView first = left[0];
                Model model = first.ModelOf(mesh, cancellationToken);
                using IPreparedModel shown = Prepare(model);
                foreach (PolygonView view in left.Where(first.ShowsTheSameAs))
                {
                    // On a sheet they stand in the order of the file.
                    int number = 1 + file.Views.TakeWhile(other => other != view).Sum(other => other.ShotNames.Count);
                    foreach (PolygonShot shot in view.Shots(mesh, model, cancellationToken))
                    {
                        if (!shot.World.IsEmpty)
                            shown.Pose(shot.World.Span);
                        using PixelBuffer picture = Draw(shown, shot.Camera, view.Size, view.Flat, view.Clear, cancellationToken);
                        if (view.Bones && shot.Skin is PolygonSkin skin)
                            BoneLines.Draw(picture, shot.Camera, skin, cancellationToken);
                        if (picturePath is not null)
                            files.WritePicture($"picture.{shot.Name}", ViewPath(shot.Name), picture, cancellationToken);
                        sheets?.Show(number++, picture, files, cancellationToken);
                    }
                }

                left.RemoveAll(first.ShowsTheSameAs);
            }

            steps.Done("picture");
        }

        files.Commit(cancellationToken);
        files.Keep();
        (Vector3 from, Vector3 to) = BoundsOf(mesh);
        return new MeshAnswer
        {
            Ok = true,
            Name = mesh.Name,
            Points = mesh.Points.Length,
            Faces = mesh.Sizes.Length,
            Triangles = mesh.TriangleCount,
            From = Place(from),
            To = Place(to),
            Edges = measures.Edges,
            OpenEdges = measures.OpenEdges,
            Inward = Math.Round(measures.Inward, 6),
            Materials = FacesOf(mesh),
            Nodes = [.. mesh.Nodes.Select(node => node.Name)],
            Bones = mesh.Skin is null ? null : [.. mesh.Skin.Bones.Select(bone => bone.Name)],
            Unweighted = mesh.Skin?.Unweighted,
            Clips =
                mesh.Clips.Count == 0
                    ? null
                    : [.. mesh.Clips.Select(clip => new ClipAnswer(clip.Name, Math.Round(clip.Seconds, 3), clip.Frames))],
            Checks = work.Checks.Count == 0 ? null : [.. work.Checks.Select(CheckAnswer.Of)],
            Carried = work.Carried?.ToDictionary(bone => bone.Key, bone => Math.Round(bone.Value, 3)),
            Sheet = sheets?.Shown,
            Files = files.Written,
            Steps = steps.Seconds,
            Notes = notes.Count > 0 ? notes : null,
        };

        // What is left out is left out in every pose: once is enough.
        IPreparedModel Prepare(Model model)
        {
            IPreparedModel shown = new SoftwareRenderer().Prepare(model, cancellationToken);
            string[] told = [.. shown.Report.Notes.Select(note => note.Message).Where(note => !toldBefore.Contains(note))];
            AddNotes(told);
            toldBefore.UnionWith(told);
            return shown;
        }

        // One file a clip, named as Unity finds it for a figure: <file>@<clip>.fbx. Only the steps tell which clips there are.
        string[] ClipPaths(string given)
        {
            if (mesh.Clips.Count == 0)
                throw new ArgumentsException("--clips writes a file for each clip, and the mesh has none");
            string path = Path.GetFullPath(given);
            var taken = new HashSet<string>(targets, StringComparer.OrdinalIgnoreCase);
            taken.UnionWith(file.FilesRead);
            taken.Add(Path.GetFullPath(arguments.Files[0]));
            var paths = new List<string>();
            foreach (PolygonClip clip in mesh.Clips)
            {
                if (!OutputFiles.CanBeNamed(clip.Name))
                    throw new ArgumentsException(
                        $"--clips: no file can be named after the clip '{clip.Name}'; the step clip takes it under another name, as \"as\" says"
                    );
                string name = $"{Path.GetFileNameWithoutExtension(path)}@{clip.Name}{Path.GetExtension(path)}";
                string target = Path.Combine(Path.GetDirectoryName(path)!, name);
                paths.Add(
                    taken.Add(target)
                        ? target
                        : throw new ArgumentsException($"--clips: {target} is a file that is read, or written for something else")
                );
            }

            return [.. paths];
        }

        string ViewPath(string shot)
        {
            string path = Path.GetFullPath(picturePath);
            string name = $"{Path.GetFileNameWithoutExtension(path)}-{shot}{Path.GetExtension(path)}";
            return Path.Combine(Path.GetDirectoryName(path)!, name);
        }

        void WriteClip(int clip, Stream stream)
        {
            if (isHumanoid)
                FbxWriter.WriteHumanoidClip(mesh, clip, stream, cancellationToken);
            else
                FbxWriter.WriteClip(mesh, clip, stream, cancellationToken);
        }

        void WriteGlb(Stream stream)
        {
            GlbWriteResult written = GlbWriter.Write(mesh.ToSharedModel(cancellationToken), stream, null, cancellationToken);
            AddNotes([.. written.Notes.Select(note => $"glb: {note.Message}")]);
            if (mesh.Colours.Count > 1)
                notes.Add($"glb: it takes one layer of colours, so '{mesh.Colours[0].Name}' alone is in it");
        }

        void AddNotes(IReadOnlyList<string> leftOut)
        {
            notes.AddRange(leftOut.Take(MostNotes));
            if (leftOut.Count > MostNotes)
                notes.Add(string.Create(CultureInfo.InvariantCulture, $"and {leftOut.Count - MostNotes} more were left out"));
        }

        void WriteBaked(string name, string? path, ReadOnlyMemory<byte>? picture)
        {
            if (path is not null && picture is ReadOnlyMemory<byte> bytes)
                files.Write(name, path, stream => stream.Write(bytes.Span));
        }
    }

    private static PixelBuffer Draw(
        IPreparedModel shown,
        ModelCamera camera,
        int size,
        bool flat,
        bool clear,
        CancellationToken cancellationToken
    )
    {
        PixelBuffer picture = PixelBuffer.Allocate(size, size, PixelFormat.Bgra8);
        try
        {
            var options = new RenderOptions
            {
                // Past this the picture has dots enough, and four times as many would take gigabytes.
                Supersampling = size <= 2048 ? 4 : 2,
                Background = clear ? default : new RenderColor(236, 236, 238, 255),
                Mode = flat ? RenderMode.Unlit : RenderMode.Shaded,
                Lighting = FigureColours.Light,
            };
            new SoftwareRenderer().Render(shown, camera, picture, options, cancellationToken);
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    private static Dictionary<string, int> FacesOf(PolygonMesh mesh)
    {
        int[] faces = new int[mesh.Materials.Count];
        if (mesh.FaceMaterials.Length == 0)
            faces[0] = mesh.Sizes.Length;
        foreach (int material in mesh.FaceMaterials.Span)
            faces[material]++;
        return mesh.Materials.Zip(faces).ToDictionary(pair => pair.First.Name, pair => pair.Second);
    }

    private static (Vector3 From, Vector3 To) BoundsOf(PolygonMesh mesh)
    {
        (Vector3 from, Vector3 to) = (mesh.Points.Span[0], mesh.Points.Span[0]);
        foreach (Vector3 point in mesh.Points.Span)
            (from, to) = (Vector3.Min(from, point), Vector3.Max(to, point));
        return (from, to);
    }

    private static Raw Place(Vector3 v) =>
        new(string.Create(CultureInfo.InvariantCulture, $"[{v.X:0.######}, {v.Y:0.######}, {v.Z:0.######}]"));
}
