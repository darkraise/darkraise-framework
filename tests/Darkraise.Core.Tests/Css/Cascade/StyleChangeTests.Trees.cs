using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Syntax;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// The same with shadow trees: their sheets, slots, parts and the states of custom elements.
public sealed partial class StyleChangeTests
{
    private static readonly string[] SlotNames = ["", "", "a", "b"];

    private static string TreeSelector(Random random)
    {
        string one = Compound(random, 1);
        return random.Next(24) switch
        {
            0 => ":host",
            1 => $":host({one})",
            2 => $":host-context({one})",
            3 => $":host({one}) {Complex(random, 1)}",
            4 => $":host > {one}",
            5 => $":host:has({Pick(random, ["", "> "])}{one})",
            6 => $"{one}::slotted({Compound(random, 1)})",
            7 => $"::slotted({one})",
            8 => $"slot[name=a]::slotted({one})",
            9 => $"::slotted({one})::before",
            10 => $"{one}::part(a)",
            11 => $"::part(b){Pick(random, [":hover", "", ":is(.a .b)", ":focus-within", ":not(.a)"])}",
            12 => $"x-a{one.TrimStart('d', 'i', 'v')}::part(a b)::before",
            13 => $":is(:host, {one}) {Compound(random, 1)}",
            14 => Pick(random, [":defined", ":not(:defined)", "x-a:not(:defined) *", "*:has(:defined)"]),
            15 => Pick(random, [":state(on)", "x-a:has(:state(on))", ":host(:state(on))", ":host(:state(on)) *"]),
            16 => $":host(:has({one}))",
            17 => $":host(:is({Complex(random, 1)}))",
            18 => $"::slotted(:is({Complex(random, 1)}))",
            19 => $"::slotted(:has({one}))",
            20 => Pick(random, ["::slotted(:first-child)", ":host(:last-child)", "::slotted(:nth-child(2 of .a))"]),
            21 => Pick(random, [":host(:hover)", ":host(:focus)", ":host:hover", "::slotted(:hover)", ":host(:lang(en))"]),
            22 => $":host({one})::before",
            _ => $"{one} slot, slot {one}",
        };
    }

    private static string TreeRule(Random random) =>
        random.Next(3) == 0
            ? $"{Complex(random, 0)} {{ {Pick(random, Declarations)} }}"
            : $"{TreeSelector(random)} {{ {Pick(random, Declarations)} }}";

    private static string TreeSheet(Random random) =>
        string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => TreeRule(random)));

    private static CssRule ReadRule(string text) =>
        ScriptedRules.Kept(StyleSheet.Parse(text).Rules, null) is [var rule, ..] ? rule : ReadRule("p { left: 0 }");

    // A document and the sheets that its trees and scripts take.
    private sealed class TreesOf(Random random, HtmlDocument document, StyleEngine engine)
    {
        private readonly string[] _texts = [.. Enumerable.Range(0, 3).Select(_ => TreeSheet(random))];

        private readonly ScriptedSheet[] _sheets =
        [
            .. Enumerable.Range(0, 3).Select(_ => new ScriptedSheet(StyleSheet.Parse(TreeSheet(random)).Rules)),
        ];

        internal void Attach(HtmlElement host)
        {
            var root = new HtmlShadowRoot(host, isOpen: true)
            {
                DelegatesFocus = random.Next(4) == 0,
                IsManual = random.Next(8) == 0,
            };
            if (random.Next(2) == 0)
                root.AppendChild(Style(Pick(random, _texts)));
            for (int i = random.Next(1, 3); i > 0; i--)
                root.AppendChild(Tree(document, random, random.Next(1, 5)));
            host.AttachShadow(root);
            if (random.Next(2) == 0)
                engine.Adopt(root, [_sheets[random.Next(3)]]);
            for (int i = random.Next(3); i > 0; i--)
                PutSlot(root);
            foreach (HtmlElement element in root.DescendantElements().ToList())
                Decorate(element);
        }

        private HtmlElement Style(string text)
        {
            HtmlElement style = document.CreateElement("style");
            style.AppendChild(document.CreateTextNode(text));
            return style;
        }

        private void PutSlot(HtmlShadowRoot root)
        {
            HtmlElement slot = document.CreateElement("slot");
            slot.SetAttribute("name", Pick(random, SlotNames));
            if (random.Next(2) == 0)
                slot.AppendChild(Tree(document, random, 2));
            List<HtmlElement> all = [.. root.DescendantElements().Where(e => e.LocalName is not ("style" or "input"))];
            (all.Count == 0 || random.Next(3) == 0 ? (HtmlNode)root : all[random.Next(all.Count)]).AppendChild(slot);
        }

        internal void Decorate(HtmlElement element)
        {
            switch (random.Next(6))
            {
                case 0:
                    element.SetAttribute("part", Pick(random, ["a", "b", "a b"]));
                    break;
                case 1:
                    element.SetAttribute("exportparts", Pick(random, ["a", "a:b", "b, a: a"]));
                    break;
                case 2 or 3:
                    element.SetAttribute("slot", Pick(random, SlotNames));
                    break;
            }
        }

        internal HtmlElement Host()
        {
            HtmlElement host = document.CreateElement(Pick(random, ["x-a", "x-a", "div", "p"]));
            for (int i = random.Next(3); i > 0; i--)
                host.AppendChild(Tree(document, random, random.Next(1, 4)));
            foreach (HtmlElement child in host.DescendantElements().ToList())
                Decorate(child);
            Decorate(host);
            Change(host, random);
            if (random.Next(4) > 0)
                Attach(host);
            return host;
        }

        private List<HtmlElement> All => [.. FlatTree.ComposedDescendants(document.QuerySelector("body")!).OfType<HtmlElement>()];

        internal void Mutate()
        {
            List<HtmlElement> all = All;
            HtmlElement at = all[random.Next(all.Count)];
            List<HtmlShadowRoot> roots = [.. all.Select(e => e.ShadowRoot).OfType<HtmlShadowRoot>()];
            HtmlShadowRoot? root = roots.Count == 0 ? null : roots[random.Next(roots.Count)];
            switch (random.Next(26))
            {
                case 0:
                    at.AppendChild(Tree(document, random, random.Next(1, 4)));
                    break;
                case 1:
                    at.AppendChild(Host());
                    break;
                case 2 when at.ParentNode is { } parent && at.LocalName != "body":
                    parent.InsertBefore(random.Next(2) == 0 ? Tree(document, random, 2) : Host(), at);
                    break;
                case 3 when at.ParentNode is { } parent && at.LocalName != "body" && all.Count > 6:
                    parent.RemoveChild(at);
                    break;
                case 4:
                    at.AppendChild(document.CreateTextNode("y"));
                    break;
                case 5 when at.FirstChild is { } first:
                    at.RemoveChild(first);
                    break;
                case 6:
                    engine.SetHovered(at);
                    break;
                case 7:
                    engine.SetFocused(at, visible: true);
                    break;
                case 8 when at.ShadowRoot is null && HtmlShadowRoot.CanHost(at) && at.LocalName != "body":
                    Attach(at);
                    break;
                case 9 when root is not null:
                    PutSlot(root);
                    break;
                case 10 when root?.DescendantElements().FirstOrDefault(HtmlShadowRoot.IsSlot) is { } slot:
                    if (random.Next(2) == 0)
                        slot.SetAttribute("name", Pick(random, SlotNames));
                    else
                        slot.ParentNode!.RemoveChild(slot);
                    break;
                case 11:
                    HtmlElement light = at.ShadowRoot is null ? at : at.FirstElementChild ?? at;
                    light.SetAttribute("slot", Pick(random, SlotNames));
                    break;
                case 12:
                    Decorate(at);
                    break;
                case 13 when root is { IsManual: true }:
                    if (root.DescendantElements().LastOrDefault(HtmlShadowRoot.IsSlot) is { } given)
                    {
                        root.AssignTo(given, [.. root.Host.ChildNodes.Where(node => random.Next(2) == 0)], out _);
                        engine.SlotsAssigned(root.Host);
                    }
                    break;
                case 14 when root is not null:
                    engine.Adopt(root, [.. _sheets.Where(_ => random.Next(2) == 0)]);
                    break;
                case 15:
                    engine.Adopt(document, [.. _sheets.Where(_ => random.Next(3) == 0)]);
                    break;
                case 16:
                    Write(_sheets[random.Next(3)]);
                    break;
                case 17:
                    if (
                        all.Prepend(document.QuerySelector("style")!).Where(e => e.LocalName == "style").ToList() is var styles
                        && engine.ScriptedSheetOf(styles[random.Next(styles.Count)]) is { } sheet
                    )
                        Write(sheet);
                    break;
                case 18 when at.LocalName == "x-a":
                    at.CustomState = CustomElementState.Custom;
                    engine.DefinedChanged(at);
                    break;
                case 19 when at.LocalName == "x-a":
                    at.CustomStates ??= [];
                    if (!at.CustomStates.Remove("on"))
                        at.CustomStates.Add("on");
                    engine.DefinedChanged(at);
                    break;
                case 20 or 21:
                    ChangeSheets(document, engine, random, animates: false);
                    break;
                case 22 when root is not null:
                    List<HtmlElement> own = [.. root.DescendantElements().Where(e => e.LocalName == "style")];
                    if (own.Count == 0 || random.Next(3) == 0)
                        root.InsertBefore(Style(TreeSheet(random)), root.FirstChild);
                    else if (random.Next(2) == 0)
                        own[0].ParentNode!.RemoveChild(own[0]);
                    else if (random.Next(2) == 0)
                        engine.SetDisabled(own[0], !engine.IsDisabled(own[0]));
                    else
                        own[0].AppendChild(document.CreateTextNode(TreeRule(random)));
                    break;
                default:
                    Change(at, random);
                    break;
            }
        }

        private void Write(ScriptedSheet sheet)
        {
            if (sheet.Rules.Count > 0 && random.Next(3) == 0)
            {
                sheet.RemoveAt(random.Next(sheet.Rules.Count));
                engine.SheetChanged(sheet);
                return;
            }
            CssRule rule = ReadRule(TreeRule(random));
            if (random.Next(3) == 0)
            {
                sheet.Insert(random.Next(sheet.Rules.Count + 1), rule, 10);
                engine.SheetChanged(sheet);
                return;
            }
            sheet.Insert(sheet.Rules.Count, rule, 10);
            engine.RuleAppended(sheet, rule);
        }
    }

    private static string Written(HtmlNode node, int depth)
    {
        if (node is HtmlTextNode text)
            return $"{new string(' ', depth)}'{text.Text}'\n";
        string own = node is HtmlElement element
            ? $"{element.LocalName} {string.Join(' ', element.Attributes.Select(a => $"{a.Name}='{a.Value}'"))}{(element.IsDefined ? "" : " undefined")}"
            : node.GetType().Name
                + (node is HtmlShadowRoot { Adopted: IReadOnlyList<ScriptedSheet> adopted } ? TextOf(adopted) : "");
        string inside = (node as HtmlElement)?.ShadowRoot is { } root ? Written(root, depth + 1) : "";
        return $"{new string(' ', depth)}{own}\n{inside}{string.Concat(node.ChildNodes.Select(child => Written(child, depth + 1)))}";
    }

    private static string TextOf(IReadOnlyList<ScriptedSheet> sheets) =>
        " adopts "
        + string.Join(
            " | ",
            sheets
                .SelectMany(sheet => sheet.Rules.OfType<CssStyleRule>())
                .Select(rule =>
                    $"{CssComponentWriter.Write(rule.Prelude)}{{{string.Join(';', rule.Declarations.Select(d => $"{d.Name}:{CssComponentWriter.Write(d.Value)}"))}}}"
                )
        );

    private static string? CompareTrees(int seed)
    {
        var random = new Random(seed);
        string sheet = Sheet(random) + TreeSheet(random);
        HtmlDocument document = HtmlDocument.Parse(
            $"{(seed % 4 == 0 ? "" : "<!DOCTYPE html>")}<style>{sheet}</style><body></body>"
        );
        using var engine = new StyleEngine(document) { Motion = seed % 3 == 0 ? new StyleMotion() : null };
        var trees = new TreesOf(random, document, engine);
        for (int i = 0; i < 3; i++)
            document.QuerySelector("body")!.AppendChild(random.Next(4) == 0 ? Tree(document, random, 4) : trees.Host());
        engine.Update();
        for (int step = 0; step < 6; step++)
        {
            for (int i = random.Next(1, 4); i > 0; i--)
                trees.Mutate();
            if (seed % 5 == 0)
                Interrupt(engine, random);
            List<string> updated = Snapshot(document, engine);
            using var fresh = new StyleEngine(document, CssMedia.Default, loadSheet: null, observe: false);
            fresh.SetHovered(engine.Context.Hovered);
            fresh.SetFocused(engine.Context.Focused, visible: true);
            Hand(document, engine, fresh);
            List<string> whole = Snapshot(document, fresh);
            for (int i = 0; i < whole.Count; i++)
                if (whole[i] != updated[i])
                    return $"seed {seed} step {step}: {updated[i]} and not {whole[i]}\n{TextOf(engine.Adopted)}\n{Written(document, 0)}";
        }
        return null;
    }

    [Fact]
    public void A_restyle_equals_one_of_the_document_in_shadow_trees_too()
    {
        for (int seed = FirstSeed; seed < FirstSeed + Seeds; seed++)
            Assert.Null(CompareTrees(seed));
    }

    // A document whose element h has a shadow tree of the markup; ids in the tree are found as well.
    private sealed class OneTree : IDisposable
    {
        internal OneTree(string css, string tree, string light = "<p id=p>x</p>", string doctype = "<!DOCTYPE html>")
        {
            Document = HtmlDocument.Parse($"{doctype}<style>{css}</style><main id=m><div id=h>{light}</div><i id=o></i></main>");
            Engine = new StyleEngine(Document);
            var root = new HtmlShadowRoot(this["h"], isOpen: true) { DelegatesFocus = true };
            HtmlNode holder = HtmlDocument.Parse("<body>" + tree).Body!;
            while (holder.FirstChild is { } child)
                root.AppendChild(child);
            this["h"].AttachShadow(root);
            Engine.Update();
        }

        internal HtmlDocument Document { get; }

        internal StyleEngine Engine { get; }

        internal HtmlElement this[string id] =>
            FlatTree.ComposedDescendants(Document).OfType<HtmlElement>().First(element => element.IdText == id);

        internal string Value(string id, string property) => Engine.GetComputedStyle(this[id]).GetPropertyValue(property);

        public void Dispose() => Engine.Dispose();
    }

    // The elements styled again for a class of one element. What is in the host is styled with it: the tree and what it shows.
    [Theory]
    [InlineData("", ".x .deep { left: 0 }", "in", 1)]
    [InlineData("", ".x { left: 0 }", "p", 0)]
    [InlineData(".x { left: 0 }", "", "in", 0)]
    [InlineData("", ".x { left: 0 }", "h", 0)]
    [InlineData("", ":host(.x) { left: 0 }", "h", 5)]
    [InlineData("", ":host(.x) { left: 0 }", "o", 0)]
    [InlineData("", "::slotted(.x) { left: 0 }", "p", 1)]
    [InlineData("", "::slotted(.x) { left: 0 }", "s", 0)]
    [InlineData("", ":host-context(.x) { left: 0 }", "o", 1)]
    [InlineData("#h::part(q):is(.x) { left: 0 }", "", "in", 2)]
    [InlineData("", ":host:has(.x) { left: 0 }", "in", 1)]
    public void A_change_styles_what_the_sheets_of_shadow_trees_reach(string css, string sheet, string id, int restyled)
    {
        using var page = new OneTree(css, $"<style>{sheet}</style><b id=in part=q><i class=deep>y</i></b><slot id=s></slot>");
        // The style element has a style too, which nothing here restyles alone.
        page[id].SetAttribute("class", "x");
        bool isDirty = page.Engine.IsDirty;
        page.Engine.Update();
        Assert.Equal(restyled + (restyled == 5 ? 1 : 0), isDirty ? page.Engine.RestyledCount : 0);
    }

    [Fact]
    public void An_element_that_a_slot_shows_beside_others_is_styled_alone()
    {
        using var page = new OneTree("", "<slot id=s><b>instead</b></slot>");
        page["h"].AppendChild(page.Document.CreateElement("p"));
        page.Engine.Update();
        Assert.Equal(1, page.Engine.RestyledCount);
    }

    // The slot of a slot that shows others is not shown, and neither is what it would show.
    [Fact]
    public void What_only_an_unshown_slot_shows_inherits_nothing()
    {
        using var page = new OneTree("#h { --v: 1 }", "<slot id=a name=a><slot id=b></slot></slot>", "<p id=p></p><u id=u></u>");
        Assert.Equal("1", page.Value("p", "--v"));
        page["u"].SetAttribute("slot", "a");
        Assert.Equal("", page.Value("p", "--v"));
        page["u"].RemoveAttribute("slot");
        Assert.Equal("1", page.Value("p", "--v"));
    }

    [Fact]
    public void What_is_hovered_moves_with_its_slot()
    {
        using var page = new OneTree("#m:hover { left: 1px }", "<b id=b></b><slot id=s></slot>");
        page.Engine.SetHovered(page["p"]);
        Assert.Equal("1px", page.Value("m", "left"));
        page["s"].SetAttribute("name", "none");
        Assert.Equal("auto", page.Value("m", "left"));
        page["s"].RemoveAttribute("name");
        Assert.Equal("1px", page.Value("m", "left"));
    }

    [Fact]
    public void A_host_that_takes_the_focus_for_its_tree_is_focused()
    {
        using var page = new OneTree("#h:focus { left: 1px }", "<b id=b></b>");
        page.Engine.SetFocused(page["b"], visible: true);
        Assert.Equal("1px", page.Value("h", "left"));
        page.Engine.SetFocused(null, visible: true);
        Assert.Equal("auto", page.Value("h", "left"));
    }

    [Fact]
    public void A_shadow_tree_has_the_language_and_direction_of_its_host()
    {
        using var page = new OneTree("", "<style>b:lang(de) { left: 1px } b:dir(rtl) { top: 1px }</style><b id=b></b>");
        page["m"].SetAttribute("lang", "de");
        page["m"].SetAttribute("dir", "rtl");
        Assert.Equal("1px", page.Value("b", "left"));
        Assert.Equal("1px", page.Value("b", "top"));
        page["m"].RemoveAttribute("lang");
        Assert.Equal("auto", page.Value("b", "left"));
    }

    // Names without their case, lengths without their unit and the user agent's own quirks.
    [Theory]
    [InlineData("", "5px", "5px")]
    [InlineData("<!DOCTYPE html>", "auto", "auto")]
    public void Quirks_mode_is_that_of_shadow_trees_too(string doctype, string named, string slotted)
    {
        using var page = new OneTree(
            "",
            "<style>.A { left: 5px } .b { width: 5 } ::slotted(.C) { left: 5px }</style><b id=b class='a b'></b><slot></slot>",
            "<p id=p class=c>x</p>",
            doctype
        );
        Assert.Equal(named, page.Value("b", "left"));
        Assert.Equal(named, page.Value("b", "width"));
        Assert.Equal(slotted, page.Value("p", "left"));
        page["b"].SetAttribute("class", "z");
        Assert.Equal("auto", page.Value("b", "left"));
    }

    // Two documents can hold one sheet, read otherwise by a document in quirks mode.
    [Fact]
    public void A_sheet_that_two_documents_have_is_read_by_the_mode_of_each()
    {
        var sheet = new ScriptedSheet(StyleSheet.Parse("p { width: 5 }").Rules);
        string Width(string doctype)
        {
            HtmlDocument document = HtmlDocument.Parse(doctype + "<p id=p>");
            using var engine = new StyleEngine(document);
            engine.Adopt(document, [sheet]);
            return engine.GetComputedStyle(document.GetElementById("p")!).GetPropertyValue("width");
        }
        Assert.Equal("5px", Width(""));
        Assert.Equal("auto", Width("<!DOCTYPE html>"));
        Assert.Equal("5px", Width(""));
    }

    // Trees of one sheet have one set of rules, and an answer to its :has() each.
    [Fact]
    public void Trees_that_share_a_sheet_answer_has_for_themselves()
    {
        HtmlDocument document = HtmlDocument.Parse("<!DOCTYPE html><div id=a></div><div id=b></div>");
        using var engine = new StyleEngine(document);
        var sheet = new ScriptedSheet(StyleSheet.Parse(":host:has(u) { left: 1px }").Rules);
        HtmlElement[] hosts = [document.GetElementById("a")!, document.GetElementById("b")!];
        foreach (HtmlElement host in hosts)
        {
            var root = new HtmlShadowRoot(host, isOpen: true);
            host.AttachShadow(root);
            engine.Adopt(root, [sheet]);
        }
        string Lefts() => string.Join(' ', hosts.Select(host => engine.GetComputedStyle(host).GetPropertyValue("left")));
        Assert.Equal("auto auto", Lefts());
        HtmlElement asked = document.CreateElement("u");
        hosts[1].ShadowRoot!.AppendChild(asked);
        Assert.Equal("auto 1px", Lefts());
        hosts[0].ShadowRoot!.AppendChild(asked);
        Assert.Equal("1px auto", Lefts());
    }

    // The element that sets the property has the same value after its registration went; its children have it now.
    [Fact]
    public void A_property_that_is_registered_no_more_is_inherited()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<!DOCTYPE html><style>@property --w { syntax: '*'; inherits: false } #a { --w: 1 }</style><div id=a><p id=b></p></div>"
        );
        using var engine = new StyleEngine(document);
        string Value() => engine.GetComputedStyle(document.GetElementById("b")!).GetPropertyValue("--w");
        Assert.Equal("", Value());
        ScriptedSheet sheet = engine.ScriptedSheetOf(document.QuerySelector("style")!)!;
        sheet.RemoveAt(0);
        engine.SheetChanged(sheet);
        Assert.Equal("1", Value());
    }

    [Theory]
    [InlineData(":host:has(+ i) b")]
    [InlineData(":has(~ i) b")]
    [InlineData("div + :host b")]
    public void What_is_beside_a_host_is_nothing_to_its_tree(string selector)
    {
        using var page = new OneTree("", $"<style>{selector} {{ left: 1px }}</style><b id=b></b>");
        page["m"].InsertBefore(page.Document.CreateElement("div"), page["h"]);
        Assert.Equal("auto", page.Value("b", "left"));
    }
}
