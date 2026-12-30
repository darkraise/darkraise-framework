using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// R6: THIRD-PARTY-NOTICES.md's libtiff section reproduces the licence of libtiff 4.7.1's LICENSE.md and the viewfax
// credit the fax code carries, and names every file ported from libtiff.
public sealed class TiffNoticesTests
{
    private const string Licence = """
        Copyright © 1988-1997 Sam Leffler
        Copyright © 1991-1997 Silicon Graphics, Inc.

        Permission to use, copy, modify, distribute, and sell this software and
        its documentation for any purpose is hereby granted without fee, provided
        that (i) the above copyright notices and this permission notice appear in
        all copies of the software and related documentation, and (ii) the names of
        Sam Leffler and Silicon Graphics may not be used in any advertising or
        publicity relating to the software without the specific, prior written
        permission of Sam Leffler and Silicon Graphics.

        THE SOFTWARE IS PROVIDED "AS-IS" AND WITHOUT WARRANTY OF ANY KIND,
        EXPRESS, IMPLIED OR OTHERWISE, INCLUDING WITHOUT LIMITATION, ANY
        WARRANTY OF MERCHANTABILITY OR FITNESS FOR A PARTICULAR PURPOSE.

        IN NO EVENT SHALL SAM LEFFLER OR SILICON GRAPHICS BE LIABLE FOR
        ANY SPECIAL, INCIDENTAL, INDIRECT OR CONSEQUENTIAL DAMAGES OF ANY KIND,
        OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS,
        WHETHER OR NOT ADVISED OF THE POSSIBILITY OF DAMAGE, AND ON ANY THEORY OF
        LIABILITY, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE
        OF THIS SOFTWARE.
        """;

    [Fact]
    public void The_libtiff_section_carries_the_licence_and_the_viewfax_credit()
    {
        string section = Words(Section());

        Assert.Contains(Words(Licence), section, StringComparison.Ordinal);
        Assert.Contains(
            Words(
                "derived, with permission, from the code in Frank Cringle's viewfax program, Copyright (C) 1990, 1995 Frank D. Cringle"
            ),
            section,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void The_libtiff_section_names_every_file_ported_from_libtiff()
    {
        string section = Section();
        string[] ported =
        [
            .. PortedFileHeaderTests
                .Ported.Where(row => row.Version.StartsWith("libtiff ", StringComparison.Ordinal))
                .Select(row => row.Path),
        ];

        Assert.NotEmpty(ported);
        Assert.All(ported, path => Assert.Contains($"`{path}`", section, StringComparison.Ordinal));
    }

    private static string Words(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Section()
    {
        string notices = File.ReadAllText(
                Path.Combine(ResamplingColourDocumentationTests.RepositoryRoot(), "THIRD-PARTY-NOTICES.md")
            )
            .ReplaceLineEndings("\n");
        const string Heading = "\n## libtiff\n";
        int start = notices.IndexOf(Heading, StringComparison.Ordinal);
        Assert.True(start >= 0, "THIRD-PARTY-NOTICES.md has no \"libtiff\" section");
        int end = notices.IndexOf("\n## ", start + Heading.Length, StringComparison.Ordinal);
        return end < 0 ? notices[start..] : notices[start..end];
    }
}
