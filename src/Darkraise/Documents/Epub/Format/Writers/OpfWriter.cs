using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Format.Writers;

/// <summary>
/// Writes a package document. What was read is kept as it was, with what this module does not know, but for what was changed.
/// </summary>
internal static class OpfWriter
{
    public static string Format(OpfDocument opf)
    {
        var root = new XElement(OpfElements.Package);
        if (opf.Dom is { } before)
        {
            root.Add(before.Attributes());
        }
        else
        {
            root.Add(new XAttribute("xmlns", Constants.OpfNamespace));
            root.Add(new XAttribute(XNamespace.Xmlns + "dc", Constants.OpfMetadataNamespace));
        }

        // This attribute is required, but some books don't have it. So we leave it as it is.
        Set(root, OpfDocument.Attributes.UniqueIdentifier, opf.UniqueIdentifier);
        if (opf.Dom is null)
        {
            string version = opf.EpubVersion switch
            {
                EpubVersion.Epub2 => "2.0",
                EpubVersion.Epub3 => "3.0",
                _ => throw new EpubWriteException($"Unknown version: {opf.EpubVersion}"),
            };
            root.Add(new XAttribute(OpfDocument.Attributes.Version, version));
        }

        root.Add(WriteMetadata(opf));
        root.Add(
            Rewrite(
                opf.Dom?.Element(OpfElements.Manifest),
                OpfElements.Manifest,
                OpfElements.Item,
                opf.Manifest.Items.Select(WriteItem)
            )
        );
        XElement spine = Rewrite(
            opf.Dom?.Element(OpfElements.Spine),
            OpfElements.Spine,
            OpfElements.ItemRef,
            opf.Spine.ItemRefs.Select(WriteItemRef)
        );
        Set(spine, OpfSpine.Attributes.Toc, opf.Spine.Toc);
        Set(spine, OpfSpine.Attributes.PageProgressionDirection, opf.Spine.PageProgressionDirection);
        root.Add(spine);
        // One without references is not allowed.
        if (opf.Guide is { References.Count: > 0 } guide)
        {
            root.Add(
                Rewrite(
                    opf.Dom?.Element(OpfElements.Guide),
                    OpfElements.Guide,
                    OpfElements.Reference,
                    guide.References.Select(WriteReference)
                )
            );
        }

        XName[] known = [OpfElements.Metadata, OpfElements.Manifest, OpfElements.Spine, OpfElements.Guide];
        root.Add(opf.Dom?.Elements().Where(element => !known.Contains(element.Name)));
        return Constants.XmlDeclaration + "\n" + root;
    }

    private static XElement WriteMetadata(OpfDocument opf)
    {
        OpfMetadata metadata = opf.Metadata;
        bool isOld = opf.EpubVersion == EpubVersion.Epub2;
        XElement? before = opf.Dom?.Element(OpfElements.Metadata);
        var written = new List<(XElement? Before, XElement Element)>();
        AddTexts(OpfElements.Title, metadata.Titles);
        AddPeople(OpfElements.Creator, metadata.Creators);
        AddPeople(OpfElements.Contributor, metadata.Contributors);
        AddTexts(OpfElements.Language, metadata.Languages);
        foreach (OpfMetadataIdentifier identifier in metadata.Identifiers)
        {
            XElement element = Start(identifier.Dom, OpfElements.Identifier, identifier.Text);
            Set(element, OpfMetadataIdentifier.Attributes.Id, identifier.Id);
            // EPUB 3 has no place for it but in the identifier itself.
            if (isOld && identifier.Dom is null)
                Set(element, OpfMetadataIdentifier.Attributes.OpfScheme, identifier.Scheme);
            written.Add((identifier.Dom, element));
        }

        AddTexts(OpfElements.Description, metadata.Descriptions);
        AddTexts(OpfElements.Publisher, metadata.Publishers);
        AddTexts(OpfElements.Subject, metadata.Subjects);
        AddTexts(OpfElements.Coverages, metadata.Coverages);
        foreach (OpfMetadataDate date in metadata.Dates)
        {
            XElement element = Start(date.Dom, OpfElements.Date, date.Text);
            Set(element, OpfMetadataDate.Attributes.Event, date.Event);
            written.Add((date.Dom, element));
        }

        AddTexts(OpfElements.Format, metadata.Formats);
        AddTexts(OpfElements.Relation, metadata.Relations);
        AddTexts(OpfElements.Rights, metadata.Rights);
        AddTexts(OpfElements.Source, metadata.Sources);
        AddTexts(OpfElements.Type, metadata.Types);
        foreach (OpfMetadataMeta meta in metadata.Metas)
        {
            bool hasContent = isOld || (!string.IsNullOrEmpty(meta.Name) && string.IsNullOrEmpty(meta.Property));
            XElement element = Start(meta.Dom, OpfElements.Meta, hasContent ? null : meta.Text);
            if (hasContent)
                Set(element, OpfMetadataMeta.Attributes.Content, meta.Text ?? (meta.Name is null ? null : ""));
            Set(element, OpfMetadataMeta.Attributes.Id, meta.Id);
            Set(element, OpfMetadataMeta.Attributes.Name, meta.Name);
            Set(element, OpfMetadataMeta.Attributes.Property, meta.Property);
            Set(element, OpfMetadataMeta.Attributes.Refines, meta.Refines);
            Set(element, OpfMetadataMeta.Attributes.Scheme, meta.Scheme);
            written.Add((meta.Dom, element));
        }

        XName[] known =
        [
            OpfElements.Title,
            OpfElements.Creator,
            OpfElements.Contributor,
            OpfElements.Language,
            OpfElements.Identifier,
            OpfElements.Description,
            OpfElements.Publisher,
            OpfElements.Subject,
            OpfElements.Coverages,
            OpfElements.Date,
            OpfElements.Format,
            OpfElements.Relation,
            OpfElements.Rights,
            OpfElements.Source,
            OpfElements.Type,
            OpfElements.Meta,
        ];
        var root = new XElement(OpfElements.Metadata, before?.Attributes());
        foreach (XElement old in before?.Elements() ?? [])
        {
            if (!known.Contains(old.Name))
                root.Add(old);
            else if (written.Find(one => one.Before == old).Element is { } kept)
                root.Add(kept);
        }

        root.Add(written.Where(one => one.Before is null).Select(one => one.Element));
        DropLostRefinements(root, opf);
        return root;

        void AddPeople(XName name, IEnumerable<OpfMetadataCreator> people)
        {
            foreach (OpfMetadataCreator person in people)
            {
                XElement element = Start(person.Dom, name, person.Text);
                if (isOld)
                {
                    Set(element, OpfMetadataCreator.Attributes.AlternateScript, person.AlternateScript);
                    Set(element, OpfMetadataCreator.Attributes.FileAs, person.FileAs);
                    Set(element, OpfMetadataCreator.Attributes.Role, person.Role);
                }

                written.Add((person.Dom, element));
            }
        }

        // Only the words are in the model, so that an element goes with the first equal ones.
        void AddTexts(XName name, IEnumerable<string> texts)
        {
            List<XElement> olds = [.. before?.Elements(name) ?? []];
            foreach (string text in texts)
            {
                XElement? old = olds.Find(element => element.Value == text);
                if (old is not null)
                    olds.Remove(old);
                written.Add((old, Start(old, name, text)));
            }
        }
    }

    // What told more about an element that is gone.
    private static void DropLostRefinements(XElement metadata, OpfDocument opf)
    {
        if (opf.Dom is null)
            return;
        HashSet<string> before = GetIds(opf.Dom);
        HashSet<string> now = GetIds(metadata);
        now.UnionWith(opf.Manifest.Items.Select(item => item.Id).OfType<string>());
        now.UnionWith(opf.Spine.ItemRefs.Select(item => item.Id).OfType<string>());
        foreach (XElement meta in metadata.Elements(OpfElements.Meta).ToArray())
        {
            if (((string?)meta.Attribute("refines"))?.Trim() is ['#', .. var id] && before.Contains(id) && !now.Contains(id))
                meta.Remove();
        }

        // Identifiers elsewhere, as of a collection, are not changed here.
        static HashSet<string> GetIds(XElement root) =>
            [
                .. root.DescendantsAndSelf()
                    .Where(element => element.Name.Namespace != Constants.OpfNamespace || element.Name.LocalName != "collection")
                    .Select(element => ((string?)element.Attribute("id"))?.Trim())
                    .OfType<string>(),
            ];
    }

    private static XElement Rewrite(XElement? before, XName name, XName child, IEnumerable<XElement> children) =>
        new(name, before?.Attributes(), children, before?.Elements().Where(element => element.Name != child));

    private static XElement WriteItem(OpfManifestItem item)
    {
        XElement element = Start(item.Dom, OpfElements.Item, null);
        Set(element, OpfManifestItem.Attributes.Id, item.Id);
        Set(element, OpfManifestItem.Attributes.Href, item.Href);
        Set(element, OpfManifestItem.Attributes.MediaType, item.MediaType);
        Set(element, OpfManifestItem.Attributes.Properties, string.Join(" ", item.Properties));
        Set(element, OpfManifestItem.Attributes.MediaOverlay, item.MediaOverlay);
        Set(element, OpfManifestItem.Attributes.Fallback, item.Fallback);
        Set(element, OpfManifestItem.Attributes.FallbackStyle, item.FallbackStyle);
        Set(element, OpfManifestItem.Attributes.RequiredModules, item.RequiredModules);
        Set(element, OpfManifestItem.Attributes.RequiredNamespace, item.RequiredNamespace);
        return element;
    }

    private static XElement WriteItemRef(OpfSpineItemRef item)
    {
        XElement element = Start(item.Dom, OpfElements.ItemRef, null);
        Set(element, OpfSpineItemRef.Attributes.Id, item.Id);
        Set(element, OpfSpineItemRef.Attributes.IdRef, item.IdRef);
        Set(element, OpfSpineItemRef.Attributes.Properties, string.Join(" ", item.Properties));
        if (!item.Linear || (string?)element.Attribute(OpfSpineItemRef.Attributes.Linear) == "no")
            Set(element, OpfSpineItemRef.Attributes.Linear, item.Linear ? null : "no");
        return element;
    }

    private static XElement WriteReference(OpfGuideReference reference)
    {
        XElement element = Start(reference.Dom, OpfElements.Reference, null);
        Set(element, OpfGuideReference.Attributes.Type, reference.Type);
        Set(element, OpfGuideReference.Attributes.Title, reference.Title);
        Set(element, OpfGuideReference.Attributes.Href, reference.Href);
        return element;
    }

    private static XElement Start(XElement? before, XName name, string? text)
    {
        if (before is null)
            return new XElement(name, text);
        var element = new XElement(before);
        if (text is not null && element.Value != text)
            element.Value = text;
        return element;
    }

    // Only the content of a meta element may be empty.
    private static void Set(XElement element, XName name, string? value) =>
        element.SetAttributeValue(
            name,
            string.IsNullOrWhiteSpace(value) && name != OpfMetadataMeta.Attributes.Content ? null : value
        );
}
