using System.Runtime.CompilerServices;
using Darkraise.Documents.Kindle.Ion;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>
/// The elements of the sections of a book. An element has its text and what is in it in other parts of the file, which it names.
/// Each such part belongs to the section that shows it first, so that no file is longer as documents than its parts are.
/// </summary>
internal sealed class KfxTree(KfxContainer container)
{
    private const int MaxDepth = 100;
    private const int MaxTexts = 1 << 22;

    private readonly Dictionary<(int Kind, int Name), int> _owners = [];
    private readonly Dictionary<int, IonValue[]> _texts = [];
    private int _textCount;

    /// <summary>The number of an element; a name counts below zero.</summary>
    internal static long? IdOf(IonValue element)
    {
        IonValue id = element[Id];
        return id.Integer is >= 0 and var number ? number : -(long?)(id.Symbol ?? element[KfxId].Symbol);
    }

    /// <summary>The text of an element; no value for one that has none itself.</summary>
    internal IonValue TextOf(IonValue element)
    {
        IonValue content = element[Content];
        if (content.Kind == IonKind.Text)
            return content;
        if (content[Name].Symbol is not { } name || content[KfxSymbols.Index].Integer is not (>= 0 and var index))
            return default;
        if (!_texts.TryGetValue(name, out IonValue[]? texts))
        {
            _texts.Add(name, texts = [.. container.Find(Content, name)[ContentList].Items.Take(MaxTexts - _textCount + 1)]);
            _textCount += texts.Length;
            if (_textCount > MaxTexts)
                throw new ImageLimitExceededException("The book has too many texts.");
        }

        return index < texts.Length && texts[index].Kind == IonKind.Text ? texts[index] : default;
    }

    /// <summary>Whether an element is a line of text, when it has a text or such children, and not a number of blocks.</summary>
    internal static bool IsLine(IonValue text, IEnumerable<IonValue> children) =>
        text.Kind == IonKind.Text || children.Any(child => child.Kind == IonKind.Text || child[Render].Symbol == InlineRender);

    /// <summary>The page of a section: the one for every device, where it has some for certain ones.</summary>
    internal IonValue PageOf(int section)
    {
        IonValue[] pages = [.. container.Find(Section, section)[PageTemplates].Items.Where(page => page.Kind == IonKind.Struct)];
        return pages.Where(page => page[Condition].Kind == IonKind.None).Concat(pages).FirstOrDefault();
    }

    /// <summary>What is in an element: elements, and texts among them.</summary>
    /// <param name="element">The element.</param>
    /// <param name="section">The number of the section it is in.</param>
    /// <param name="shown">The parts that this section has shown.</param>
    internal IEnumerable<IonValue> ChildrenOf(IonValue element, int section, HashSet<(int Kind, int Name)> shown)
    {
        IonValue list = element[ContentList];
        if (list.Kind == IonKind.None && element[StoryName].Symbol is { } story)
            list = Take(Storyline, story)[ContentList];
        foreach (IonValue item in list.Items)
        {
            IonValue child = item.Symbol is { } name ? Take(Structure, name) : item;
            if (child.Kind is IonKind.Struct or IonKind.Text)
                yield return child;
        }

        IonValue Take(int kind, int name)
        {
            _owners.TryAdd((kind, name), section);
            return _owners[(kind, name)] == section && shown.Add((kind, name)) ? container.Find(kind, name) : default;
        }
    }

    internal static void CheckDepth(int depth)
    {
        if (depth > MaxDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw PalmDatabase.Damaged("its elements stand too deep in each other");
    }
}
