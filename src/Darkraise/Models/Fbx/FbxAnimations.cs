using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Turns FBX animation stacks into clips. A stack's layers are blended in order by their blend mode and weight (the
/// first is the base; an override layer moves towards its value by its weight, an additive one adds it, or for scale
/// multiplies by it; muted layers are skipped, and when any layer is solo only solo layers count). Each animated node is
/// sampled through its full FBX transform at its keys' times, and every 1/30 s between them where a curve is cubic, and
/// each sample is decomposed into translation, rotation and scale, which linear channels join. Curves of a blend shape
/// channel's <c>DeformPercent</c> are sampled the same way into one weights channel for each node whose mesh has the
/// blend shapes. A clip starts at 0 seconds at its stack's start.
/// </summary>
internal sealed class FbxAnimations(
    FbxDocument document,
    ModelBudget budget,
    Action<ModelLoadNoteKind, string> note,
    CancellationToken cancellationToken
)
{
    private const double SampleRate = 30;

    // A held key's value is kept until just before the next key, where the next value starts.
    private const double StepGap = 1e-4;

    // What a channel takes beside its samples: itself, and the heads of its arrays.
    private const long ChannelBytes = 160;

    private static readonly string[] Properties = ["Lcl Translation", "Lcl Rotation", "Lcl Scaling"];

    // One curve node may move many nodes and one curve serve many curve nodes: each is read and charged once.
    private readonly Dictionary<long, FbxCurve?> _curves = [];
    private readonly Dictionary<long, Track> _tracks = [];
    private bool _notedProperty;

    /// <summary>The clips, and the nodes they move.</summary>
    /// <param name="nodeOf">The node index of each model object.</param>
    /// <param name="morphNodes">The nodes whose mesh has blend shapes, with them.</param>
    public (List<ModelAnimation> Clips, HashSet<int> Animated) Build(
        Dictionary<long, int> nodeOf,
        IReadOnlyList<(int Node, FbxMorphs Morphs)> morphNodes
    )
    {
        var clips = new List<ModelAnimation>();
        var animated = new HashSet<int>();
        foreach (FbxObject stack in document.Ordered.Where(item => item.Type == "AnimationStack"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<Layer> layers = ReadLayers(stack, nodeOf);
            if (layers.Count == 0 || layers.All(layer => layer.Tracks.Count == 0 && layer.Shapes.Count == 0))
                continue;
            if (layers.Any(layer => layer.Solo))
                layers = [.. layers.Where(layer => layer.Solo)];
            layers = [.. layers.Where(layer => !layer.Mute)];

            double first = double.MaxValue;
            double last = double.MinValue;
            foreach (
                FbxCurve curve in layers
                    .SelectMany(layer => layer.Tracks.Values)
                    .SelectMany(track => track.Curves)
                    .Concat(layers.SelectMany(layer => layer.Shapes.Values))
            )
            {
                first = Math.Min(first, curve.Times[0]);
                last = Math.Max(last, curve.Times[^1]);
            }

            if (first > last)
                continue;
            double start = stack.Properties.Sets("LocalStart")
                ? stack.Properties.Integer("LocalStart", 0) / FbxCurve.TicksPerSecond
                : first;
            start = Math.Min(start, first);

            var channels = new List<AnimationChannel>();
            HashSet<long> moved = [.. layers.SelectMany(layer => layer.Tracks.Keys).Select(key => key.Model)];
            foreach ((long model, int node) in nodeOf.Where(pair => moved.Contains(pair.Key)).OrderBy(pair => pair.Value))
            {
                cancellationToken.ThrowIfCancellationRequested();
                animated.Add(node);
                channels.AddRange(Sample(document.Objects[model], node, layers, start, last));
            }

            foreach ((int node, FbxMorphs morphs) in morphNodes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (SampleWeights(node, morphs, layers, start, last) is { } weights)
                    channels.Add(weights);
            }

            if (channels.Count > 0)
                clips.Add(
                    new ModelAnimation
                    {
                        Name = stack.Name.Length > 0 ? stack.Name : null,
                        Channels = channels,
                        Rate = document.Rate,
                    }
                );
        }

        return (clips, animated);
    }

    private List<Layer> ReadLayers(FbxObject stack, Dictionary<long, int> nodeOf)
    {
        var layers = new List<Layer>();
        // One that is linked more than once counts once.
        var seen = new HashSet<long>();
        foreach (
            FbxObject layer in document
                .ChildrenOf(stack.Id)
                .Select(link => link.Child)
                .Where(child => child.Type == "AnimationLayer" && seen.Add(child.Id))
        )
        {
            FbxProperties properties = layer.Properties;
            var read = new Layer(
                Math.Clamp((float)properties.Number("Weight", 100) / 100, 0, 1),
                properties.Bool("Mute", false),
                properties.Bool("Solo", false),
                layers.Count == 0 ? BlendMode.Override : (BlendMode)Math.Clamp(properties.Integer("BlendMode", 0), 0, 2),
                properties.Integer("ScaleAccumulationMode", 0) == 1
            );
            foreach (
                FbxObject curveNode in document
                    .ChildrenOf(layer.Id)
                    .Select(link => link.Child)
                    .Where(child => child.Type == "AnimationCurveNode")
            )
            {
                foreach ((FbxObject target, string? property) in document.ParentsOf(curveNode.Id))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (target is { Type: "Deformer", Subclass: "BlendShapeChannel" })
                    {
                        if (property == "DeformPercent" && ShapeCurve(curveNode) is { } curve)
                        {
                            budget.BufferBytes(64);
                            read.Shapes[target.Id] = curve;
                        }

                        continue;
                    }

                    if (target.Type != "Model" || !nodeOf.ContainsKey(target.Id))
                        continue;
                    int path = Array.IndexOf(Properties, property);
                    if (path < 0)
                    {
                        if (!_notedProperty)
                            note(
                                ModelLoadNoteKind.SkippedAnimation,
                                $"Animation of '{ModelNotes.Short(property)}' was not loaded; only translation, rotation and scale are."
                            );
                        _notedProperty = true;
                        continue;
                    }

                    // Any number of layers may hold one curve node, and it may move any number of nodes.
                    budget.BufferBytes(64);
                    read.Tracks[(target.Id, path)] = ReadTrack(curveNode);
                }
            }

            layers.Add(read);
        }

        return layers;
    }

    private FbxCurve? ShapeCurve(FbxObject curveNode) =>
        document
            .ChildrenOf(curveNode.Id)
            .Where(link => link.Child.Type == "AnimationCurve")
            .Select(link => Curve(link.Child))
            .FirstOrDefault(curve => curve is not null);

    private FbxCurve? Curve(FbxObject curve)
    {
        if (_curves.TryGetValue(curve.Id, out FbxCurve? known))
            return known;
        cancellationToken.ThrowIfCancellationRequested();
        // A time, a value, flags, two slopes and two weights a key.
        budget.BufferBytes(FbxCurve.KeysOf(curve.Node) * 32L);
        return _curves[curve.Id] = FbxCurve.Read(curve.Node);
    }

    // One weights channel for a node: every target's percent at the times any of their curves has a key, over 100.
    private AnimationChannel? SampleWeights(int node, FbxMorphs morphs, List<Layer> layers, double start, double end)
    {
        List<FbxCurve> curves =
        [
            .. layers.SelectMany(layer => morphs.Channels.Select(layer.Shapes.GetValueOrDefault).OfType<FbxCurve>()),
        ];
        if (curves.Count == 0)
            return null;
        List<double> times = SampleTimes(curves, start, end);
        int targets = morphs.Channels.Count;
        budget.BufferBytes(ChannelBytes + (times.Count * (4L + (4L * targets))));
        var timeline = new float[times.Count];
        var values = new float[times.Count * targets];
        for (int i = 0; i < times.Count; i++)
        {
            if ((i & 0xFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            timeline[i] = (float)(times[i] - start);
            for (int t = 0; t < targets; t++)
            {
                float percent = morphs.Weights[t] * 100;
                foreach (Layer layer in layers)
                {
                    if (!layer.Shapes.TryGetValue(morphs.Channels[t], out FbxCurve? curve))
                        continue;
                    float layered = curve.Evaluate(times[i]);
                    percent =
                        layer.Mode == BlendMode.Additive
                            ? percent + (layered * layer.Weight)
                            : float.Lerp(percent, layered, layer.Weight);
                }

                values[(i * targets) + t] = percent / 100;
            }
        }

        return Channel(node, AnimationPath.Weights, timeline, values);
    }

    private Track ReadTrack(FbxObject curveNode)
    {
        if (_tracks.TryGetValue(curveNode.Id, out Track? known))
            return known;
        var curves = new FbxCurve?[3];
        foreach ((FbxObject curve, string? property) in document.ChildrenOf(curveNode.Id))
        {
            int axis = property switch
            {
                "d|X" => 0,
                "d|Y" => 1,
                "d|Z" => 2,
                _ => -1,
            };
            if (curve.Type == "AnimationCurve" && axis >= 0)
                curves[axis] = Curve(curve);
        }

        var defaults = new Vector3(
            (float)curveNode.Properties.Number("d|X", 0),
            (float)curveNode.Properties.Number("d|Y", 0),
            (float)curveNode.Properties.Number("d|Z", 0)
        );
        return _tracks[curveNode.Id] = new Track(curves, defaults);
    }

    private IEnumerable<AnimationChannel> Sample(FbxObject model, int node, List<Layer> layers, double start, double end)
    {
        List<double> times = SampleTimes(
            layers
                .SelectMany(layer =>
                    Enumerable.Range(0, Properties.Length).Select(path => layer.Tracks.GetValueOrDefault((model.Id, path)))
                )
                .OfType<Track>()
                .SelectMany(track => track.Curves),
            start,
            end
        );
        budget.BufferBytes((3 * ChannelBytes) + (times.Count * 44L));
        var timeline = new float[times.Count];
        var translations = new float[times.Count * 3];
        var rotations = new float[times.Count * 4];
        var scales = new float[times.Count * 3];
        FbxLocal rest = FbxTransforms.LocalValues(model.Properties);
        Quaternion previous = Quaternion.Identity;
        for (int i = 0; i < times.Count; i++)
        {
            if ((i & 0xFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            double time = times[i];
            var values = new FbxLocal(
                Blend(model.Id, 0, layers, time, rest.Translation),
                Blend(model.Id, 1, layers, time, rest.Rotation),
                Blend(model.Id, 2, layers, time, rest.Scale)
            );
            NodeTransform pose = FbxTransforms.DecomposeLoosely(FbxTransforms.Local(model.Properties, values));
            // Neighbouring samples take the same hemisphere, so linear interpolation turns the short way.
            Quaternion rotation =
                i > 0 && Quaternion.Dot(previous, pose.Rotation) < 0 ? Quaternion.Negate(pose.Rotation) : pose.Rotation;
            previous = rotation;
            timeline[i] = (float)(time - start);
            (translations[3 * i], translations[3 * i + 1], translations[3 * i + 2]) = (
                pose.Translation.X,
                pose.Translation.Y,
                pose.Translation.Z
            );
            (rotations[4 * i], rotations[4 * i + 1], rotations[4 * i + 2], rotations[4 * i + 3]) = (
                rotation.X,
                rotation.Y,
                rotation.Z,
                rotation.W
            );
            (scales[3 * i], scales[3 * i + 1], scales[3 * i + 2]) = (pose.Scale.X, pose.Scale.Y, pose.Scale.Z);
        }

        yield return Channel(node, AnimationPath.Translation, timeline, translations);
        yield return Channel(node, AnimationPath.Rotation, timeline, rotations);
        yield return Channel(node, AnimationPath.Scale, timeline, scales);
    }

    private static AnimationChannel Channel(int node, AnimationPath path, float[] times, float[] values) =>
        new()
        {
            Node = node,
            Path = path,
            Interpolation = AnimationInterpolation.Linear,
            Times = times,
            Values = values,
        };

    // Every key of the curves, the instant a held key's step happens (before the next key, or just after its own
    // when it holds the next value), and a 1/30 s grid where a curve is cubic.
    private List<double> SampleTimes(IEnumerable<FbxCurve> curves, double start, double end)
    {
        FbxCurve[] sampled = [.. curves];
        long keys = sampled.Sum(curve => (long)curve.Times.Count);
        long steps = sampled.Any(curve => curve.HasCubic) ? Math.Max((long)Math.Ceiling((end - start) * SampleRate), 1) : 1;
        long most = 2 + (2 * keys) + (steps - 1);
        budget.BufferBytes(most * sizeof(double));
        ModelBudget.Check(most, Array.MaxLength, "samples of one node");
        var times = new List<double>((int)most) { start, end };
        foreach (FbxCurve curve in sampled)
        {
            for (int key = 0; key < curve.Times.Count; key++)
            {
                HearStop(key);
                Add(curve.Times[key]);
                if (key + 1 < curve.Times.Count && curve.HoldsNext(key))
                    Add(Math.Min(curve.Times[key + 1], curve.Times[key] + StepGap));
                else if (key + 1 < curve.Times.Count && curve.IsHeld(key))
                    Add(Math.Max(curve.Times[key], curve.Times[key + 1] - StepGap));
            }
        }

        for (long step = 1; step < steps; step++)
        {
            HearStop(step);
            Add(start + (step / SampleRate));
        }

        times.Sort();
        int kept = 1;
        for (int i = 1; i < times.Count; i++)
        {
            if (times[i] != times[kept - 1])
                times[kept++] = times[i];
        }

        times.RemoveRange(kept, times.Count - kept);
        return times;

        void Add(double time)
        {
            if (time >= start && time <= end)
                times.Add(time);
        }

        void HearStop(long at)
        {
            if ((at & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static Vector3 Blend(long model, int path, List<Layer> layers, double time, Vector3 value)
    {
        foreach (Layer layer in layers)
        {
            if (!layer.Tracks.TryGetValue((model, path), out Track? track))
                continue;
            Vector3 layered = track.At(time);
            float weight = layer.Weight;
            value = layer.Mode switch
            {
                BlendMode.Additive when path == 2 && !layer.AdditiveScale => value * Vector3.Lerp(Vector3.One, layered, weight),
                BlendMode.Additive => value + layered * weight,
                _ => Vector3.Lerp(value, layered, weight),
            };
        }

        return value;
    }

    private enum BlendMode
    {
        Additive,
        Override,
        OverridePassthrough,
    }

    private sealed record Layer(float Weight, bool Mute, bool Solo, BlendMode Mode, bool AdditiveScale)
    {
        public Dictionary<(long Model, int Path), Track> Tracks { get; } = [];

        /// <summary>The curve of each blend shape channel's <c>DeformPercent</c>, by the channel's id.</summary>
        public Dictionary<long, FbxCurve> Shapes { get; } = [];
    }

    private sealed record Track(FbxCurve?[] Axes, Vector3 Defaults)
    {
        public IEnumerable<FbxCurve> Curves => Axes.OfType<FbxCurve>();

        public Vector3 At(double time) =>
            new(
                Axes[0]?.Evaluate(time) ?? Defaults.X,
                Axes[1]?.Evaluate(time) ?? Defaults.Y,
                Axes[2]?.Evaluate(time) ?? Defaults.Z
            );
    }
}
