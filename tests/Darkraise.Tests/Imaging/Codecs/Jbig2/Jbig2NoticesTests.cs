using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// THIRD-PARTY-NOTICES.md's PDFium section names every file of the codec ported from PDFium, and it and the corpus's section carry the
// copyright lines and conditions of their licences.
public sealed class Jbig2NoticesTests
{
    [Fact]
    public void The_PDFium_section_names_every_ported_file()
    {
        string section = Section("PDFium");
        string[] ported =
        [
            .. PortedFileHeaderTests
                .Ported.Where(row =>
                    row.Origin.StartsWith("https://pdfium.googlesource.com/", StringComparison.Ordinal)
                    && row.Path.Contains("/Jbig2/", StringComparison.Ordinal)
                )
                .Select(row => row.Path),
        ];

        Assert.Equal(12, ported.Length);
        Assert.All(ported, path => Assert.Contains($"`{Path.GetFileName(path)}`", section, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PDFium", "Copyright 2014 The PDFium Authors")]
    [InlineData("PDFium", "Original code copyright 2014 Foxit Software Inc.")]
    [InlineData("PDFium", "Neither the name of Google Inc. nor the names of its contributors may be used to endorse")]
    [InlineData("JBIG2 conformance corpora", "Copyright (c) 2018-2026, the SerenityOS developers.")]
    [InlineData("JBIG2 conformance corpora", "Redistributions in binary form must reproduce the above copyright notice")]
    public void A_section_carries_its_licence(string heading, string text) =>
        Assert.Contains(text, Section(heading), StringComparison.Ordinal);

    // The section's words, one space between two.
    private static string Section(string heading)
    {
        string notices = File.ReadAllText(
                Path.Combine(ResamplingColourDocumentationTests.RepositoryRoot(), "THIRD-PARTY-NOTICES.md")
            )
            .ReplaceLineEndings("\n");
        int start = notices.IndexOf($"\n## {heading}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"THIRD-PARTY-NOTICES.md has no \"{heading}\" section");
        int end = notices.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        string section = end < 0 ? notices[start..] : notices[start..end];
        return string.Join(' ', section.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
