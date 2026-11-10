namespace Darkraise.Games.DontStarve.Anim;

/// <summary>The list row a variant belongs to: its bank and its name with ASCII letters lower-cased, as the Klei hash folds them.</summary>
public readonly record struct AnimGroupKey(uint BankHash, string NameLower);

public static partial class AnimEditing
{
    private const string OverlapNote = "Another variant of this animation shares a facing; the game plays the first one.";

    /// <summary>The facing sets Klei's compiler writes for its name suffixes (spec R10), in the picker's order.</summary>
    public static readonly IReadOnlyList<(string Label, AnimFacing Facing)> FacingSets =
    [
        ("All", (AnimFacing)255),
        ("Up", AnimFacing.Up),
        ("Down", AnimFacing.Down),
        ("Side", AnimFacing.Left | AnimFacing.Right),
        ("Left", AnimFacing.Left),
        ("Right", AnimFacing.Right),
        ("Up side", AnimFacing.UpLeft | AnimFacing.UpRight),
        ("Down side", AnimFacing.DownLeft | AnimFacing.DownRight),
        ("Up left", AnimFacing.UpLeft),
        ("Up right", AnimFacing.UpRight),
        ("Down left", AnimFacing.DownLeft),
        ("Down right", AnimFacing.DownRight),
        ("Diagonals", AnimFacing.UpRight | AnimFacing.UpLeft | AnimFacing.DownRight | AnimFacing.DownLeft),
        ("Cardinals", AnimFacing.Right | AnimFacing.Up | AnimFacing.Left | AnimFacing.Down),
    ];

    public static AnimGroupKey KeyOf(Animation v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new AnimGroupKey(v.BankHash, LowerAscii(v.Name));
    }

    // --- variants ---

    /// <summary>
    /// Appends a variant with one empty frame, or a copy of <paramref name="copyOf"/>'s frames with Klei z, in
    /// <paramref name="bank"/>; a bank name no animation uses yet joins the name table.
    /// </summary>
    public static string? NewVariant(
        AnimFile f,
        string name,
        string bank,
        AnimFacing facing,
        float rate,
        Animation? copyOf,
        out Animation created
    )
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(bank);
        CheckFacing(facing);
        created = null!;
        string trimmedName = name.Trim();
        string trimmedBank = bank.Trim();
        if (trimmedName.Length == 0)
            return "Enter an animation name.";
        if (trimmedBank.Length == 0)
            return "Enter a bank name.";
        if (!(rate >= 1 && rate <= 120))
            return "Frame rate must be between 1 and 120.";
        uint bankHash = KleiHash.Of(trimmedBank);
        if (!f.Animations.Any(a => a.BankHash == bankHash) && CheckNewName(f, trimmedBank) is { } nameRefusal)
            return nameRefusal;
        if (OverlapRefusal(f, trimmedName, bankHash, facing, []) is { } overlap)
            return overlap;

        Introduce(f, trimmedBank);
        Animation variant;
        if (copyOf is null)
        {
            variant = new Animation { Name = trimmedName, Facing = facing };
            variant.Frames.Add(new AnimFrame());
        }
        else
        {
            variant = CloneVariant(copyOf, trimmedName, facing);
        }
        variant.BankHash = bankHash;
        variant.FrameRate = rate;
        f.Animations.Add(variant);
        created = variant;
        return null;
    }

    /// <summary>Appends a copy of every variant of the row, named after the first with the first free _copy, _copy2 … suffix.</summary>
    public static string? DuplicateRow(AnimFile f, AnimGroupKey row, out IReadOnlyList<Animation> created)
    {
        ArgumentNullException.ThrowIfNull(f);
        var members = RowMembers(f, row);
        string baseName = members[0].Name + "_copy";
        string newName = baseName;
        for (int n = 2; f.Animations.Any(a => a.BankHash == row.BankHash && EqualsIgnoringAsciiCase(a.Name, newName)); n++)
            newName = baseName + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var copies = members.Select(m => CloneVariant(m, newName, m.Facing)).ToList();
        f.Animations.AddRange(copies);
        created = copies;
        return null;
    }

    public static string? RenameRow(AnimFile f, AnimGroupKey row, string newName)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(newName);
        var members = RowMembers(f, row);
        string trimmed = newName.Trim();
        if (trimmed.Length == 0)
            return "Enter an animation name.";
        foreach (var member in members)
            if (OverlapRefusal(f, trimmed, row.BankHash, member.Facing, members) is { } overlap)
                return overlap;
        foreach (var member in members)
            member.Name = trimmed;
        return null;
    }

    /// <summary>Removes every variant of the row; the name table is not touched.</summary>
    public static string? DeleteRow(AnimFile f, AnimGroupKey row)
    {
        ArgumentNullException.ThrowIfNull(f);
        var members = RowMembers(f, row);
        f.Animations.RemoveAll(a => members.Contains(a));
        return null;
    }

    /// <summary>Removes this variant only; the name table is not touched.</summary>
    public static string? DeleteVariant(AnimFile f, Animation v)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        CheckHeld(f, v, nameof(v));
        f.Animations.Remove(v);
        return null;
    }

    // --- facing ---

    public static string? SetFacing(AnimFile f, Animation v, AnimFacing facing)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        CheckFacing(facing);
        CheckHeld(f, v, nameof(v));
        if (v.Facing == facing)
            return null;
        if (OverlapRefusal(f, v.Name, v.BankHash, facing, [v]) is { } overlap)
            return overlap;
        v.Facing = facing;
        return null;
    }

    /// <summary>Appends a copy of <paramref name="source"/> with Klei z and the new facing; the source itself takes part in the overlap rule.</summary>
    public static string? AddFacingVariant(AnimFile f, Animation source, AnimFacing facing, out Animation created)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(source);
        CheckFacing(facing);
        CheckHeld(f, source, nameof(source));
        created = null!;
        if (OverlapRefusal(f, source.Name, source.BankHash, facing, []) is { } overlap)
            return overlap;
        created = CloneVariant(source, source.Name, facing);
        f.Animations.Add(created);
        return null;
    }

    // --- banks and symbols ---

    /// <summary>
    /// Moves every variant of <paramref name="oldBank"/> to the bank named <paramref name="newName"/>; the old name leaves
    /// the table once nothing uses its hash (spec R9). A case-only rename keeps the hash and replaces the stored spelling.
    /// </summary>
    public static string? RenameBank(AnimFile f, uint oldBank, string newName)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(newName);
        string trimmed = newName.Trim();
        if (trimmed.Length == 0)
            return "Enter a bank name.";
        var members = f.Animations.Where(a => a.BankHash == oldBank).ToList();
        if (members.Count == 0)
            throw new ArgumentException("No animation uses this bank.", nameof(oldBank));
        uint newHash = KleiHash.Of(trimmed);
        if (newHash == oldBank)
        {
            ReplaceSpelling(f, newHash, trimmed);
            return null;
        }
        if (CheckNewName(f, trimmed) is { } nameRefusal)
            return nameRefusal;
        foreach (var member in members)
            if (OverlapRefusal(f, member.Name, newHash, member.Facing, members) is { } overlap)
                return overlap;

        Introduce(f, trimmed);
        foreach (var member in members)
            member.BankHash = newHash;
        if (!IsHashUsed(f, oldBank))
            f.Names.Remove(oldBank);
        return null;
    }

    /// <summary>
    /// Re-points every element of symbol <paramref name="oldHash"/> to <paramref name="newName"/> and returns how many
    /// changed; layer hashes, z and bounds are never touched. The caller has already run <see cref="CheckNewName"/>.
    /// </summary>
    public static int RenameSymbol(AnimFile f, uint oldHash, string newName)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(newName);
        string trimmed = newName.Trim();
        if (trimmed.Length == 0)
            throw new ArgumentException("A symbol name cannot be blank.", nameof(newName));
        uint newHash = KleiHash.Of(trimmed);
        if (newHash == oldHash)
            ReplaceSpelling(f, newHash, trimmed);
        else
            Introduce(f, trimmed);
        int changed = 0;
        foreach (var frame in f.Animations.SelectMany(a => a.Frames))
            for (int i = 0; i < frame.Elements.Count; i++)
                if (frame.Elements[i].SymbolHash == oldHash)
                {
                    frame.Elements[i] = frame.Elements[i] with { SymbolHash = newHash };
                    changed++;
                }
        if (newHash != oldHash && !IsHashUsed(f, oldHash))
            f.Names.Remove(oldHash);
        return changed;
    }

    // --- overlap ---

    /// <summary>Parallel to <c>f.Animations</c>: the overlap sentence for a variant that shares a facing bit with another variant of its key, else "".</summary>
    public static IReadOnlyList<string> OverlapNotes(AnimFile f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var keys = f.Animations.Select(KeyOf).ToList();
        var byKey = new Dictionary<AnimGroupKey, List<int>>();
        for (int i = 0; i < keys.Count; i++)
        {
            if (!byKey.TryGetValue(keys[i], out var list))
                byKey[keys[i]] = list = [];
            list.Add(i);
        }
        var notes = new string[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            var facing = f.Animations[i].Facing;
            notes[i] = byKey[keys[i]].Any(j => j != i && (f.Animations[j].Facing & facing) != 0) ? OverlapNote : "";
        }
        return notes;
    }

    /// <summary>
    /// The refusal for a variant named <paramref name="name"/> in <paramref name="bankHash"/> facing <paramref name="facing"/>:
    /// the first variant in file order, outside <paramref name="ignore"/> (by reference), with the same bank, the same
    /// name ignoring ASCII case and a shared facing bit; null when there is none.
    /// </summary>
    internal static string? OverlapRefusal(
        AnimFile f,
        string name,
        uint bankHash,
        AnimFacing facing,
        IReadOnlyCollection<Animation> ignore
    )
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(ignore);
        foreach (var a in f.Animations)
        {
            if (a.BankHash != bankHash || (a.Facing & facing) == 0 || !EqualsIgnoringAsciiCase(a.Name, name))
                continue;
            if (ignore.Any(i => ReferenceEquals(i, a)))
                continue;
            return OverlapMessage(f, name, bankHash, a.Facing & facing);
        }
        return null;
    }

    /// <summary>"{name} already has a variant facing {bit} in bank {bank}.", naming the lowest bit of <paramref name="shared"/>.</summary>
    internal static string OverlapMessage(AnimFile f, string name, uint bankHash, AnimFacing shared)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(name);
        CheckFacing(shared, nameof(shared));
        string bit = (AnimFacing)((int)shared & -(int)shared) switch
        {
            AnimFacing.Right => "Right",
            AnimFacing.Up => "Up",
            AnimFacing.Left => "Left",
            AnimFacing.Down => "Down",
            AnimFacing.UpRight => "Up right",
            AnimFacing.UpLeft => "Up left",
            AnimFacing.DownRight => "Down right",
            _ => "Down left",
        };
        string bank = f.Names.TryGetName(bankHash, out string stored) ? stored : $"0x{bankHash:X8}";
        return $"{name} already has a variant facing {bit} in bank {bank}.";
    }

    // --- variant helpers ---

    /// <summary>A new variant with the source's bank and frame rate and copies of its frames with Klei z (spec R2).</summary>
    private static Animation CloneVariant(Animation source, string name, AnimFacing facing)
    {
        var copy = new Animation
        {
            Name = name,
            Facing = facing,
            BankHash = source.BankHash,
            FrameRate = source.FrameRate,
        };
        foreach (var frame in source.Frames)
        {
            var clone = CloneFrame(frame);
            AnimFrameBounds.ApplyKleiZ(clone);
            copy.Frames.Add(clone);
        }
        return copy;
    }

    /// <summary>The row's variants in file order; a row the file does not hold throws.</summary>
    private static List<Animation> RowMembers(AnimFile f, AnimGroupKey row)
    {
        var members = f.Animations.Where(a => KeyOf(a) == row).ToList();
        return members.Count > 0 ? members : throw new ArgumentException("The file holds no variant of this row.", nameof(row));
    }

    // A rename to the stored spelling itself is no change, so the entry keeps its place in the table (spec R9).
    private static void ReplaceSpelling(AnimFile f, uint hash, string name)
    {
        if (f.Names.TryGetName(hash, out string stored) && stored == name)
            return;
        f.Names.Remove(hash);
        f.Names.Add(name);
    }

    private static void CheckHeld(AnimFile f, Animation v, string paramName)
    {
        if (!f.Animations.Contains(v))
            throw new ArgumentException("The file does not hold this animation.", paramName);
    }

    private static void CheckFacing(AnimFacing facing, string paramName = "facing")
    {
        if (facing == AnimFacing.None)
            throw new ArgumentOutOfRangeException(paramName, facing, "A variant needs at least one facing.");
    }

    private static string LowerAscii(string name) =>
        string.Create(
            name.Length,
            name,
            static (span, source) =>
            {
                for (int i = 0; i < source.Length; i++)
                    span[i] = char.IsAsciiLetterUpper(source[i]) ? (char)(source[i] | 0x20) : source[i];
            }
        );
}
