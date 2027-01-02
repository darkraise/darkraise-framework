using System.Text;
using Darkraise.Documents.Office.Packaging;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Office.Presentation;

/// <summary>A PowerPoint presentation (PPTX, PPTM, PPSX, POTX), read or made anew.</summary>
/// <remarks>
/// Saving writes a new file from what is here, with a plain design: of a presentation that was read, it does not keep what this
/// model has no place for, such as colours, drawn shapes, charts, films and movements. An object is not safe for use by several
/// threads at once.
/// </remarks>
/// <example>
/// <code>
/// using SlideShow show = SlideShow.Open("talk.pptx");
/// foreach (Slide slide in show.Slides)
///     Console.WriteLine(slide.Title);
/// </code>
/// </example>
public sealed class SlideShow : IDisposable
{
    // PowerPoint takes 1 to 56 inches.
    private const double MinSide = 72;
    private const double MaxSide = 56 * 72;

    private readonly OfficePackage? _package;
    private double _width = 960;
    private double _height = 540;

    /// <summary>Makes a presentation without slides.</summary>
    public SlideShow() { }

    private SlideShow(OfficePackage package)
    {
        _package = package;
        string root = package.Root ?? throw new MalformedFileException("The file does not say where its presentation is.");
        Dictionary<string, Relationship> parts = package.RelationshipsById(root);
        var paths = new List<string>();
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        using (PartReader xml = package.OpenXml(root)!)
        {
            if (xml.Space is not OfficeNamespace.Slides)
                throw new UnsupportedFormatException("The file is an Office file, but no PowerPoint presentation.");
            int depth = xml.Depth;
            while (xml.NextChild(depth))
            {
                if (xml.Name == "sldSz" && xml.GetNumber("cx") is > 0 and var width && xml.GetNumber("cy") is > 0 and var height)
                {
                    _width = width / SlideFrame.UnitsPerPoint;
                    _height = height / SlideFrame.UnitsPerPoint;
                }

                if (xml.Name != "sldIdLst")
                    continue;
                int inner = xml.Depth;
                while (xml.NextChild(inner))
                {
                    package.Count();
                    if (
                        parts.GetValueOrDefault(xml.GetRelation("id") ?? "") is { IsExternal: false } part
                        && package.Has(part.Target)
                        // No program writes a slide twice.
                        && numbers.TryAdd(part.Target, numbers.Count + 1)
                    )
                        paths.Add(part.Target);
                }
            }
        }

        Properties = OfficePropertiesReader.Read(package);
        var templates = new Dictionary<string, SlideTemplate>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string layout = package.Relate(path, "slideLayout") ?? "";
            if (!templates.TryGetValue(layout, out SlideTemplate? template))
                templates[layout] = template = SlideTemplate.Read(package, layout.Length == 0 ? null : layout);
            Slides.Add(new SlideReader(package, path, template, numbers).Read());
        }
    }

    /// <summary>What the presentation says about itself.</summary>
    public OfficeProperties Properties { get; set; } = new();

    /// <summary>The slides in their order.</summary>
    public IList<Slide> Slides { get; } = [];

    /// <summary>The width of the slides in points; 960 for a new presentation.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is not from 72 to 4032.</exception>
    public double Width
    {
        get => _width;
        set => _width = Check(value);
    }

    /// <summary>The height of the slides in points; 540 for a new presentation.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is not from 72 to 4032.</exception>
    public double Height
    {
        get => _height;
        set => _height = Check(value);
    }

    private static double Check(double side) =>
        side is >= MinSide and <= MaxSide
            ? side
            : throw new ArgumentOutOfRangeException(nameof(side), side, "The side of a slide is from 72 to 4032 points.");

    /// <summary>Opens a presentation. Its pictures are read when they are asked for, so the file stays open.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <returns>The presentation. Dispose it.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="FileFormatException">It is no presentation of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static SlideShow Open(string path, OfficeOptions? options = null, CancellationToken cancellationToken = default) =>
        Open(ByteSource.FromFile(path), options, cancellationToken);

    /// <summary>Opens a presentation from bytes.</summary>
    /// <param name="source">The file. The presentation disposes it, also when this method throws.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <returns>The presentation. Dispose it.</returns>
    /// <exception cref="FileFormatException">It is no presentation of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static SlideShow Open(IByteSource source, OfficeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return OfficePackage.Open(source, options ?? OfficeOptions.Default, package => new SlideShow(package), cancellationToken);
    }

    /// <summary>
    /// The text of the slides: the title of each, then its other texts from the back to the front, with a tab between the cells
    /// of a table. Notes, and what is the same on many slides, are left out.
    /// </summary>
    /// <returns>The text; an empty line stands between two slides.</returns>
    public string GetText()
    {
        var text = new StringBuilder();
        foreach (Slide slide in Slides)
        {
            if (text.Length > 0)
                text.Append('\n');
            foreach (SlideShape shape in InOrder(slide))
            {
                if (shape is SlideText { Paragraphs.Count: > 0 } words)
                    text.Append(words.Text).Append('\n');
                else if (shape is SlideTable table)
                {
                    foreach (IList<SlideCell> row in table.Rows)
                        text.AppendJoin('\t', row.Select(cell => cell.Text.ReplaceLineEndings(" "))).Append('\n');
                }
            }
        }

        return text.ToString();
    }

    /// <summary>What is read of a slide, its title first.</summary>
    internal static IEnumerable<SlideShape> InOrder(Slide slide)
    {
        // A slide has one title; what else says that it is one stays where it is, as it does when the slide is saved.
        SlideShape? title = slide.Shapes.FirstOrDefault(shape => shape is SlideText { Kind: SlideTextKind.Title });
        return slide
            .Shapes.Where(shape => shape is not SlideText { Kind: SlideTextKind.Footer })
            .OrderBy(shape => ReferenceEquals(shape, title) ? 0 : 1);
    }

    /// <summary>
    /// Writes the slides as the HTML of a page's body, a <c>section</c> with the id <c>slide-1</c> and so on for each, with the
    /// notes in an <c>aside</c>. Nothing in it can run.
    /// </summary>
    /// <param name="addressOf">
    /// Gives the address of a picture, or null to leave it out; without it, pictures that browsers know are written into the page.
    /// </param>
    /// <returns>The HTML.</returns>
    /// <exception cref="FileFormatException">A picture is damaged in the archive.</exception>
    public string ToHtml(Func<SlidePicture, string?>? addressOf = null) => new SlideHtmlWriter(addressOf).Write(this);

    /// <summary>Writes the presentation as a new PPTX file. The same presentation gives the same bytes.</summary>
    /// <param name="path">
    /// The file. It is replaced when all is written, so it may be the one that the pictures are read from, and stays as it was when
    /// this method throws. Other names of it (hard links) keep the old file.
    /// </param>
    /// <param name="cancellationToken">Ends the writing.</param>
    /// <inheritdoc cref="Save(Stream, CancellationToken)" path="/exception"/>
    public void Save(string path, CancellationToken cancellationToken = default) =>
        FileReplacement.Write(path, stream => Save(stream, cancellationToken));

    /// <summary>Writes the presentation as a new PPTX file. The same presentation gives the same bytes.</summary>
    /// <param name="stream">Where to. It stays open.</param>
    /// <param name="cancellationToken">Ends the writing; the stream then has a part of a file.</param>
    /// <exception cref="InvalidOperationException">A table has more than 100,000 places for cells.</exception>
    /// <exception cref="ArgumentException">A custom property is of a type that a file cannot have.</exception>
    /// <exception cref="FileFormatException">A picture that is read from a file is damaged.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public void Save(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        SlideShowWriter.Write(this, stream, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose() => _package?.Dispose();
}
