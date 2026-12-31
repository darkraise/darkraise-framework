using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

public static class ZipArchiveExt
{
    public static void CreateEntry(this ZipArchive archive, string file, string content)
    {
        var data = Format.Constants.DefaultEncoding.GetBytes(content);
        archive.CreateEntry(file, data);
    }

    public static void CreateEntry(this ZipArchive archive, string file, byte[] data)
    {
        var entry = archive.CreateEntry(file);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }

    /// <summary>Creates the entry <paramref name="file"/> compressed at <paramref name="level"/> and writes <paramref name="data"/> to it.</summary>
    /// <param name="archive">The archive to add the entry to.</param>
    /// <param name="file">The entry's path in the archive.</param>
    /// <param name="data">The entry's content.</param>
    /// <param name="level">The compression level; <see cref="CompressionLevel.NoCompression"/> stores the data.</param>
    public static void CreateEntry(this ZipArchive archive, string file, byte[] data, CompressionLevel level)
    {
        var entry = archive.CreateEntry(file, level);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }

    /// <summary>
    /// ZIP's are slash-side sensitive and ZIP's created on Windows and Linux can contain their own variation.
    /// </summary>
    public static ZipArchiveEntry GetEntryImproved(this ZipArchive archive, string entryName)
    {
        var entry = TryGetEntryImproved(archive, entryName);
        return entry ?? throw new EpubParseException($"{entryName} file not found in archive.");
    }

    public static ZipArchiveEntry? TryGetEntryImproved(this ZipArchive archive, string entryName)
    {
        // The zip specs says all file paths in an archive should be relative.
        // That is, they should not include a leading '/' character.
        // Therefore for performance reasons to maximize a match on first attempt
        // exclude it initially and try with a leading slash in the later attempts.
        if (entryName.StartsWith('/') || entryName.StartsWith('\\'))
        {
            entryName = entryName[1..];
        }

        var entry = archive.GetEntry(entryName);

        if (entry == null)
        {
            var namesToTry = new List<string>
            {
                "/" + entryName,
                "\\" + entryName,
                // I've seen epubs, where manifest href's are url encoded, but files in archive not.
                Uri.UnescapeDataString(entryName),
            };

            // Such epubs aren't common, but zip archives created on windows uses backslashes.
            // That could happen if an epub is re-archived manually.
            foreach (
                var newName in new[] { entryName.Replace(@"\", "/"), entryName.Replace("/", @"\") }.Where(newName =>
                    newName != entryName
                )
            )
            {
                namesToTry.Add(newName);
                namesToTry.Add(Uri.UnescapeDataString(newName));
            }

            foreach (var newName in namesToTry)
            {
                entry = archive.GetEntry(newName);
                if (entry != null)
                {
                    break;
                }
            }
        }

        return entry;
    }

    public static byte[] LoadBytes(this ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntryImproved(entryName);
        using var stream = entry.Open();
        var data = stream.ReadToEnd();
        return data;
    }

    public static string LoadText(this ZipArchive archive, string entryName)
    {
        var data = archive.LoadBytes(entryName).TrimEncodingPreamble();
        var str = Format.Constants.DefaultEncoding.GetString(data, 0, data.Length);
        return str;
    }

    public static XDocument LoadXml(this ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntryImproved(entryName);

        using var stream = entry.Open();
        var xml = LoadXDocumentWithoutDtd(stream, entryName);
        return xml;
    }

    public static XDocument LoadXml(Stream stream, string entryName) => LoadXDocumentWithoutDtd(stream, entryName);

    public static XDocument LoadHtml(this ZipArchive archive, string entryName)
    {
        var html = archive.LoadText(entryName);
        return LoadXDocumentWithoutDtd(html, entryName);
    }

    /// <summary>
    /// Loads the given xml into an XDocument without loading external DTD definitions (which seems to not work in some cases).
    /// </summary>
    private static XDocument LoadXDocumentWithoutDtd(string xml, string entryPath)
    {
        using var stream = new MemoryStream(Format.Constants.DefaultEncoding.GetBytes(xml));
        return LoadXDocumentWithoutDtd(stream, entryPath);
    }

    /// <summary>
    /// Loads the given stream into a XDocument without loading external DTD definitions (which seems to not work in some cases),
    /// refusing an element nested deeper than <see cref="DepthLimitedXmlReader.MaxDepth"/> levels.
    /// </summary>
    private static XDocument LoadXDocumentWithoutDtd(Stream stream, string entryPath)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore };
        using var reader = new DepthLimitedXmlReader(XmlReader.Create(stream, settings), entryPath);
        return XDocument.Load(reader);
    }

    private sealed class DepthLimitedXmlReader(XmlReader inner, string entryPath) : XmlReader
    {
        public const int MaxDepth = 256;

        public override int AttributeCount => inner.AttributeCount;
        public override string BaseURI => inner.BaseURI;
        public override int Depth => inner.Depth;
        public override bool EOF => inner.EOF;
        public override bool IsEmptyElement => inner.IsEmptyElement;
        public override string LocalName => inner.LocalName;
        public override string NamespaceURI => inner.NamespaceURI;
        public override XmlNameTable NameTable => inner.NameTable;
        public override XmlNodeType NodeType => inner.NodeType;
        public override string Prefix => inner.Prefix;
        public override ReadState ReadState => inner.ReadState;
        public override string Value => inner.Value;

        public override bool Read()
        {
            if (!inner.Read())
            {
                return false;
            }

            if (inner.NodeType == XmlNodeType.Element && inner.Depth + 1 > MaxDepth)
            {
                throw new EpubParseException($"XML nesting deeper than {MaxDepth} levels in '{entryPath}'.");
            }

            return true;
        }

        public override string GetAttribute(int i) => inner.GetAttribute(i);

        public override string? GetAttribute(string name) => inner.GetAttribute(name);

        public override string? GetAttribute(string name, string? namespaceURI) => inner.GetAttribute(name, namespaceURI);

        public override string? LookupNamespace(string prefix) => inner.LookupNamespace(prefix);

        public override bool MoveToAttribute(string name) => inner.MoveToAttribute(name);

        public override bool MoveToAttribute(string name, string? ns) => inner.MoveToAttribute(name, ns);

        public override bool MoveToElement() => inner.MoveToElement();

        public override bool MoveToFirstAttribute() => inner.MoveToFirstAttribute();

        public override bool MoveToNextAttribute() => inner.MoveToNextAttribute();

        public override bool ReadAttributeValue() => inner.ReadAttributeValue();

        public override void ResolveEntity() => inner.ResolveEntity();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
