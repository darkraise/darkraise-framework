using System.Text.Json;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// Constraint validation and the pseudo-classes that tell it, against Chrome's answers.
[Trait("Category", "Webview")]
public sealed class WebFieldValidityTests
{
    private const string Read = """
        const F = ['valueMissing', 'typeMismatch', 'patternMismatch', 'tooLong', 'tooShort', 'rangeUnderflow', 'rangeOverflow',
          'stepMismatch', 'badInput', 'customError'];
        const P = [':placeholder-shown', ':required', ':optional', ':valid', ':invalid', ':user-invalid', ':user-valid', ':read-only',
          ':read-write', ':in-range', ':out-of-range', ':default', ':open', ':indeterminate'];
        const show = markup => {
          t.innerHTML = markup;
          const e = t.querySelector('datalist input, fieldset[disabled] input') || t.firstChild;
          const v = e.validity;
          return (markup + ' => ' + (v === undefined ? '-' : (e.willValidate ? 'W' : '.') + (v.valid ? 'V' : '') + ' ' + F.filter(f => v[f]).join())
            + ' [' + (e.validationMessage ?? '-') + '] ' + P.filter(p => e.matches(p)).map(p => p.slice(1)).join(' ')).trim();
        };
        const tell = markup => {
          t.innerHTML = markup;
          const e = t.firstChild;
          return markup + ' => ' + ['typeMismatch', 'rangeUnderflow', 'rangeOverflow', 'stepMismatch'].filter(k => e.validity[k]).join()
            + ' [' + e.validationMessage + ']';
        };
        """;

    [Fact]
    public void Controls_are_valid_as_in_Chrome() => Compare(FieldValidityChromeCases.Controls, "show");

    [Fact]
    public void Messages_are_Chromes() => Compare(FieldValidityChromeCases.Messages, "tell");

    private static void Compare(string cases, string function)
    {
        using Scripted.Page page = Scripted.Open("<div id=t></div>", Read);
        var differences = new List<string>();
        foreach (string expected in cases.Split('\n'))
        {
            string markup = expected[..expected.IndexOf(" => ", StringComparison.Ordinal)];
            string actual = page.Eval($"{function}(\"{JsonEncodedText.Encode(markup)}\")");
            if (actual != expected)
                differences.Add($"{expected}\n  was {actual}");
        }
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    private const string Form = """
        <form id=f><input id=a required name=r><fieldset id=s><input id=b type=radio name=g required><input id=c type=radio name=g>
        </fieldset><button id=x>1</button><button id=y>2</button><input id=z type=submit></form>
        """;

    private const string FormScript = """
        const log = [];
        f.addEventListener('invalid', e => log.push('inv ' + e.target.id + ' b' + e.bubbles + ' c' + e.cancelable), true);
        f.addEventListener('submit', e => { log.push('submit'); e.preventDefault(); });
        const take = () => { const text = log.join('|'); log.length = 0; return text; };
        const is = (e, state) => e.matches(state) ? 1 : 0;
        const st = () => 'f' + is(f, ':invalid') + ' s' + is(s, ':invalid') + ' b' + is(b, ':invalid') + ' c' + is(c, ':invalid') + ' x'
          + is(x, ':default') + ' y' + is(y, ':default') + ' z' + is(z, ':default') + ' ui' + is(a, ':user-invalid') + is(b, ':user-invalid');
        """;

    [Fact]
    public void A_form_is_checked_reported_and_submitted_as_in_Chrome()
    {
        const string All = "inv a bfalse ctrue|inv b bfalse ctrue|inv c bfalse ctrue";
        using Scripted.Page page = Scripted.Open(Form, FormScript);
        Assert.Equal("f1 s1 b1 c1 x1 y0 z0 ui00", Text("st()"));
        Assert.Equal("false " + All + " f1 s1 b1 c1 x1 y0 z0 ui00", Text("f.checkValidity() + ' ' + take() + ' ' + st()"));
        Assert.Equal("false a " + All, Text("f.reportValidity() + ' ' + document.activeElement.id + ' ' + take()"));
        Assert.Equal(
            "a " + All + " f1 s1 b1 c1 x1 y0 z0 ui11",
            Text("(document.activeElement.blur(), f.requestSubmit(), document.activeElement.id + ' ' + take() + ' ' + st())")
        );
        Assert.Equal("f0 s0 b0 c0 x1 y0 z0 ui00", Text("(c.checked = true, a.value = 'x', st())"));
        Assert.Equal("submit", Text("(f.requestSubmit(), take())"));
        Assert.Equal(
            "false Nope true 1 inv a bfalse ctrue",
            Text(
                "(a.setCustomValidity('Nope'), a.checkValidity() + ' ' + a.validationMessage + ' ' + a.validity.customError + ' '"
                    + " + is(a, ':user-invalid') + ' ' + take())"
            )
        );
        Assert.Equal("submit", Text("(f.noValidate = true, f.requestSubmit(), take())"));
        Assert.Equal("submit", Text("(f.noValidate = false, x.formNoValidate = true, x.click(), take())"));
        Assert.Equal("f1 s1 b1 c1 x1 y0 z0 ui00 Nope", Text("(f.reset(), st() + ' ' + a.validationMessage)"));
        Assert.Equal(
            "false false [object ValidityState] true",
            Text("[s.willValidate, 'willValidate' in f, String(a.validity), a.validity === a.validity].join(' ')")
        );
        Assert.Equal(
            "Failed to execute 'setCustomValidity' on 'HTMLInputElement': 1 argument required, but only 0 present.",
            Text("(() => { try { a.setCustomValidity() } catch (e) { return e.message } })()")
        );

        string Text(string script) => page.Eval(script);
    }

    // What the user types restyles the field once it says something else, and its form with it.
    [Fact]
    public void Typing_styles_what_the_field_became()
    {
        (WebPage page, _) = Open(
            """
            <style>
              input:invalid { color: rgb(1, 0, 0) } input:valid { color: rgb(2, 0, 0) } input:user-invalid { background-color: rgb(3, 0, 0) }
              input:placeholder-shown + label { color: rgb(4, 0, 0) } form:invalid { color: rgb(5, 0, 0) }
            </style>
            <form><input id=i type=email placeholder=" " required><label id=l>Mail</label></form><button id=other>b</button>
            """
        );
        using (page)
        {
            string Color(string selector) => page.Styles!.StyleOf(Element(page, selector))!.GetPropertyValue("color");
            Assert.Equal(["rgb(1, 0, 0)", "rgb(4, 0, 0)", "rgb(5, 0, 0)"], [Color("#i"), Color("#l"), Color("form")]);
            Click(page, "#i");
            page.DispatchTextInput("a");
            page.Update();
            Assert.Equal(["rgb(1, 0, 0)", "rgb(5, 0, 0)", "rgb(5, 0, 0)"], [Color("#i"), Color("#l"), Color("form")]);
            string Back() => page.Styles!.StyleOf(Element(page, "#i"))!.GetPropertyValue("background-color");
            Assert.NotEqual("rgb(3, 0, 0)", Back());
            Key(page, "Tab");
            page.Update();
            Assert.Equal("rgb(3, 0, 0)", Back());
        }
    }

    // Attributes, content and controls that come and go change what a form is as well as the field.
    [Theory]
    [InlineData("i.required = true", "", false)]
    [InlineData("i.setAttribute('pattern', 'x')", "a", false)]
    [InlineData("i.type = 'email'", "a", false)]
    [InlineData("i.setCustomValidity('no')", "", false)]
    [InlineData("f.append(Object.assign(document.createElement('input'), { required: true, id: 'j' }))", "", false)]
    [InlineData("s.required = true", "", false)]
    [InlineData("s.selectedIndex = -1", "", true)]
    [InlineData("s.remove(0)", "", true)]
    public void A_form_follows_its_controls(string script, string value, bool required)
    {
        using Scripted.Page page = Scripted.Open(
            $"""
            <style>form:invalid, fieldset:invalid {'{'} color: rgb(1, 0, 0) {'}'} form {'{'} color: rgb(2, 0, 0) {'}'}</style>
            <form id=f><fieldset id=g><input id=i value="{value}"><select id=s {(required ? "required" : "")}>
            {(required ? "<option value=a selected>a</option><option value=''>b</option>" : "<option value=''>a</option>")}
            </select></fieldset></form>
            """
        );
        Assert.Equal("rgb(2, 0, 0)", page.Eval("getComputedStyle(f).color"));
        page.Eval($"({script}, 0)");
        Assert.Equal("true rgb(1, 0, 0)", page.Eval("f.matches(':invalid') + ' ' + getComputedStyle(f).color"));
    }

    // A pattern is an expression of the v flag, and one that refuses checks nothing; Chrome 150's answers.
    [Theory]
    [InlineData(@"[a|b]", "c", true)]
    [InlineData(@"[^()]+", "(", true)]
    [InlineData(@"[A-Za-z0-9._%+-]+", "!", true)]
    [InlineData(@"[A-Za-z0-9._%+\-]+", "!", false)]
    [InlineData(@"[0-9-_]", "!", true)]
    [InlineData(@"\p{L}+", "1", false)]
    [InlineData(@".", "\U0001F600", true)]
    [InlineData(@"[\@a]+", "b", false)]
    [InlineData(@"[a-c\d]", "-", false)]
    public void A_pattern_reads_as_an_expression_of_sets(string pattern, string value, bool isValid)
    {
        using Scripted.Page page = Scripted.Open("<input id=i>");
        page.Eval($"(i.pattern = String.raw`{pattern}`, i.value = '{value}')");
        Assert.Equal(isValid ? "true" : "false", page.Eval("i.validity.valid"));
    }

    // Controls elsewhere that name the form, those of a fieldset that is switched off, and buttons.
    [Theory]
    [InlineData("p.innerHTML = '<input form=f required>'", "p.innerHTML = ''")]
    [InlineData("i.setAttribute('form', 'f')", "i.removeAttribute('form')")]
    [InlineData("j.required = true", "g.disabled = true")]
    [InlineData("b.setCustomValidity('no')", "b.type = 'button'")]
    [InlineData("b.setCustomValidity('no')", "b.disabled = true")]
    public void A_form_follows_controls_that_are_not_checked_any_more(string breaks, string mends)
    {
        using Scripted.Page page = Scripted.Open(
            """
            <style>form:invalid { color: rgb(1, 0, 0) } form:valid { color: rgb(2, 0, 0) }</style>
            <form id=f><fieldset id=g><input id=j></fieldset><button id=b>b</button></form><p id=p></p><input id=i required>
            """
        );
        const string Color = "getComputedStyle(f).color";
        Assert.Equal("rgb(2, 0, 0)", page.Eval(Color));
        Assert.Equal("rgb(1, 0, 0)", page.Eval($"({breaks}, {Color})"));
        Assert.Equal("rgb(2, 0, 0)", page.Eval($"({mends}, {Color})"));
    }

    [Fact]
    public void A_has_selector_sees_a_control_tied_to_a_form()
    {
        using Scripted.Page page = Scripted.Open(
            """
            <style>div:has(> form:invalid) { color: rgb(1, 0, 0) }</style>
            <div id=d><form id=f></form></div><input id=i required>
            """
        );
        const string Color = "getComputedStyle(d).color";
        Assert.NotEqual("rgb(1, 0, 0)", page.Eval(Color));
        Assert.Equal("rgb(1, 0, 0)", page.Eval($"(i.setAttribute('form', 'f'), {Color})"));
    }

    [Fact]
    public void The_default_button_is_another_once_the_first_does_not_submit()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>:default { color: rgb(1, 0, 0) }</style><form><button id=a>a</button><button id=b>b</button></form>"
        );
        const string Colors = "[a, b].map(e => getComputedStyle(e).color == 'rgb(1, 0, 0)')";
        Assert.Equal("true,false", page.Eval(Colors));
        Assert.Equal("false,true", page.Eval($"(a.type = 'button', {Colors})"));
    }

    [Fact]
    public void The_invalid_event_has_a_handler()
    {
        using Scripted.Page page = Scripted.Open(
            "<form id=f><input id=i required oninvalid=\"this.setCustomValidity('Name, please')\"></form>"
        );
        Assert.Equal("false Name, please", page.Eval("f.checkValidity() + ' ' + i.validationMessage"));
    }

    // Each asks what its whole group or form says, which is worked out once for all of them.
    [Theory]
    [InlineData("<input type=radio name=a required>", ":invalid, :indeterminate")]
    [InlineData("<button></button>", ":default")]
    [InlineData("<input required>", ":invalid")]
    [InlineData("</form><form><input required>", ":invalid")]
    public void Thousands_of_controls_are_checked_in_time(string control, string selector)
    {
        string controls = string.Concat(Enumerable.Repeat(control, 5000));
        using Scripted.Page page = Scripted.Open(
            $"<style>{selector} {'{'} color: red {'}'}</style><form id=f><input required>{controls}</form>"
        );
        var clock = System.Diagnostics.Stopwatch.StartNew();
        page.Eval("(f.requestSubmit(), f.reset(), f.querySelector('input').value = 'x', 0)");
        page.View.Update();
        // Milliseconds as it is, and minutes when each control walks all of them.
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
    }

    // As the patterns of a page are its own, a slow one must not stop it.
    [Fact]
    public void A_pattern_that_backtracks_for_ever_ends()
    {
        using Scripted.Page page = Scripted.Open(
            $"<input id=i pattern='(a+)+b' value='{new string('a', 5000)}'><input id=j pattern='(?=(a+)+b)a' value='{new string('a', 5000)}'>",
            ""
        );
        Assert.Equal("true true", page.Eval("i.validity.valid + ' ' + j.validity.valid"));
    }
}
