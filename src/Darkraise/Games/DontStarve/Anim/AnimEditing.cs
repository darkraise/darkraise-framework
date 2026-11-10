namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim.Render;

/// <summary>
/// Edits of a decoded anim.bin. Each method returns null when applied or the refusal text, and a refused call changes
/// nothing. A null symbol source leaves the stored bounds of changed frames as they were.
/// </summary>
public static partial class AnimEditing
{
    // --- elements ---

    /// <summary>Puts the symbol in front (index 0) at the origin with an identity matrix, on a layer named like the symbol.</summary>
    public static string? AddElement(
        AnimFile f,
        Animation v,
        int frame,
        uint symbolHash,
        string? symbolName,
        uint firstSymbolFrame,
        IAnimSymbolSource? symbols
    )
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        var target = FrameAt(v, frame);
        string? name = symbolName?.Trim();
        if (name is { Length: 0 })
            throw new ArgumentException("A symbol name cannot be blank.", nameof(symbolName));
        if (name is not null)
        {
            if (CheckNewName(f, name) is { } refusal)
                return refusal;
            Introduce(f, name);
        }
        target.Elements.Insert(0, new AnimElement(symbolHash, firstSymbolFrame, symbolHash, 1, 0, 0, 1, 0, 0, 0));
        FinishReordered(target, symbols);
        return null;
    }

    /// <summary>Removes the listed elements; the name table is never touched.</summary>
    public static string? RemoveElements(
        AnimFile f,
        Animation v,
        int frame,
        IReadOnlyList<int> elements,
        IAnimSymbolSource? symbols
    )
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(elements);
        var target = FrameAt(v, frame);
        int[] chosen = SortedDistinct(elements, target.Elements.Count, nameof(elements));
        if (chosen.Length == 0)
            return null;
        for (int i = chosen.Length - 1; i >= 0; i--)
            target.Elements.RemoveAt(chosen[i]);
        FinishReordered(target, symbols);
        return null;
    }

    /// <summary>Moves the element so that its final index is <paramref name="newIndex"/>.</summary>
    public static string? MoveElement(Animation v, int frame, int element, int newIndex, IAnimSymbolSource? symbols)
    {
        ArgumentNullException.ThrowIfNull(v);
        var target = FrameAt(v, frame);
        CheckElement(target, element, nameof(element));
        CheckElement(target, newIndex, nameof(newIndex));
        if (element == newIndex)
            return null;
        var moving = target.Elements[element];
        target.Elements.RemoveAt(element);
        target.Elements.Insert(newIndex, moving);
        FinishReordered(target, symbols);
        return null;
    }

    /// <summary>Stores <paramref name="value"/> in place of the element, keeping the stored element's z.</summary>
    public static string? SetElement(Animation v, int frame, int element, AnimElement value, IAnimSymbolSource? symbols)
    {
        ArgumentNullException.ThrowIfNull(v);
        var target = FrameAt(v, frame);
        CheckElement(target, element, nameof(element));
        target.Elements[element] = value with { Z = target.Elements[element].Z };
        AnimFrameBounds.Refresh(target, symbols, keepStoredWhenUnresolved: true);
        return null;
    }

    /// <summary>Premultiplies each distinct target's matrix by <paramref name="op"/> once; z and every other element keep their bits.</summary>
    public static string? TransformElements(
        Animation v,
        IReadOnlyList<(int Frame, int Element)> targets,
        AnimAffine op,
        IAnimSymbolSource? symbols
    )
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(targets);
        foreach (var (frame, element) in targets)
            CheckElement(FrameAt(v, frame), element, nameof(targets));
        var done = new HashSet<(int, int)>();
        var touched = new List<AnimFrame>();
        foreach (var (frame, element) in targets)
        {
            if (!done.Add((frame, element)))
                continue;
            var target = v.Frames[frame];
            target.Elements[element] = AnimMatrix.Apply(target.Elements[element], op);
            if (!touched.Contains(target))
                touched.Add(target);
        }
        foreach (var target in touched)
            AnimFrameBounds.Refresh(target, symbols, keepStoredWhenUnresolved: true);
        return null;
    }

    /// <summary>Inserts a copy of each listed element directly in front of its source.</summary>
    public static string? DuplicateElements(Animation v, int frame, IReadOnlyList<int> elements, IAnimSymbolSource? symbols)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(elements);
        var target = FrameAt(v, frame);
        int[] chosen = SortedDistinct(elements, target.Elements.Count, nameof(elements));
        if (chosen.Length == 0)
            return null;
        for (int i = chosen.Length - 1; i >= 0; i--)
            target.Elements.Insert(chosen[i], target.Elements[chosen[i]]);
        FinishReordered(target, symbols);
        return null;
    }

    // --- frames ---

    /// <summary>Inserts an empty frame at <paramref name="after"/> + 1; -1 inserts at the start.</summary>
    public static string? InsertFrame(Animation v, int after)
    {
        ArgumentNullException.ThrowIfNull(v);
        if (after < -1 || after >= v.Frames.Count)
            throw new ArgumentOutOfRangeException(nameof(after), after, "No frame has this index.");
        v.Frames.Insert(after + 1, new AnimFrame());
        return null;
    }

    /// <summary>Puts a copy of each listed frame directly after its source; the copy gets Klei z and keeps the source's bounds.</summary>
    public static string? DuplicateFrames(Animation v, IReadOnlyList<int> frames)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(frames);
        int[] chosen = SortedDistinct(frames, v.Frames.Count, nameof(frames));
        for (int i = chosen.Length - 1; i >= 0; i--)
        {
            var copy = CloneFrame(v.Frames[chosen[i]]);
            AnimFrameBounds.ApplyKleiZ(copy);
            v.Frames.Insert(chosen[i] + 1, copy);
        }
        return null;
    }

    public static string? DeleteFrames(Animation v, IReadOnlyList<int> frames)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(frames);
        int[] chosen = SortedDistinct(frames, v.Frames.Count, nameof(frames));
        if (chosen.Length == 0)
            return null;
        if (chosen.Length >= v.Frames.Count)
            return "An animation needs at least one frame.";
        for (int i = chosen.Length - 1; i >= 0; i--)
            v.Frames.RemoveAt(chosen[i]);
        return null;
    }

    /// <summary>
    /// Moves the selected frames by <paramref name="delta"/>, clamped so the selection stays inside the animation; the
    /// unselected frames fill the other positions in their original order.
    /// </summary>
    public static string? MoveFrames(Animation v, IReadOnlyList<int> frames, int delta)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(frames);
        int count = v.Frames.Count;
        int[] chosen = SortedDistinct(frames, count, nameof(frames));
        if (chosen.Length == 0)
            return null;
        int shift = Math.Clamp(delta, -chosen[0], count - 1 - chosen[^1]);
        if (shift == 0)
            return null;
        var placed = new AnimFrame?[count];
        var selected = new bool[count];
        foreach (int s in chosen)
        {
            placed[s + shift] = v.Frames[s];
            selected[s] = true;
        }
        int slot = 0;
        for (int i = 0; i < count; i++)
        {
            if (selected[i])
                continue;
            while (placed[slot] is not null)
                slot++;
            placed[slot] = v.Frames[i];
        }
        v.Frames.Clear();
        v.Frames.AddRange(placed!);
        return null;
    }

    public static string? SetFrameRate(Animation v, float rate)
    {
        ArgumentNullException.ThrowIfNull(v);
        if (!(rate >= 1 && rate <= 120))
            return "Frame rate must be between 1 and 120.";
        v.FrameRate = rate;
        return null;
    }

    // --- events ---

    /// <summary>Adds the event's hash to the frame and its name to the table; a hash the frame already holds is ignored.</summary>
    public static string? AddEvent(AnimFile f, Animation v, int frame, string name)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(name);
        var target = FrameAt(v, frame);
        string trimmed = name.Trim();
        if (trimmed.Length == 0)
            throw new ArgumentException("An event name cannot be blank.", nameof(name));
        if (CheckNewName(f, trimmed) is { } refusal)
            return refusal;
        uint hash = KleiHash.Of(trimmed);
        if (target.Events.Contains(hash))
            return null;
        Introduce(f, trimmed);
        target.Events.Add(hash);
        return null;
    }

    /// <summary>Removes every occurrence of the hash from the frame; the name stays in the table (spec R9).</summary>
    public static string? RemoveEvent(AnimFile f, Animation v, int frame, uint hash)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        FrameAt(v, frame).Events.RemoveAll(e => e == hash);
        return null;
    }

    // --- bounds, names, matching ---

    /// <summary>Remeasures every frame and returns how many still hold an element the source cannot resolve.</summary>
    public static int RecalculateBounds(Animation v, IAnimSymbolSource symbols)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(symbols);
        int unmeasured = 0;
        foreach (var frame in v.Frames)
            if (AnimFrameBounds.Refresh(frame, symbols, keepStoredWhenUnresolved: true) > 0)
                unmeasured++;
        return unmeasured;
    }

    /// <summary>
    /// Refuses a name whose hash already belongs to a different stored name (spec R8). A blank name is not refused here;
    /// callers word that refusal themselves.
    /// </summary>
    public static string? CheckNewName(AnimFile f, string name)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(name);
        string trimmed = name.Trim();
        if (trimmed.Length == 0 || !f.Names.TryGetName(KleiHash.Of(trimmed), out string stored))
            return null;
        return EqualsIgnoringAsciiCase(trimmed, stored) ? null : $"{trimmed} has the same hash as {stored}; choose another name.";
    }

    /// <summary>
    /// The elements on each listed frame that match the listed elements of <paramref name="fromFrame"/>, by k-th
    /// occurrence of the same symbol and layer (spec R3), in the order of frames then elements.
    /// </summary>
    public static IReadOnlyList<(int Frame, int Element)> MatchAcross(
        Animation v,
        int fromFrame,
        IReadOnlyList<int> elements,
        IReadOnlyList<int> frames
    )
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(frames);
        var from = FrameAt(v, fromFrame);
        foreach (int e in elements)
            CheckElement(from, e, nameof(elements));
        foreach (int f in frames)
            FrameAt(v, f);
        var matches = new List<(int Frame, int Element)>();
        foreach (int f in frames)
        {
            if (f == fromFrame)
            {
                foreach (int e in elements)
                    matches.Add((f, e));
                continue;
            }
            var partners = PairByOccurrence(from, v.Frames[f]).ToDictionary(p => p.Left, p => p.Right);
            foreach (int e in elements)
                if (partners.TryGetValue(e, out int partner))
                    matches.Add((f, partner));
        }
        return matches;
    }

    // --- shared helpers ---

    /// <summary>The caller has already run <see cref="CheckNewName"/>.</summary>
    private static uint Introduce(AnimFile f, string name) => f.Names.Add(name);

    private static bool IsHashUsed(AnimFile f, uint hash) =>
        f.Animations.Any(a =>
            a.BankHash == hash
            || a.Frames.Any(fr => fr.Events.Contains(hash) || fr.Elements.Any(e => e.SymbolHash == hash || e.LayerHash == hash))
        );

    internal static AnimFrame CloneFrame(AnimFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var copy = new AnimFrame
        {
            X = frame.X,
            Y = frame.Y,
            Width = frame.Width,
            Height = frame.Height,
        };
        copy.Events.AddRange(frame.Events);
        copy.Elements.AddRange(frame.Elements);
        return copy;
    }

    /// <summary>
    /// Pairs, ordered by left index, the k-th element of <paramref name="left"/> with a given symbol and layer with the
    /// k-th element of <paramref name="right"/> with the same symbol and layer, when there is one (spec R3).
    /// </summary>
    internal static IReadOnlyList<(int Left, int Right)> PairByOccurrence(AnimFrame left, AnimFrame right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var rightByKey = new Dictionary<(uint, uint), List<int>>();
        for (int r = 0; r < right.Elements.Count; r++)
        {
            var key = (right.Elements[r].SymbolHash, right.Elements[r].LayerHash);
            if (!rightByKey.TryGetValue(key, out var list))
                rightByKey[key] = list = [];
            list.Add(r);
        }
        var seen = new Dictionary<(uint, uint), int>();
        var pairs = new List<(int Left, int Right)>();
        for (int l = 0; l < left.Elements.Count; l++)
        {
            var key = (left.Elements[l].SymbolHash, left.Elements[l].LayerHash);
            int k = seen.GetValueOrDefault(key);
            seen[key] = k + 1;
            if (rightByKey.TryGetValue(key, out var list) && k < list.Count)
                pairs.Add((l, list[k]));
        }
        return pairs;
    }

    private static void FinishReordered(AnimFrame frame, IAnimSymbolSource? symbols)
    {
        AnimFrameBounds.ApplyKleiZ(frame);
        AnimFrameBounds.Refresh(frame, symbols, keepStoredWhenUnresolved: true);
    }

    private static AnimFrame FrameAt(Animation v, int frame) =>
        frame >= 0 && frame < v.Frames.Count
            ? v.Frames[frame]
            : throw new ArgumentOutOfRangeException(nameof(frame), frame, "No frame has this index.");

    private static void CheckElement(AnimFrame frame, int index, string paramName)
    {
        if (index < 0 || index >= frame.Elements.Count)
            throw new ArgumentOutOfRangeException(paramName, index, "The frame has no element with this index.");
    }

    /// <summary>The distinct indices ascending; any index outside 0 … count − 1 throws before the caller changes anything.</summary>
    private static int[] SortedDistinct(IReadOnlyList<int> indices, int count, string paramName)
    {
        foreach (int i in indices)
            if (i < 0 || i >= count)
                throw new ArgumentOutOfRangeException(paramName, i, "No item has this index.");
        return [.. indices.Distinct().Order()];
    }

    // The Klei hash folds ASCII letters only, so only ASCII case makes two spellings the same name.
    internal static bool EqualsIgnoringAsciiCase(string a, string b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
        {
            char x = a[i],
                y = b[i];
            if (x != y && (!char.IsAsciiLetter(x) || (x | 0x20) != (y | 0x20)))
                return false;
        }
        return true;
    }
}
