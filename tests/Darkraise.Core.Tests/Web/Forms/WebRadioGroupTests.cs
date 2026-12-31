using System.Text;
using Darkraise.Css;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// A radio button's group: the ones of its name with its form owner, in its own tree, of which one at most is checked.
[Trait("Category", "Webview")]
public sealed class WebRadioGroupTests
{
    // What a Tab allocates grows with the radio buttons, and not with their square.
    [Fact]
    public void Tab_reads_each_radio_button_once()
    {
        static long Allocated(int radios)
        {
            var html = new StringBuilder("<input id=t>");
            for (int i = 0; i < radios; i++)
                html.Append("<input type=radio name=r>");
            html.Append("<button id=after>b</button>");
            (WebPage page, _) = Open(html.ToString());
            using (page)
            {
                Key(page, "Tab");
                long before = GC.GetAllocatedBytesForCurrentThread();
                Key(page, "Tab");
                Key(page, "Tab");
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal("after", page.FocusedElement!.Id);
                return after - before;
            }
        }
        Allocated(10);
        Assert.InRange(Allocated(800), 0, 8 * Allocated(200));
    }

    // What a script allocates by checking one button of each group grows with the groups, and not with their square.
    [Fact]
    public void Checking_a_button_of_every_group_reads_the_page_once()
    {
        static long Allocated(int groups)
        {
            var html = new StringBuilder();
            for (int i = 0; i < groups; i++)
                html.Append("<input type=radio name=r").Append(i).Append('>');
            using Scripted.Page page = Scripted.Open(html.ToString(), "const all = [...document.querySelectorAll('input')];");
            page.Eval("all[0].checked = true");
            long before = GC.GetAllocatedBytesForCurrentThread();
            page.Eval("(all.forEach(e => e.checked = true), 0)");
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Allocated(10);
        Assert.InRange(Allocated(800), 0, 8 * Allocated(200));
    }

    [Fact]
    public void A_group_is_of_the_form_owner()
    {
        (WebPage page, _) = Open(
            "<form id=f><input type=radio name=z id=in></form>"
                + "<input type=radio name=z id=named form=f checked><input type=radio name=z id=out><input type=radio name=z id=lost form=none>"
        );
        using (page)
        {
            Click(page, "#out");
            Assert.Equal("named out", Checked(page));
            Click(page, "#in");
            Assert.Equal("in out", Checked(page));
            Click(page, "#lost");
            Assert.Equal("in lost", Checked(page));

            // One stop for each of the two groups.
            page.FocusElement("#in");
            Key(page, "Tab");
            Assert.Equal("lost", page.FocusedElement!.Id);
            Assert.False(Key(page, "Tab"));
        }
    }

    [Fact]
    public void Of_a_group_checked_twice_in_the_markup_the_last_stays()
    {
        (WebPage page, _) = Open(
            "<input type=radio name=a id=a1 checked><input type=radio name=a id=a2 checked><input type=radio name=a id=a3>"
                + "<input type=radio id=b1 checked><input type=radio id=b2 checked>"
        );
        using (page)
            Assert.Equal("a2 b1 b2", Checked(page));
    }

    // The checked radio buttons after each way a script brings one, as Chrome 150 has them.
    [Theory]
    [InlineData("host.insertAdjacentHTML('beforeend', '<input type=radio name=n id=new checked>')", "new")]
    [InlineData("host.append(made())", "new")]
    [InlineData("two.setAttribute('checked', '')", "two")]
    [InlineData("other.name = 'n'", "other")]
    [InlineData("(two.checked = true, one.checked)", "two other")]
    [InlineData("host.append(tree())", "last")]
    [InlineData("(host.append(made()), one.checked = true)", "one other")]
    [InlineData("(two.checked = true, two.name = 'x', one.checked = true)", "one two other")]
    [InlineData("(two.type = 'checkbox', two.checked = true, two.type = 'radio')", "two")]
    public void A_radio_button_that_comes_checked_unchecks_its_group(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=host><input type=radio name=n id=one checked><input type=radio name=n id=two></div><input type=radio name=m id=other checked>",
            """
            for (const e of document.querySelectorAll('[id]')) window[e.id] = e;
            function made() { const r = document.createElement('input'); r.type = 'radio'; r.name = 'n'; r.id = 'new'; r.checked = true; return r; }
            function tree() {
              const d = document.createElement('div');
              d.innerHTML = '<input type=radio name=n id=first checked><input type=radio name=n id=last>';
              d.children[1].checked = true;
              return d;
            }
            """
        );
        page.Eval($"({source}, 0)");
        string left = expected.Contains("other", StringComparison.Ordinal) ? expected : expected + " other";
        Assert.Equal(left, page.Eval("[...document.querySelectorAll('input')].filter(e => e.checked).map(e => e.id).join(' ')"));
        Assert.Equal(left, page.Eval("[...document.querySelectorAll(':checked')].map(e => e.id).join(' ')"));
    }

    private static string Checked(WebPage page) =>
        string.Join(' ', page.Document!.QuerySelectorAll("input").Where(e => page.FieldOf(e)!.IsChecked).Select(e => e.Id));
}
