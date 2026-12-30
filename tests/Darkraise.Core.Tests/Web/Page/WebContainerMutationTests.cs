using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Whatever a script did to the containers of a page and read in between, the page is the one its markup makes when it is opened.
[Trait("Category", "Webview")]
public sealed class WebContainerMutationTests
{
    private const string Css = """
        .w { container-type: inline-size } .s { container-type: size; height: 80px }
        .n { container-name: n; container-type: inline-size } .m { container-name: n }
        .h { width: 50% } .t { width: 200px } .f { display: flex } .f > * { flex: 1 } .z { display: none } .i { display: inline-block }
        .g { display: grid; grid-template-columns: 1fr 2fr } .v { --v: 2 }
        div { counter-increment: d } b { box-shadow: 1cqw 0 red } b::after { content: counter(d) }
        @container (width > 300px) { section { padding: 3px } .q { width: 30cqw; color: rgb(1, 1, 1) } b::before { content: 'long' } }
        @container n (width <= 400px) { div { margin-left: 5px } .e { container-type: normal } b { opacity: .5 } }
        @container (height > 50px) { section { height: 40cqh } }
        @container style(--v: 2) { b { color: rgb(2, 2, 2) } section { border: 1cqi solid } }
        @container not style(--v) { b { letter-spacing: 1px } }
        @media (width > 700px) { @container (width > 500px) { .g { gap: 2cqw } } }
        """;

    private const string Body =
        "<div id=r><div class=w><section>one <b>two</b></section><div class='n h'><section class=q>three<b>x</b></section></div></div></div>";

    private const string Script = """
        let seed; const rnd = n => (seed = (seed * 16807) % 2147483647) % n;
        const classes = 'w s n m h t g f z i v q e'.split(' ');
        const all = () => [...document.querySelectorAll('#r, #r *')];
        const reads = [e => getComputedStyle(e).width, e => getComputedStyle(e, '::before').content, e => e.offsetHeight, e => 0, e => getComputedStyle(e).color];
        const step = () => {
          for (let k = rnd(3); k >= 0; k--) {
            const a = all(), e = a[rnd(a.length)], o = a[rnd(a.length)];
            switch (rnd(7)) {
              case 0: if (a.length < 60) { const d = document.createElement(['div', 'section', 'b'][rnd(3)]); d.className = classes[rnd(classes.length)]; d.textContent = 'text here'; e.append(d); } break;
              case 1: if (e.id != 'r' && a.length > 12) e.remove(); break;
              case 2: if (e.id != 'r' && !e.contains(o)) o.append(e); break;
              case 3: e.style.width = ['', '30%', '150px', '60cqw'][rnd(4)]; break;
              default: e.classList.toggle(classes[rnd(classes.length)]);
            }
            reads[rnd(reads.length)](o);
          }
        };
        const shown = () => all().map(e => {
          const b = e.getBoundingClientRect(), s = getComputedStyle(e);
          return [e.localName, e.className, b.x, b.y, b.width, b.height, s.width, s.color, s.opacity, s.boxShadow, s.paddingLeft, s.containerType, getComputedStyle(e, '::before').content].join(' ');
        }).join('\n');
        """;

    [Theory]
    [InlineData(7919)]
    [InlineData(15838)]
    [InlineData(23757)]
    [InlineData(31676)]
    public void A_changed_page_is_the_one_its_markup_makes(int seed)
    {
        using Scripted.Page page = Scripted.Open($"<style>{Css}</style>{Body}", Script);
        page.Eval($"seed = {seed}");
        double width = 800;
        for (int step = 0; step < 60; step++)
        {
            page.Eval("step()");
            if (step % 3 == 0)
                page.View.Update();
            if (step % 7 == 0)
            {
                width = 500 + 100 * (step % 5);
                page.View.SetViewport(width, 600);
            }
            using Scripted.Page fresh = Scripted.Open(
                $"<style>{Css}</style>{page.Eval("document.getElementById('r').outerHTML")}",
                Script,
                width
            );
            Assert.Equal(fresh.Eval("shown()"), page.Eval("shown()"));
        }
    }
}
