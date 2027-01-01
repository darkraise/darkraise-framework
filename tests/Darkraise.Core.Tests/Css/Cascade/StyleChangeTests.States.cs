using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// What the attributes of form controls, and of what is around them, say to pseudo-classes.
public sealed partial class StyleChangeTests
{
    private static readonly string[] Controls =
    [
        "form",
        "fieldset",
        "legend",
        "select",
        "optgroup",
        "option",
        "option",
        "input",
        "input",
        "button",
        "textarea",
        "details",
        "a",
        "p",
    ];

    private static readonly string[] States =
    [
        ":checked",
        ":disabled",
        ":enabled",
        ":required",
        ":optional",
        ":read-only",
        ":read-write",
        ":open",
        ":any-link",
        ":lang(fr)",
        ":dir(rtl)",
        ":indeterminate",
        ":nth-child(odd of :checked)",
        ":not(:enabled)",
        ":is(:checked, :disabled)",
        ":has(:checked)",
        ":has(> :disabled)",
        ":not(:has(+ :enabled))",
    ];

    private static readonly string[] StateAttributes =
    [
        "checked",
        "disabled",
        "required",
        "readonly",
        "contenteditable",
        "open",
        "href",
        "multiple",
        "selected",
        "lang=fr",
        "lang=en",
        "dir=rtl",
        "size=4",
        "type=text",
        "type=radio",
        "type=checkbox",
    ];

    private static void ChangeState(HtmlElement element, Random random)
    {
        string[] attribute = Pick(random, StateAttributes).Split('=');
        if (random.Next(2) == 0)
            element.RemoveAttribute(attribute[0]);
        else
            element.SetAttribute(attribute[0], attribute.Length > 1 ? attribute[1] : "");
    }

    private static string StateSelector(Random random)
    {
        string selector = "";
        for (int i = random.Next(1, 4); i > 0; i--)
        {
            string compound = (random.Next(2) == 0 ? Pick(random, Controls) : "") + Pick(random, [.. States, "", ".a"]);
            selector += (compound.Length == 0 ? "*" : compound) + (i > 1 ? Pick(random, [" ", " > ", " + ", " ~ "]) : "");
        }
        return selector;
    }

    [Fact]
    public void A_state_of_a_control_restyles_what_the_whole_document_would()
    {
        for (int seed = FirstSeed; seed < FirstSeed + 2 * Seeds; seed++)
        {
            var random = new Random(seed);
            string sheet = string.Concat(
                Enumerable.Range(0, random.Next(1, 6)).Select(i => $"{StateSelector(random)} {{ left: {i}px; --v{i}: {i} }} ")
            );
            HtmlDocument document = HtmlDocument.Parse($"<!DOCTYPE html><style>{sheet}</style><body>");
            List<HtmlElement> all = [document.QuerySelector("body")!];
            for (int i = 0; i < 12; i++)
            {
                HtmlElement child = document.CreateElement(Pick(random, Controls));
                if (random.Next(3) == 0)
                    child.SetAttribute("class", "a");
                ChangeState(child, random);
                all[random.Next(all.Count)].AppendChild(child);
                all.Add(child);
            }
            using var engine = new StyleEngine(document);
            engine.Update();
            for (int step = 0; step < 8; step++)
            {
                for (int i = random.Next(1, 3); i > 0; i--)
                    ChangeState(all[random.Next(all.Count)], random);
                engine.Update();
                using var fresh = new StyleEngine(document, CssMedia.Default, loadSheet: null, observe: false);
                string At(StyleEngine of) =>
                    string.Join(
                        '\n',
                        all.Select(
                            (element, i) =>
                                $"{i} {element.LocalName} {of.GetComputedStyle(element).GetPropertyValue("left")} "
                                + string.Join(
                                    ' ',
                                    Enumerable.Range(0, 6).Select(v => of.GetComputedStyle(element).GetPropertyValue($"--v{v}"))
                                )
                        )
                    );
                Assert.True(At(fresh) == At(engine), $"seed {seed} step {step}\n{sheet}\n{document.ToHtml()}");
            }
        }
    }
}
