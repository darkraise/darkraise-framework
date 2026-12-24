using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// THIRD-PARTY-NOTICES.md's OpenJPEG section reproduces the LICENSE of OpenJPEG 2.5.4 and the holders its ported sources
// name besides, and names every file ported from it.
public sealed class Jpeg2000NoticesTests
{
    private const string Licence = """
        The copyright in this software is being made available under the 2-clauses
        BSD License, included below. This software may be subject to other third
        party and contributor rights, including patent rights, and no such rights
        are granted under this license.

        Copyright (c) 2002-2014, Universite catholique de Louvain (UCL), Belgium
        Copyright (c) 2002-2014, Professor Benoit Macq
        Copyright (c) 2003-2014, Antonin Descampe
        Copyright (c) 2003-2009, Francois-Olivier Devaux
        Copyright (c) 2005, Herve Drolon, FreeImage Team
        Copyright (c) 2002-2003, Yannick Verschueren
        Copyright (c) 2001-2003, David Janssens
        Copyright (c) 2011-2012, Centre National d'Etudes Spatiales (CNES), France
        Copyright (c) 2012, CS Systemes d'Information, France

        All rights reserved.

        Redistribution and use in source and binary forms, with or without
        modification, are permitted provided that the following conditions
        are met:
        1. Redistributions of source code must retain the above copyright
           notice, this list of conditions and the following disclaimer.
        2. Redistributions in binary form must reproduce the above copyright
           notice, this list of conditions and the following disclaimer in the
           documentation and/or other materials provided with the distribution.

        THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS `AS IS'
        AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
        IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
        ARE DISCLAIMED.  IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
        LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
        CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
        SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
        INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
        CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
        ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
        POSSIBILITY OF SUCH DAMAGE.
        """;

    [Fact]
    public void The_OpenJPEG_section_carries_the_licence()
    {
        Assert.Contains(Words(Licence), Words(Section()), StringComparison.Ordinal);
    }

    // The high throughput block decoder and its tables have holders of their own, under the same licence.
    [Theory]
    [InlineData("Copyright (c) 2021, Aous Naman")]
    [InlineData("Copyright (c) 2021, Kakadu Software Pty Ltd, Australia")]
    [InlineData("Copyright (c) 2021, The University of New South Wales, Australia")]
    [InlineData("Copyright (c) 2007, Jonathan Ballard")]
    [InlineData("Copyright (c) 2017, IntoPIX SA")]
    public void The_OpenJPEG_section_names_the_other_holders(string holder) =>
        Assert.Contains(holder, Section(), StringComparison.Ordinal);

    [Fact]
    public void The_OpenJPEG_section_names_every_file_ported_from_it()
    {
        string section = Section();
        string[] ported =
        [
            .. PortedFileHeaderTests
                .Ported.Where(row => row.Version.StartsWith("OpenJPEG ", StringComparison.Ordinal))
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
        const string Heading = "\n## OpenJPEG\n";
        int start = notices.IndexOf(Heading, StringComparison.Ordinal);
        Assert.True(start >= 0, "THIRD-PARTY-NOTICES.md has no \"OpenJPEG\" section");
        int end = notices.IndexOf("\n## ", start + Heading.Length, StringComparison.Ordinal);
        return end < 0 ? notices[start..] : notices[start..end];
    }
}
