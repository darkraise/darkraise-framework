using Darkraise.Graphics.Svg.Document;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    /// <summary>What of the place an element is used at has had a say in what the element came to.</summary>
    private sealed class Influence(Influence? outer = null)
    {
        private readonly Influence? _outer = outer;

        /// <summary>Whether a length was a share of the view.</summary>
        internal bool HasView { get; private set; }

        /// <summary>Whether a colour was that of a <c>use</c> or of a shape with markers.</summary>
        internal bool HasContext { get; private set; }

        internal void AddView()
        {
            for (Influence? at = this; at is { HasView: false }; at = at._outer)
                at.HasView = true;
        }

        internal void AddContext()
        {
            for (Influence? at = this; at is { HasContext: false }; at = at._outer)
                at.HasContext = true;
        }
    }

    /// <summary>What elements came to, for every place where they come to the same.</summary>
    private sealed class Shared<T>
    {
        private readonly Dictionary<(SvgNode Node, SizeD? View), T> _made = [];

        internal bool TryGet(SvgNode node, State state, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T made)
        {
            if (_made.TryGetValue((node, null), out made))
                return true;
            if (!_made.TryGetValue((node, state.ViewSize), out made))
                return false;
            state.Influence.AddView();
            return true;
        }

        /// <param name="node">The element.</param>
        /// <param name="state">What it was converted under, begun with <see cref="State.ForShared"/>.</param>
        /// <param name="made">What it came to.</param>
        internal void Add(SvgNode node, State state, T made)
        {
            if (!state.Influence.HasContext)
                _made[(node, state.Influence.HasView ? state.ViewSize : null)] = made;
        }
    }
}
