using System.Text;

namespace Darkraise.Tests.Documents.FictionBook;

internal static class FictionBookFixture
{
    internal const string Picture =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    /// <summary>A book that has most of what the format has.</summary>
    internal static string Whole { get; } =
        Wrap(
            """
            <body>
            <title><p>The Book</p><p>of Tests</p></title>
            <epigraph><p>Before all</p><text-author>Someone</text-author></epigraph>
            <section id="one">
              <title><p>One</p></title>
              <epigraph><poem><stanza><v>First line</v><v>Second line</v></stanza></poem></epigraph>
              <p>Plain <strong>strong <emphasis>both</emphasis></strong> and <a l:href="#n1" type="note">[1]</a>.</p>
              <empty-line/>
              <image l:href="#picture.png" alt="A dot" title="Dot"/>
              <subtitle>* * *</subtitle>
              <cite id="said"><p>Quoted</p><text-author>Speaker</text-author></cite>
              <table><tr><th>Head</th><td colspan="2" align="right">Cell</td></tr></table>
            </section>
            <section>
              <title><p>Two</p></title>
              <section><p>See <a l:href="#said">there</a> or <a l:href="https://example.com/">here</a>.</p></section>
              <section><title><p>Inside</p></title><p>H<sub>2</sub>O, <code>x = 1</code></p></section>
            </section>
            </body>
            <body name="notes">
            <title><p>Notes</p></title>
            <section id="n1"><title><p>1</p></title><p>What the note says.</p></section>
            </body>
            """
        );

    internal static byte[] Bytes => Encoding.UTF8.GetBytes(Whole);

    internal static string Wrap(string bodies) =>
        $"""
            <?xml version="1.0" encoding="utf-8"?>
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0" xmlns:l="http://www.w3.org/1999/xlink">
            <description>
            <title-info>
            <genre>sf</genre><genre>adventure</genre>
            <author><first-name>Anna</first-name><middle-name>B.</middle-name><last-name>Clark</last-name></author>
            <author><nickname>Dee</nickname></author>
            <book-title>The Book of Tests</book-title>
            <annotation><p>What it is <strong>about</strong>.</p><p>And more.</p></annotation>
            <keywords>testing, books</keywords>
            <coverpage><image l:href="#picture.png"/></coverpage>
            <lang>en</lang><src-lang>fr</src-lang>
            <translator><first-name>Tom</first-name><last-name>Ray</last-name></translator>
            <sequence name="Tests" number="3"/>
            </title-info>
            <document-info>
            <author><nickname>maker</nickname></author><program-used>hand</program-used>
            <date value="2020-02-03">3 February</date><id>ABC-1</id><version>1.1</version>
            </document-info>
            <publish-info><publisher>House</publisher><city>Town</city><year>2019</year><isbn>978-0-00-000000-2</isbn></publish-info>
            </description>
            {bodies}
            <binary id="picture.png" content-type="image/png">{Picture}</binary>
            </FictionBook>
            """;
}
