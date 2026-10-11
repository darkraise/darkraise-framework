using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Effects;

namespace Darkraise.Imaging.Documents;

[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "LayerEffectStack is the exact type name from the doc 02/doc 07 public API sketch "
        + "(FR-DOC-14); it names an ordered effect stack, matching the domain vocabulary, not a "
        + "collection-implementation Stack<T> the rule guards against."
)]
public sealed class LayerEffectStack
{
    public static readonly LayerEffectStack Empty = new(ImmutableArray<LayerEffect>.Empty);

    public LayerEffectStack(ImmutableArray<LayerEffect> effects) =>
        Effects = effects.IsDefault ? ImmutableArray<LayerEffect>.Empty : effects;

    // Ordered bottom-to-top effect list; doc 07's fixed z-order is applied at render time, not by list order.
    public ImmutableArray<LayerEffect> Effects { get; }

    public bool IsEmpty => Effects.IsEmpty;

    public int Count => Effects.Length;

    // Returns a copy with the effect at `index` toggled off; the rest are shared (records are immutable
    // pure data — no surface refcount to adjust).
    public LayerEffectStack WithDisabled(int index)
    {
        if (index < 0 || index >= Effects.Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        var b = Effects.ToBuilder();
        b[index] = Effects[index].WithEnabled(false);
        return new LayerEffectStack(b.ToImmutable());
    }

    internal void Validate()
    {
        foreach (var e in Effects)
            e.Validate();
    }
}
