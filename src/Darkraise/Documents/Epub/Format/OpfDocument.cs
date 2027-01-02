using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Format;

internal static class OpfElements
{
    public static readonly XName Package = Constants.OpfNamespace + "package";

    public static readonly XName Metadata = Constants.OpfNamespace + "metadata";
    public static readonly XName Contributor = Constants.OpfMetadataNamespace + "contributor";
    public static readonly XName Coverages = Constants.OpfMetadataNamespace + "coverage";
    public static readonly XName Creator = Constants.OpfMetadataNamespace + "creator";
    public static readonly XName Date = Constants.OpfMetadataNamespace + "date";
    public static readonly XName Description = Constants.OpfMetadataNamespace + "description";
    public static readonly XName Format = Constants.OpfMetadataNamespace + "format";
    public static readonly XName Identifier = Constants.OpfMetadataNamespace + "identifier";
    public static readonly XName Language = Constants.OpfMetadataNamespace + "language";
    public static readonly XName Meta = Constants.OpfNamespace + "meta";
    public static readonly XName Publisher = Constants.OpfMetadataNamespace + "publisher";
    public static readonly XName Relation = Constants.OpfMetadataNamespace + "relation";
    public static readonly XName Rights = Constants.OpfMetadataNamespace + "rights";
    public static readonly XName Source = Constants.OpfMetadataNamespace + "source";
    public static readonly XName Subject = Constants.OpfMetadataNamespace + "subject";
    public static readonly XName Title = Constants.OpfMetadataNamespace + "title";
    public static readonly XName Type = Constants.OpfMetadataNamespace + "type";

    public static readonly XName Guide = Constants.OpfNamespace + "guide";
    public static readonly XName Reference = Constants.OpfNamespace + "reference";

    public static readonly XName Manifest = Constants.OpfNamespace + "manifest";
    public static readonly XName Item = Constants.OpfNamespace + "item";

    public static readonly XName Spine = Constants.OpfNamespace + "spine";
    public static readonly XName ItemRef = Constants.OpfNamespace + "itemref";
}

public enum EpubVersion
{
    Epub2 = 2,
    Epub3,
}

public class OpfDocument
{
    internal static class Attributes
    {
        public static readonly XName UniqueIdentifier = "unique-identifier";
        public static readonly XName Version = "version";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    public string? UniqueIdentifier { get; internal set; }
    public EpubVersion EpubVersion { get; internal set; }
    public OpfMetadata Metadata { get; internal set; } = new OpfMetadata();
    public OpfManifest Manifest { get; internal set; } = new OpfManifest();
    public OpfSpine Spine { get; internal set; } = new OpfSpine();
    public OpfGuide? Guide { get; internal set; } = new OpfGuide();

    internal string? FindCoverPath()
    {
        if (EpubVersion == EpubVersion.Epub2)
        {
            return FindCoverMetaItem()?.Href ?? Manifest.FindCoverItem()?.Href;
        }

        return Manifest.FindCoverItem()?.Href ?? FindCoverMetaItem()?.Href;
    }

    internal string? FindAndRemoveCover()
    {
        var path = FindCoverPath();
        if (path != null)
        {
            var item = Manifest.Items.FirstOrDefault(e => e.Href == path);
            // Some books name the page that shows the cover, and a page of the spine stays in the book.
            if (item != null && Spine.ItemRefs.Any(reference => reference.IdRef == item.Id))
            {
                item.Properties.Remove(OpfManifest.ManifestItemCoverImageProperty);
                path = null;
            }
            else if (item != null)
            {
                Manifest.Items.Remove(item);
            }
        }

        while (Metadata.FindCoverMeta() is { } meta)
        {
            Metadata.Metas.Remove(meta);
        }

        return path;
    }

    private OpfManifestItem? FindCoverMetaItem()
    {
        var coverMetaItem = Metadata.FindCoverMeta();
        return coverMetaItem == null ? null : Manifest.Items.FirstOrDefault(e => e.Id == coverMetaItem.Text);
    }

    internal string? FindNcxPath()
    {
        string? path = null;

        var ncxItem = Manifest.Items.FirstOrDefault(e => e.MediaType == "application/x-dtbncx+xml");
        if (ncxItem != null)
        {
            path = ncxItem.Href;
        }
        else
        {
            // If we can't find the toc by media-type then try to look for id of the item in the spine attributes as
            // according to http://www.idpf.org/epub/20/spec/OPF_2.0.1_draft.htm#Section2.4.1.2,
            // "The item that describes the NCX must be referenced by the spine toc attribute."

            if (!string.IsNullOrWhiteSpace(Spine.Toc))
            {
                var tocItem = Manifest.Items.FirstOrDefault(e => e.Id == Spine.Toc);
                if (tocItem != null)
                {
                    path = tocItem.Href;
                }
            }
        }

        return path;
    }

    internal string? FindNavPath()
    {
        var navItem = Manifest.Items.FirstOrDefault(e => e.Properties.Contains("nav"));
        return navItem?.Href;
    }
}

public class OpfMetadata
{
    public IList<string> Titles { get; internal set; } = new List<string>();
    public IList<string> Subjects { get; internal set; } = new List<string>();
    public IList<string> Descriptions { get; internal set; } = new List<string>();
    public IList<string> Publishers { get; internal set; } = new List<string>();
    public IList<OpfMetadataCreator> Creators { get; internal set; } = new List<OpfMetadataCreator>();
    public IList<OpfMetadataCreator> Contributors { get; internal set; } = new List<OpfMetadataCreator>();
    public IList<OpfMetadataDate> Dates { get; internal set; } = new List<OpfMetadataDate>();
    public IList<string> Types { get; internal set; } = new List<string>();
    public IList<string> Formats { get; internal set; } = new List<string>();
    public IList<OpfMetadataIdentifier> Identifiers { get; internal set; } = new List<OpfMetadataIdentifier>();
    public IList<string> Sources { get; internal set; } = new List<string>();
    public IList<string> Languages { get; internal set; } = new List<string>();
    public IList<string> Relations { get; internal set; } = new List<string>();
    public IList<string> Coverages { get; internal set; } = new List<string>();
    public IList<string> Rights { get; internal set; } = new List<string>();
    public IList<OpfMetadataMeta> Metas { get; internal set; } = new List<OpfMetadataMeta>();

    internal OpfMetadataMeta? FindCoverMeta()
    {
        return Metas.FirstOrDefault(metaItem => metaItem.Name == "cover");
    }
}

public class OpfMetadataDate
{
    internal static class Attributes
    {
        public static readonly XName Event = Constants.OpfNamespace + "event";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    // Always set by OpfReader.Read and EpubWriter.
    public string Text { get; internal set; } = null!;

    /// <summary>
    /// i.e. "modification"
    /// </summary>
    public string? Event { get; internal set; }
}

public class OpfMetadataCreator
{
    internal static class Attributes
    {
        public static readonly XName Role = Constants.OpfNamespace + "role";
        public static readonly XName FileAs = Constants.OpfNamespace + "file-as";
        public static readonly XName AlternateScript = Constants.OpfNamespace + "alternate-script";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    // Always set by OpfReader.Read and EpubWriter.
    public string Text { get; internal set; } = null!;
    public string? Role { get; internal set; }
    public string? FileAs { get; internal set; }
    public string? AlternateScript { get; internal set; }
}

public class OpfMetadataIdentifier
{
    internal static class Attributes
    {
        public static readonly XName Id = "id";
        public static readonly XName Scheme = "scheme";
        public static readonly XName OpfScheme = Constants.OpfNamespace + "scheme";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    public string? Id { get; internal set; }
    public string? Scheme { get; internal set; }

    // Always set by OpfReader.Read and EpubWriter.
    public string Text { get; internal set; } = null!;
}

public class OpfMetadataMeta
{
    internal static class Attributes
    {
        public static readonly XName Id = "id";
        public static readonly XName Name = "name";
        public static readonly XName Refines = "refines";
        public static readonly XName Scheme = "scheme";
        public static readonly XName Property = "property";
        public static readonly XName Content = "content";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    public string? Name { get; internal set; }
    public string? Id { get; internal set; }
    public string? Refines { get; internal set; }
    public string? Property { get; internal set; }
    public string? Scheme { get; internal set; }
    public string? Text { get; internal set; }
}

public class OpfManifest
{
    internal const string ManifestItemCoverImageProperty = "cover-image";

    public IList<OpfManifestItem> Items { get; internal set; } = new List<OpfManifestItem>();

    internal OpfManifestItem? FindCoverItem()
    {
        return Items.FirstOrDefault(e => e.Properties.Contains(ManifestItemCoverImageProperty));
    }
}

public class OpfManifestItem
{
    internal static class Attributes
    {
        public static readonly XName Fallback = "fallback";
        public static readonly XName FallbackStyle = "fallback-style";
        public static readonly XName Href = "href";
        public static readonly XName Id = "id";
        public static readonly XName MediaOverlay = "media-overlay";
        public static readonly XName MediaType = "media-type";
        public static readonly XName Properties = "properties";
        public static readonly XName RequiredModules = "required-modules";
        public static readonly XName RequiredNamespace = "required-namespace";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    public string? Id { get; internal set; }
    public string? Href { get; internal set; }

    /// <summary>The identifier of the media overlay that goes with it.</summary>
    public string? MediaOverlay { get; internal set; }
    public IList<string> Properties { get; internal set; } = new List<string>();
    public string? MediaType { get; internal set; }
    public string? RequiredNamespace { get; internal set; }
    public string? RequiredModules { get; internal set; }
    public string? Fallback { get; internal set; }
    public string? FallbackStyle { get; internal set; }

    public override string ToString()
    {
        return $"Id: {Id}, Href = {Href}, MediaType = {MediaType}";
    }
}

public class OpfSpine
{
    internal static class Attributes
    {
        public static readonly XName PageProgressionDirection = "page-progression-direction";
        public static readonly XName Toc = "toc";
    }

    public string? PageProgressionDirection { get; internal set; }
    public string? Toc { get; internal set; }
    public IList<OpfSpineItemRef> ItemRefs { get; internal set; } = new List<OpfSpineItemRef>();
}

public class OpfSpineItemRef
{
    internal static class Attributes
    {
        public static readonly XName IdRef = "idref";
        public static readonly XName Linear = "linear";
        public static readonly XName Id = "id";
        public static readonly XName Properties = "properties";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    public string? IdRef { get; internal set; }
    public bool Linear { get; internal set; }
    public string? Id { get; internal set; }
    public IList<string> Properties { get; internal set; } = new List<string>();

    public override string ToString()
    {
        return "IdRef: " + IdRef;
    }
}

public class OpfGuide
{
    public IList<OpfGuideReference> References { get; internal set; } = new List<OpfGuideReference>();
}

public class OpfGuideReference
{
    internal static class Attributes
    {
        public static readonly XName Title = "title";
        public static readonly XName Type = "type";
        public static readonly XName Href = "href";
    }

    /// <summary>What was read; null for what is new.</summary>
    internal XElement? Dom { get; init; }

    public string? Type { get; internal set; }
    public string? Title { get; internal set; }
    public string? Href { get; internal set; }

    public override string ToString()
    {
        return $"Type: {Type}, Href: {Href}";
    }
}
