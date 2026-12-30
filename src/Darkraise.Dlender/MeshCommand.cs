using System.Diagnostics;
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

    // Past this a set of things for a game is more than one call's worth.
    private const int MostVariants = 64;

    // What is shown of a file without views.
    private static readonly PolygonView Usual = new(Sheets.Usual) { Size = PictureSize };

    public static Answer Run(Arguments arguments, TextWriter progress, CancellationToken cancellationToken)
    {
        MeshOutputs asked = MeshOutputs.Of(arguments);
        string? sheetPath = arguments.Text(Sheets.Option);
        IReadOnlyDictionary<string, string> set = arguments.Set();
        IReadOnlyList<Variant> variants = Variants.Of(arguments, MostVariants);
        arguments.RefuseOthers();
        if (arguments.Files.Count != 1 || arguments.Pictures.Count > 0)
            throw new ArgumentsException("one mesh file is expected: dlender mesh <file>");
        string path = arguments.Files[0];
        if (asked.IsHumanoid && asked.Clips is null)
            throw new ArgumentsException("--humanoid says how the files of --clips are written, and none are asked for");
        CheckPaths([.. asked.All, .. new[] { sheetPath }.OfType<string>()], path);

        // All are read before the first is made, so that one that is wrong costs no work; what they hold is let go again.
        var steps = new Steps();
        (Variant Variant, MeshOutputs Outputs)[] works =
            variants.Count == 0
                ? [(new Variant("", set), asked)]
                : [.. variants.Select(variant => (variant, asked.Of(variant.Name)))];
        byte[] typed = InputFile.ReadAll(path, PolygonLimits.Default.MaxFileBytes);
        PolygonMeshFile? only = null;
        var views = new List<IReadOnlyList<PolygonView>>();
        var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new List<string>();
        foreach ((Variant variant, MeshOutputs outputs) in works)
        {
            PolygonMeshFile file = Read(variant);
            Variants.CheckSeeds(arguments, file.UsesSeed);
            if (outputs.IsBaked && !file.Steps.Any(step => step is BakeStep))
                throw new ArgumentsException(
                    "--colour, --normals and --mask write what the step bake makes, and the file has none"
                );
            // Without any there is one picture, as this view shows it.
            views.Add(file.Views.Count > 0 ? file.Views : [Usual]);
            targets.AddRange(outputs.Targets(file.Views));
            read.UnionWith(file.FilesRead);
            only = works.Length == 1 ? file : null;
        }

        using Sheets? sheets = sheetPath is null
            ? null
            : new Sheets(sheetPath, [.. works.Zip(views, (work, shown) => (work.Variant.Name, shown))]);
        targets.AddRange(sheets?.Files ?? []);
        CheckTargets(targets, read, path);
        steps.Done("read");

        var taken = new HashSet<string>([.. targets, .. read, Path.GetFullPath(path)], StringComparer.OrdinalIgnoreCase);
        using var files = new OutputFiles(null);
        var made = new List<MeshVariantAnswer>();
        MeshAnswer? answer = null;
        int number = 1;
        for (int i = 0; i < works.Length; i++)
        {
            long started = Stopwatch.GetTimestamp();
            (Variant variant, MeshOutputs outputs) = works[i];
            if (only is null && !InputFile.ReadAll(path, PolygonLimits.Default.MaxFileBytes).AsSpan().SequenceEqual(typed))
                throw new IOException($"{path} was changed before all variants were made; start again");
            string prefix = variant.Name.Length == 0 ? "" : variant.Name + Variants.Parts;
            int first = number;
            answer = Variants.In(
                variant,
                () => Make(only ?? Read(variant), outputs, prefix, files, sheets, first, taken, steps, cancellationToken)
            );
            number += views[i].Sum(view => view.ShotNames.Count);
            if (variants.Count == 0)
                continue;
            made.Add(MeshVariantAnswer.Of(variant.Name, answer, Variants.FilesOf(files.Written, prefix)));
            Variants.Tell(progress, i + 1, works.Length, variant.Name, Stopwatch.GetElapsedTime(started).TotalSeconds);
        }

        files.Commit(cancellationToken);
        files.Keep();
        if (answer is not null && variants.Count == 0)
            return answer;
        return new MeshVariantsAnswer
        {
            Ok = true,
            Variants = made,
            Sheet = sheets?.Shown,
            Files = Variants.FilesOf(files.Written, "") is { Count: > 0 } sheetFiles ? sheetFiles : null,
            Steps = steps.Seconds,
        };

        PolygonMeshFile Read(Variant variant) =>
            Variants.In(variant, () => PolygonMeshFile.Read(path, TypedSet.Clips, variant.Set, null, cancellationToken));
    }

    /// <summary>Refuses names that no file can have, and one that is named twice, before anything is read.</summary>
    private static void CheckPaths(IReadOnlyList<string> asked, string path)
    {
        string[] targets = [.. asked.Select(Path.GetFullPath)];
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() < targets.Length)
            throw new ArgumentsException("two of the options that name a file name the same one");
        foreach (string target in targets)
        {
            if (Path.GetDirectoryName(target) is null || Path.GetFileName(target).Length == 0)
                throw new ArgumentsException($"{target} is not the path of a file");
            if (target.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentsException($"{target} is the mesh file itself, which would be lost");
        }
    }

    /// <summary>Refuses files that would be written over each other, or over one that is read.</summary>
    private static void CheckTargets(IReadOnlyList<string> targets, HashSet<string> read, string path)
    {
        if (targets.GroupBy(one => one, StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1) is { } twice)
            throw new ArgumentsException(
                $"{twice.Key} would be written twice: a picture of the views, a further sheet or a file of a variant has the name of another"
            );
        if (targets.Contains(Path.GetFullPath(path), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentsException(
                "a picture of the views, a further sheet or a file of a variant has the name of the mesh file, which would be lost"
            );
        if (targets.FirstOrDefault(read.Contains) is string lost)
            throw new ArgumentsException($"{lost} is a file that is read, which would be lost");
    }

    /// <summary>Does the steps of a file and writes what is asked for of it; <see cref="OutputFiles.Commit"/> is left to the caller.</summary>
    /// <param name="file">The file.</param>
    /// <param name="outputs">What is written.</param>
    /// <param name="prefix">What stands before the name of each file in the answer.</param>
    /// <param name="files">Where the files go.</param>
    /// <param name="sheets">Where the pictures go, or null.</param>
    /// <param name="first">The number of its first picture there.</param>
    /// <param name="taken">The paths that no clip may have; those of its clips come to them.</param>
    /// <param name="steps">How long each step took.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    private static MeshAnswer Make(
        PolygonMeshFile file,
        MeshOutputs outputs,
        string prefix,
        OutputFiles files,
        Sheets? sheets,
        int first,
        HashSet<string> taken,
        Steps steps,
        CancellationToken cancellationToken
    )
    {
        var notes = new List<string>();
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
        string[] clipPaths = outputs.Clips is null ? [] : ClipPaths(outputs.Clips);
        if (outputs.Mesh is not null)
            files.Write(
                prefix + "mesh",
                outputs.Mesh,
                stream => new PolygonMeshFile(mesh, []).Write(stream, null, cancellationToken)
            );
        if (outputs.Fbx is not null)
        {
            files.Write(prefix + "fbx", outputs.Fbx, stream => FbxWriter.Write(mesh, stream, cancellationToken));
            double[] rates = [.. mesh.Clips.Select(clip => clip.Rate).Distinct()];
            if (rates.Length > 1)
                notes.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"fbx: its clips have {string.Join(" and ", rates.Select(rate => rate.ToString("0.###", CultureInfo.InvariantCulture)))} frames a second, and such a file states one rate at the most, so none is in it; --clips writes a file for each"
                    )
                );
        }

        if (outputs.Glb is not null)
            files.Write(prefix + "glb", outputs.Glb, WriteGlb);
        for (int i = 0; i < clipPaths.Length; i++)
        {
            int clip = i;
            files.Write($"{prefix}clips.{mesh.Clips[clip].Name}", clipPaths[clip], stream => WriteClip(clip, stream));
        }

        WriteBaked("colour", outputs.Colour, work.Baked?.Colour);
        WriteBaked("normals", outputs.Normals, work.Baked?.Normals);
        WriteBaked("mask", outputs.Mask, work.Baked?.Mask);
        steps.Done("write");
        if (outputs.Picture is not null || sheets is not null)
        {
            mesh.CheckPictures(cancellationToken: cancellationToken);
            if (file.Views.Count == 0)
            {
                using IPreparedModel shown = Prepare(Usual.ModelOf(mesh, cancellationToken));
                using PixelBuffer picture = Draw(
                    shown,
                    ModelCamera.Frame(shown.Bounds, 1),
                    PictureSize,
                    false,
                    false,
                    cancellationToken
                );
                if (outputs.Picture is not null)
                    files.WritePicture(prefix + "picture", outputs.Picture, picture, cancellationToken);
                sheets?.Show(first, picture, files, cancellationToken);
            }

            // Those that show the same model, in one pose, take it ready from the first.
            List<PolygonView> left = [.. file.Views];
            while (left.Count > 0)
            {
                PolygonView like = left[0];
                Model model = like.ModelOf(mesh, cancellationToken);
                using IPreparedModel shown = Prepare(model);
                foreach (PolygonView view in left.Where(like.ShowsTheSameAs))
                {
                    // On a sheet they stand in the order of the file.
                    int number = first + file.Views.TakeWhile(other => other != view).Sum(other => other.ShotNames.Count);
                    foreach (PolygonShot shot in view.Shots(mesh, model, cancellationToken))
                    {
                        if (!shot.World.IsEmpty)
                            shown.Pose(shot.World.Span);
                        using PixelBuffer picture = Draw(shown, shot.Camera, view.Size, view.Flat, view.Clear, cancellationToken);
                        if (view.Bones && shot.Skin is PolygonSkin skin)
                            BoneLines.Draw(picture, shot.Camera, skin, cancellationToken);
                        if (outputs.Picture is not null)
                            files.WritePicture(
                                $"{prefix}picture.{shot.Name}",
                                outputs.PictureOf(shot.Name),
                                picture,
                                cancellationToken
                            );
                        sheets?.Show(number++, picture, files, cancellationToken);
                    }
                }

                left.RemoveAll(like.ShowsTheSameAs);
            }

            steps.Done("picture");
        }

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
            Size = to - from,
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

        void WriteClip(int clip, Stream stream)
        {
            if (outputs.IsHumanoid)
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
                files.Write(prefix + name, path, stream => stream.Write(bytes.Span));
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

    internal static Raw Place(Vector3 v) =>
        new(string.Create(CultureInfo.InvariantCulture, $"[{v.X:0.######}, {v.Y:0.######}, {v.Z:0.######}]"));
}
