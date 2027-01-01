namespace Darkraise.Tests.Web.Bindings;

// The inline style, custom properties and getComputedStyle. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementStyleTests
{
    [Theory]
    [InlineData(
        "[st.style.color, st.style.margin, st.style.marginTop, st.style.width, st.style.getPropertyValue('--v'), st.style.height + '|'].join('/')",
        "red/1px 2px/1px/10px/a b/|"
    )]
    [InlineData("st.style.cssText", "color: red; margin: 1px 2px; --v: a b; width: 10px;")]
    [InlineData("(st.style.color = 'BLUE', st.getAttribute('style'))", "color: blue; margin: 1px 2px; --v: a b; width: 10px;")]
    [InlineData("(st.style.color = '#ff0000', st.style.color)", "rgb(255, 0, 0)")]
    [InlineData("(st.style.color = 'rgb(1 2 3 / 50%)', st.style.color)", "rgba(1, 2, 3, 0.5)")]
    [InlineData("(st.style.color = 'nonsense', st.style.color)", "red")]
    [InlineData("(st.style.color = '', st.style.cssText)", "margin: 1px 2px; --v: a b; width: 10px;")]
    [InlineData("(st.style.width = 5, st.style.width)", "10px")]
    [InlineData(
        "(st.style.width = '5px; color: green', st.style.cssText)",
        "color: red; margin: 1px 2px; --v: a b; width: 10px;"
    )]
    [InlineData("(st.style.opacity = 0.5, st.style.zIndex = 3, st.style.opacity + st.style.zIndex)", "0.53")]
    [InlineData(
        "(st.style.marginTop = '', st.style.cssText)",
        "color: red; margin-right: 2px; margin-bottom: 1px; margin-left: 2px; --v: a b; width: 10px;"
    )]
    [InlineData("(st.style.marginLeft = '9px', [st.style.margin, st.style.marginLeft].join('|'))", "1px 2px 1px 9px|9px")]
    [InlineData(
        "(st.style.setProperty('height', '3em', 'important'), [st.style.getPropertyPriority('height'), st.style.height, st.style.getPropertyPriority('width') + '|'].join())",
        "important,3em,|"
    )]
    [InlineData("[st.style.removeProperty('color'), st.style.color + '|'].join()", "red,|")]
    [InlineData(
        "[st.style['background-color'] = 'red', st.style.backgroundColor, st.style.background + '|'].join()",
        "red,red,|"
    )]
    [InlineData("('color' in st.style) + '' + ('nope' in st.style) + (typeof st.style.setProperty)", "truefalsefunction")]
    [InlineData("(st.style.transform = 'translate(1px, 2px)', st.style.transform)", "translate(1px, 2px)")]
    [InlineData("(st.style.backgroundImage = 'url(a.png)', st.style.backgroundImage)", "url(\"a.png\")")]
    [InlineData("(st.style.gridTemplateColumns = 'repeat(2, 1fr)', st.style.gridTemplateColumns)", "repeat(2, 1fr)")]
    [InlineData("(st.style.display = 'none', st.style.display)", "none")]
    [InlineData("(st.style.fontFamily = 'Arial, \"Segoe UI\"', st.style.fontFamily)", "Arial, \"Segoe UI\"")]
    [InlineData("(st.style.width = 'calc(100% - 10px)', st.style.width)", "calc(100% - 10px)")]
    [InlineData("(st.style.left = '-0.50em', st.style.left)", "-0.5em")]
    [InlineData("(st.style = 'top: 1px', st.style.cssText)", "top: 1px;")]
    [InlineData("(st.style.cssText = 'color:red;bogus:1;top:2px', st.getAttribute('style'))", "color: red; top: 2px;")]
    [InlineData("(st.removeAttribute('style'), st.style.cssText + st.style.length)", "0")]
    [InlineData(
        "(st.setAttribute('style', 'color: red !important; color: blue'), st.style.color + st.style.getPropertyPriority('color'))",
        "redimportant"
    )]
    [InlineData(
        "getComputedStyle(st).color + getComputedStyle(st).getPropertyValue('--v') + getComputedStyle(st).display",
        "rgb(255, 0, 0)a bblock"
    )]
    [InlineData(
        "(() => { getComputedStyle(st).color = 'red' })()",
        "!NoModificationAllowedError: Failed to set a named property 'color' on 'CSSStyleDeclaration': These styles are computed, and therefore the 'color' property is read-only."
    )]
    [InlineData(
        "[getComputedStyle(st).marginLeft, getComputedStyle(st).margin, getComputedStyle(st).width, getComputedStyle(m).display].join('|')",
        "2px|1px 2px|10px|block"
    )]
    [InlineData("getComputedStyle(document.createElement('p')).color + '|'", "|")]
    [InlineData(
        "getComputedStyle({})",
        "!TypeError: Failed to execute 'getComputedStyle' on 'Window': parameter 1 is not of type 'Element'."
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }

    [Theory]
    [InlineData("margin-inline-start: 1px; margin-inline-end: 2px", "margin-inline: 1px 2px;")]
    [InlineData("margin-left: 3px; margin-inline: 1px", "margin-left: 3px; margin-inline: 1px;")]
    [InlineData("margin: 1px; margin-inline-start: 2px", "margin: 1px; margin-inline-start: 2px;")]
    [InlineData("inset-block: 1px; inset-inline: 2px 3px", "inset-block: 1px; inset-inline: 2px 3px;")]
    [InlineData("-webkit-border-start: 4px solid", "border-inline-start: 4px solid;")]
    [InlineData("border-inline-start: 1px solid red; border-inline-end: 1px solid red", "border-inline: 1px solid red;")]
    [InlineData(
        "border-inline-start-color: red; border-inline-start-style: solid; border-inline-start-width: 1px",
        "border-inline-start: 1px solid red;"
    )]
    [InlineData("border-inline-width: 1px 2px", "border-inline-width: 1px 2px;")]
    [InlineData(
        "border-start-start-radius: 1px; border-top-left-radius: 2px",
        "border-start-start-radius: 1px; border-top-left-radius: 2px;"
    )]
    [InlineData("inline-size: 1px; width: 2px", "inline-size: 1px; width: 2px;")]
    [InlineData("margin-inline: var(--x)", "margin-inline: var(--x);")]
    public void Logical_declarations_are_written_as_chrome_writes_them(string css, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, $"(st.style.cssText = '{css}', st.style.cssText)"));
    }

    // Chrome writes "margin: 1px; margin-inline-start: 2px" here, which says something else in a page from left to right.
    [Fact]
    public void Longhands_with_another_form_of_a_side_between_them_are_written_apart()
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(
            "margin-top: 1px; margin-right: 1px; margin-inline-start: 2px; margin-bottom: 1px; margin-left: 1px; 1px",
            ElementPages.Answer(
                page,
                "(st.style = 'margin-top: 1px; margin-right: 1px; margin-inline-start: 2px; margin-bottom: 1px; margin-left: 1px', "
                    + "st.style.color = 'red', st.style.color = '', st.style.cssText + ' ' + getComputedStyle(st).marginLeft)"
            )
        );
    }

    [Theory]
    [InlineData(
        "margin-inline-start: 1px; margin-left: 2px",
        "margin-inline-start",
        "margin-left: 2px; margin-inline-start: 5px;"
    )]
    [InlineData("margin-inline-start: 1px; margin-left: 2px", "margin-left", "margin-inline-start: 1px; margin-left: 5px;")]
    [InlineData("margin-inline-start: 1px; color: red", "margin-inline-start", "margin-inline-start: 5px; color: red;")]
    [InlineData("margin-inline-start: 1px; margin-top: 2px", "margin-inline-start", "margin-top: 2px; margin-inline-start: 5px;")]
    [InlineData("margin-inline-start: 1px; margin-inline-end: 2px", "margin-inline-start", "margin-inline: 5px 2px;")]
    [InlineData("margin-left: 1px; margin-inline: 2px", "margin", "margin-inline: 2px; margin: 5px;")]
    [InlineData("margin-left: 5px; margin-inline: 2px", "margin-left", "margin-inline: 2px; margin-left: 5px;")]
    [InlineData("inline-size: 1px; min-width: 2px", "inline-size", "inline-size: 5px; min-width: 2px;")]
    [InlineData("inline-size: 1px; height: 2px", "inline-size", "height: 2px; inline-size: 5px;")]
    [InlineData(
        "border-inline-start-width: 1px; border-left-color: red",
        "border-inline-start-width",
        "border-inline-start-width: 5px; border-left-color: red;"
    )]
    public void A_set_side_wins_over_its_other_form(string css, string name, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(
            expected,
            ElementPages.Answer(page, $"(st.style.cssText = '{css}', st.style.setProperty('{name}', '5px'), st.style.cssText)")
        );
    }

    // "all" stands for the logical sides too, and is not written in front of one that it stands behind in part.
    [Theory]
    [InlineData("margin-inline-start: 7px", "st.style.all = 'initial'", "all: initial; 0px")]
    [InlineData("all: initial; margin-inline-start: 7px", "st.style.all = 'initial'", "all: initial; 0px")]
    [InlineData("all: initial; margin-inline-start: 7px", "st.style.marginLeft = 'initial'", "0px")]
    [InlineData("all: initial; margin-inline-start: 7px; --a: 1", "st.style.removeProperty('all')", "--a: 1; 0px")]
    [InlineData("all: initial; margin-inline-start: 7px", "0", "all: initial; margin-inline-start: 7px; 7px")]
    public void All_takes_the_place_of_the_logical_sides(string css, string change, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.EndsWith(
            expected,
            ElementPages.Answer(
                page,
                $"(st.style.cssText = '{css}', {change}, st.style.cssText = st.style.cssText, "
                    + "st.style.cssText + ' ' + getComputedStyle(st).marginLeft)"
            )
        );
    }

    // What stood before a shorthand with var() still does when another declaration takes a side of it.
    [Fact]
    public void A_parted_shorthand_keeps_its_place()
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(
            "--m: 7px; margin-inline-end: 3px; margin: var(--m); margin-left: 9px; 7px",
            ElementPages.Answer(
                page,
                "(st.style.cssText = '--m: 7px; margin-inline-end: 3px; margin: var(--m)', st.style.setProperty('margin-left', '9px'), "
                    + "st.style.cssText + ' ' + getComputedStyle(st).marginRight)"
            )
        );
    }

    [Fact]
    public void Two_parted_shorthands_with_one_place_are_both_written()
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(
            "border: var(--b); border-top: var(--b); border-top-width: 5px;",
            ElementPages.Answer(
                page,
                "(st.style.cssText = 'border: var(--b)', st.style.borderTopWidth = '5px', st.style.borderTop = 'var(--b)', "
                    + "st.style.borderTopWidth = '5px', st.style.cssText)"
            )
        );
    }

    [Fact]
    public void Computed_logical_properties_are_those_of_the_elements_direction()
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(
            "0px|3px|3px|3px 0px|1px solid rgb(255, 0, 0)|3px 9px|3px",
            ElementPages.Answer(
                page,
                "(() => { st.dir = 'rtl'; st.style.cssText = 'margin-inline-start: 3px; border-inline: 1px solid red; "
                    + "position: absolute; inset-inline: 3px 9px; border-start-start-radius: 3px'; const c = getComputedStyle(st); "
                    + "return [c.marginLeft, c.marginRight, c.marginInlineStart, c.marginInline, c.borderInlineStart, c.insetInline, "
                    + "c.borderTopRightRadius].join('|') })()"
            )
        );
    }
}
