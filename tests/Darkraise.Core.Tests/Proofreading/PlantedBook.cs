using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Tests.Documents.Epub.Checking;

namespace Darkraise.Tests.Proofreading;

/// <summary>An error of the book, in places of the text as a reader sees it.</summary>
internal sealed record PlantedError(string Document, int Passage, int Start, string Wrong, string Right);

/// <summary>
/// A Russian book with 50 errors. In its source <c>[[wrong|right]]</c> is an error. The texts are read with an XML reader, so they
/// do not depend on the code under test.
/// </summary>
internal static partial class PlantedBook
{
    internal const string First = "OEBPS/ch1.xhtml";
    internal const string Second = "OEBPS/ch 2.xhtml";

    /// <summary>What is not text, and a passage in another language; both have errors that nobody is to find.</summary>
    private const string Aside =
        "<pre>Дети играет</pre><p xml:lang=\"en\" lang=\"en\">The childrens was playing <a href=\"ch%202.xhtml\">outside</a>.</p>";

    private static readonly string[] FirstBlocks =
    [
        "<h1 id=\"c1\">Утро на реке</h1>",
        """
        <p id="p1">Дети [[игра<i>ет</i>|играют]] во дворе с самого утра. Мне очень [[нра&#xAD;виться|нравится]] смотреть на воду.
          Отец обещал вернуться домой [[по позже|попозже]]. Мы решили [[остатся|остаться]] здесь до конца лета.
          На лугу [[пасётся|пасутся]] белые и рыжие коровы.</p>
        """,
        """
        <p>Старый мост построил ещё мой [[деда|дед]]. Бабушка [[испёк|испекла]] к ужину большой пирог с рыбой. Когда
        стемнело[[|,]] мы зажгли лампу на столе. Он сказал[[|,]] что вернётся к обеду. Лодка стояла у берега[[|,]] и вода тихо
        билась о её борта.</p>
        """,
        """
        <p>Я не знаю[[|,]] где лежит твой старый ключ. Соседи купили новую [[маш<!-- i -->ина|машину]] и поставили её у ворот. Из
        окна видно [[высокая|высокую]] башню старой крепости. Мы долго шли по [[узкий|узкой]] дороге через поле.
        <br/>Учитель [[объеснил|объяснил]] нам новое правило ещё раз.</p>
        """,
        Aside,
        """
        <p>На завтрак у нас была [[коша|каша]] с молоком. Сестра пишет письма [[карандошом|карандашом]] на жёлтой бумаге. Поезд
        [[опаздал|опоздал]] почти на целый час. Вчера [[веч ером|вечером]] шёл сильный дождь. <![CDATA[Собака [[лежат|лежит]] у порога & ждёт]]>
        <![CDATA[хозяина]]>.</p>
        """,
        """
        <p>Мы [[пашли|пошли]] в лес за грибами и ягодами. [[зимой|Зимой]] озеро покрывается толстым слоем льда. Он положил книгу на
        [[стола|стол]] и вышел из комнаты. В комнате было темно[[|,]] потому что лампа погасла. Эту историю рассказал мне
        <em>[[старая|старый]]</em> рыбак.</p>
        """,
    ];

    private static readonly string[] SecondBlocks =
    [
        "<h1>Дорога в гору</h1>",
        """
        <p>Нам нужно [[встретится|встретиться]] завтра у входа в музей. Она [[учиться|учится]] в школе на соседней улице. Кот поймал
        [[мыш|мышь]] и принёс её на кухню. Утром на траве [[лежала|лежал]] первый иней. Река в этом месте [[глубоки&#1081;|глубокая]] и
        быстрая.</p>
        """,
        """
        <p>Если завтра будет тепло[[|,]] мы поедем на дачу. Мальчик [[ни когда|никогда]] не видел моря. Путники остановились,
        [[что бы|чтобы]] напоить лошадей. Дождь кончился, и [[по
           этому|поэтому]] мы вышли гулять. Кто[[ |-]]то громко постучал в нашу дверь.</p>
        """,
        """
        <blockquote>Над крышами [[летела|летел]] густой серый дым. Врач велел ей больше [[отдыхат|отдыхать]] и гулять. Мы купили хлеб,
        сыр и [[бутылка|бутылку]] молока. Все окна в доме [[была|были]] закрыты. Птицы [[улетел|улетели]] на юг ещё в
        сентябре.</blockquote>
        """,
        """
        <p>Ветер [[срывали|срывал]] с деревьев последние листья. Он открыл дверь и [[увидели|увидел]] незнакомого человека. Моя подруга
        [[хороша|хорошо]] говорит по-немецки. Письмо пришло только через две [[неделя|недели]]. Хозяйка поставила на стол чайник и
        [[чашка|чашки]].</p>
        """,
        """
        <p>Старик сидел на скамейке и [[читала|читал]] газету. Нам [[придёться|придётся]] подождать следующего поезда. В саду цвели
        яблони[[|,]] и пахло мёдом. Я давно [[нечего|ничего]] не слышал о нём. Дорога <b>[[по <i>степенно</i>|постепенно]]</b> поднималась в
        гору.</p>
        """,
    ];

    internal static IReadOnlyList<PlantedError> Errors { get; } =
    [.. ErrorsOf(First, FirstBlocks), .. ErrorsOf(Second, SecondBlocks)];

    /// <summary>The passages of the book in its language, and what they are without errors.</summary>
    internal static IReadOnlyList<(string Wrong, string Right)> Passages { get; } =
    [
        .. FirstBlocks
            .Concat(SecondBlocks)
            .Where(block => block != Aside)
            .Select(block => (ReadText(Choose(block, "$1")), ReadText(Choose(block, "$2")))),
    ];

    internal static EpubFixtureBuilder Create(bool hasErrors = true)
    {
        XNamespace opf = "http://www.idpf.org/2007/opf";
        return EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry(First, Write(FirstBlocks, hasErrors))
            .WithEntry(Second, Write(SecondBlocks, hasErrors))
            .WithOpf(document =>
            {
                document.Descendants().Single(element => element.Name.LocalName == "language").Value = "ru-RU";
                document
                    .Descendants(opf + "manifest")
                    .Single()
                    .Add(
                        new XElement(
                            opf + "item",
                            new XAttribute("id", "ch2"),
                            new XAttribute("href", "ch%202.xhtml"),
                            new XAttribute("media-type", "application/xhtml+xml")
                        )
                    );
                document
                    .Descendants(opf + "spine")
                    .Single()
                    .Add(new XElement(opf + "itemref", new XAttribute("idref", "ch2"), new XAttribute("linear", "no")));
                return document;
            });
    }

    /// <summary>The texts of the blocks of a document, as they are read.</summary>
    internal static string[] ReadBlocks(byte[] document) =>
        [
            .. XDocument
                .Parse(
                    Encoding.UTF8.GetString(document).Replace("<br/>", " ", StringComparison.Ordinal),
                    LoadOptions.PreserveWhitespace
                )
                .Root!.Elements()
                .Single(element => element.Name.LocalName == "body")
                .Elements()
                .Select(element => Clean(element.Value)),
        ];

    private static byte[] Write(string[] blocks, bool hasErrors) =>
        Encoding.UTF8.GetBytes(
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head><title>Глава</title></head>
              <body>{Choose(string.Join('\n', blocks), hasErrors ? "$1" : "$2")}</body>
            </html>
            """
        );

    private static IEnumerable<PlantedError> ErrorsOf(string document, string[] blocks)
    {
        for (int passage = 0; passage < blocks.Length; passage++)
        {
            string marked = ReadText(Choose(blocks[passage], "\uE000$1\uE001"));
            string[] rights = [.. Error.Matches(blocks[passage]).Select(match => match.Groups[2].Value)];
            for (int i = 0; i < rights.Length; i++)
            {
                int start = marked.IndexOf('\uE000'),
                    end = marked.IndexOf('\uE001');
                yield return new PlantedError(document, passage, start, marked[(start + 1)..end], rights[i]);
                marked = marked.Remove(end, 1).Remove(start, 1);
            }
        }
    }

    private static string Choose(string block, string side) => Error.Replace(block, side);

    private static string ReadText(string block) =>
        Clean(
            XElement
                .Parse($"<x>{block.Replace("<br/>", " ", StringComparison.Ordinal)}</x>", LoadOptions.PreserveWhitespace)
                .Value
        );

    private static string Clean(string text) =>
        WhiteSpace.Replace(text.Replace("\u00AD", "", StringComparison.Ordinal), " ").Trim();

    [GeneratedRegex(@"\[\[([^|\]]*)\|([^\]]*)\]\]")]
    private static partial Regex Error { get; }

    [GeneratedRegex("[ \t\r\n]+")]
    private static partial Regex WhiteSpace { get; }
}
