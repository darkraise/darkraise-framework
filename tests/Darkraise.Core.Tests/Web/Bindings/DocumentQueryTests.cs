namespace Darkraise.Tests.Web.Bindings;

// Document's members of the DOM surface: lookups, selector queries, element creation, title, state and focus.
[Trait("Category", "Webview")]
public sealed class DocumentQueryTests
{
    private const string Body = """
        <main id=m class="card wide"><section class=card><p class="note first">a</p><p class=note>b</p></section>
        <ul><li>1</li><li class="card">2</li></ul></main><aside id=x></aside>
        """;

    [Fact]
    public void Lookups_find_elements_by_id_tag_and_class()
    {
        using Scripted.Page page = Scripted.Open(Body);
        Assert.Equal(
            "MAIN null null",
            page.Eval(
                "[document.getElementById('m').tagName, document.getElementById('nope'), document.getElementById('')].map(String).join(' ')"
            )
        );
        Assert.Equal(
            "4 2 2 0",
            page.Eval(
                "[document.getElementsByTagName('LI').length + document.getElementsByTagName('p').length, document.getElementsByClassName('note').length, document.getElementsByClassName(' card  wide ').length + document.getElementsByClassName('first note').length, document.getElementsByClassName('').length].join(' ')"
            )
        );
        Assert.Equal("true", page.Eval("document.getElementsByTagName('*').length === document.querySelectorAll('*').length"));
        Assert.Equal("2", page.Eval("document.getElementById('m').getElementsByClassName('card').length"));
    }

    [Fact]
    public void Selector_queries_match_from_the_whole_document_inside_their_root()
    {
        using Scripted.Page page = Scripted.Open(Body, "var m = document.getElementById('m'), section = m.firstElementChild;");
        Assert.Equal("a", page.Eval("document.querySelector('main > .card p.note').textContent"));
        Assert.Equal(
            "2 a,b",
            page.Eval(
                "[section.querySelectorAll('main p').length, Array.from(section.querySelectorAll('p'), p => p.textContent).join()].join(' ')"
            )
        );
        Assert.Equal(
            "1 null",
            page.Eval("[section.querySelectorAll(':scope > p.first').length, section.querySelector('ul')].map(String).join(' ')")
        );
        Assert.Equal(
            "true false MAIN null",
            page.Eval(
                "[section.matches('.card'), section.matches('ul *'), section.firstElementChild.closest('.wide').tagName, section.closest('aside')].map(String).join(' ')"
            )
        );
        Assert.Equal(
            "true false",
            page.Eval("[section.matches(':scope'), section.matches(':scope section')].map(String).join(' ')")
        );
        Assert.Equal(
            "SyntaxError: Failed to execute 'querySelector' on 'Document': 'p[' is not a valid selector.",
            page.Throws("document.querySelector('p[')")
        );
        Assert.Equal(
            "SyntaxError: Failed to execute 'querySelectorAll' on 'Element': '' is not a valid selector.",
            page.Throws("section.querySelectorAll('')")
        );
        Assert.Equal("12", page.Eval("(() => { try { section.matches('::') } catch (e) { return e.code; } })()"));
    }

    [Fact]
    public void Created_elements_take_lowercase_names_and_valid_ones_only()
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            "DIV div|MY-WIDGET my-widget|SVG svg",
            page.Eval(
                "['Div', 'my-Widget', 'SVG'].map(n => document.createElement(n)).map(e => e.tagName + ' ' + e.localName).join('|')"
            )
        );
        Assert.Equal(
            "InvalidCharacterError: Failed to execute 'createElement' on 'Document': The tag name provided ('1a') is not a valid name.",
            page.Throws("document.createElement('1a')")
        );
        Assert.Equal("5", page.Eval("(() => { try { document.createElement('a b') } catch (e) { return e.code; } })()"));
        Assert.Equal(
            "TypeError: Failed to execute 'createElement' on 'Document': 1 argument required, but only 0 present.",
            page.Throws("document.createElement()")
        );
    }

    [Fact]
    public void The_document_knows_its_parts_title_state_and_focus()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><html><head><title>  Review
              notes </title></head><body><p>x</p>
            <script>var during = [document.readyState, document.currentScript.tagName];</script>
            <script defer src="data:text/javascript,var deferred = document.readyState;"></script>
            </body></html>
            """
        );
        Assert.Equal("loading,SCRIPT", page.Eval("during"));
        Assert.Equal("complete null", page.Eval("[document.readyState, document.currentScript].map(String).join(' ')"));
        Assert.Equal("Review notes", page.Eval("document.title"));
        Assert.Equal(
            "Done|Done",
            page.Eval("(document.title = 'Done', [document.title, document.head.querySelector('title').textContent].join('|'))")
        );
        Assert.Equal(
            "HTML HEAD BODY",
            page.Eval("[document.documentElement.tagName, document.head.tagName, document.body.tagName].join(' ')")
        );
        Assert.Equal("true", page.Eval("document.activeElement === document.body && document.defaultView === window"));
        Assert.Equal(
            "visible false CSS1Compat UTF-8 text/html about:blank",
            page.Eval(
                "[document.visibilityState, document.hidden, document.compatMode, document.characterSet, document.contentType, document.URL].join(' ')"
            )
        );
    }
}
