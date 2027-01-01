using Darkraise.Tests.Web.Images;
using Darkraise.Tests.Web.Page;

namespace Darkraise.Tests.Web.Bindings;

// Properties that hold an attribute, what the navigator, the screen and the document tell of what is not there, and an image's
// decode(), as Chrome 150 has them.
[Trait("Category", "Webview")]
public sealed class ReflectedMemberTests
{
    [Theory]
    [InlineData("navigator.appVersion===navigator.userAgent.slice(8)", "true")]
    [InlineData(
        "var u=navigator.userActivation;[u===navigator.userActivation,u.isActive,u.hasBeenActive,String(u)].join()",
        "true,false,false,[object UserActivation]"
    )]
    [InlineData(
        "[String(navigator.plugins),String(navigator.mimeTypes),navigator.plugins===navigator.plugins,navigator.plugins.item(99),navigator.plugins.namedItem('x'),navigator.plugins['x'],navigator.plugins.refresh(),navigator.plugins instanceof PluginArray,navigator.mimeTypes instanceof MimeTypeArray,typeof navigator.plugins.length].join()",
        "[object PluginArray],[object MimeTypeArray],true,,,,,true,true,number"
    )]
    [InlineData(
        "navigator.plugins.item()",
        "! TypeError: Failed to execute 'item' on 'PluginArray': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "var o=screen.orientation;[o===screen.orientation,o.type,o.angle,o.onchange,o instanceof EventTarget,String(o)].join()",
        "true,landscape-primary,0,,true,[object ScreenOrientation]"
    )]
    [InlineData(
        "document.queryCommandSupported()",
        "! TypeError: Failed to execute 'queryCommandSupported' on 'Document': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "document.dir='rtl';var r=[document.dir,document.documentElement.getAttribute('dir')].join();document.dir='x';r+=','+document.dir+','+document.documentElement.dir;document.documentElement.removeAttribute('dir');r",
        "rtl,rtl,,"
    )]
    [InlineData("/^\\d\\d\\/\\d\\d\\/\\d{4} \\d\\d:\\d\\d:\\d\\d$/.test(document.lastModified)", "true")]
    [InlineData(
        "var d=E('div');d.innerHTML='<a name=1></a><a href=x></a><embed><applet></applet>';document.body.append(d);var r=[document.anchors.length,document.embeds.length,document.plugins===document.embeds,document.applets.length,document.anchors===document.anchors].join();d.remove();r",
        "1,1,true,0,true"
    )]
    [InlineData(
        "var d=E('div');d.className='x';[d.webkitMatchesSelector('.x'),d.webkitMatchesSelector('p')].join()",
        "true,false"
    )]
    [InlineData(
        "E('p').webkitMatchesSelector()",
        "! TypeError: Failed to execute 'webkitMatchesSelector' on 'Element': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "var d=E('div');var r=[d.ariaLabel,d.role];d.ariaLabel='a';d.role='button';d.ariaExpanded=true;r.push(d.outerHTML);d.ariaLabel=null;d.role=undefined;d.ariaExpanded='';r.push(d.outerHTML);r.map(String).join('|')",
        "null|null|<div aria-label=\"a\" role=\"button\" aria-expanded=\"true\"></div>|<div aria-expanded=\"\"></div>"
    )]
    [InlineData(
        "var d=E('div'),r=[];for(const n of ['ariaAtomic','ariaAutoComplete','ariaBrailleLabel','ariaBrailleRoleDescription','ariaBusy','ariaChecked','ariaColCount','ariaColIndex','ariaColIndexText','ariaColSpan','ariaCurrent','ariaDescription','ariaDisabled','ariaExpanded','ariaHasPopup','ariaHidden','ariaInvalid','ariaKeyShortcuts','ariaLabel','ariaLevel','ariaLive','ariaModal','ariaMultiLine','ariaMultiSelectable','ariaOrientation','ariaPlaceholder','ariaPosInSet','ariaPressed','ariaReadOnly','ariaRelevant','ariaRequired','ariaRoleDescription','ariaRowCount','ariaRowIndex','ariaRowIndexText','ariaRowSpan','ariaSelected','ariaSetSize','ariaSort','ariaValueMax','ariaValueMin','ariaValueNow','ariaValueText'])d[n]=1;d.getAttributeNames().join()",
        "aria-atomic,aria-autocomplete,aria-braillelabel,aria-brailleroledescription,aria-busy,aria-checked,aria-colcount,aria-colindex,aria-colindextext,aria-colspan,aria-current,aria-description,aria-disabled,aria-expanded,aria-haspopup,aria-hidden,aria-invalid,aria-keyshortcuts,aria-label,aria-level,aria-live,aria-modal,aria-multiline,aria-multiselectable,aria-orientation,aria-placeholder,aria-posinset,aria-pressed,aria-readonly,aria-relevant,aria-required,aria-roledescription,aria-rowcount,aria-rowindex,aria-rowindextext,aria-rowspan,aria-selected,aria-setsize,aria-sort,aria-valuemax,aria-valuemin,aria-valuenow,aria-valuetext"
    )]
    [InlineData("[E('img').draggable,E('a').draggable,Object.assign(E('a'),{href:'x'}).draggable].join()", "true,false,true")]
    [InlineData(
        "var d=E('div');Object.assign(d,{accessKey:'k',draggable:true,spellcheck:false,translate:false,inputMode:'Numeric',enterKeyHint:'GO',autocapitalize:'on',autofocus:true,nonce:'q'});d.outerHTML+[d.accessKey,d.draggable,d.spellcheck,d.translate,d.inputMode,d.enterKeyHint,d.autocapitalize,d.autofocus,d.nonce].join()",
        "<div accesskey=\"k\" draggable=\"true\" spellcheck=\"false\" translate=\"no\" inputmode=\"Numeric\" enterkeyhint=\"GO\" autocapitalize=\"on\" autofocus=\"\"></div>k,true,false,false,numeric,go,sentences,true,q"
    )]
    [InlineData(
        "var d=E('div');for(const [n,v] of [['draggable','x'],['spellcheck','x'],['translate','x'],['inputmode','x'],['enterkeyhint','x'],['autocapitalize','x']])d.setAttribute(n,v);[d.draggable,d.spellcheck,d.translate,d.inputMode,d.enterKeyHint,d.autocapitalize].join()",
        "false,true,true,,,sentences"
    )]
    [InlineData(
        "var d=E('div');d.innerHTML='<p translate=no spellcheck=false autocapitalize=words><b></b></p>';var b=d.querySelector('b');[b.translate,b.spellcheck,b.autocapitalize].join()",
        "false,false,"
    )]
    [InlineData(
        "var d=E('div');for(const [n,v] of [['translate',''],['spellcheck',''],['autocapitalize','off']])d.setAttribute(n,v);[d.translate,d.spellcheck,d.autocapitalize].join()",
        "true,true,none"
    )]
    [InlineData("E('div').spellcheck='x'", "x")]
    [InlineData(
        "var d=E('div');d.setAttribute('nonce','n');var r=[d.nonce];d.nonce='m';r.push(d.getAttribute('nonce'),d.nonce);d.setAttribute('nonce','o');r.push(d.nonce);r.join()",
        "n,n,m,o"
    )]
    [InlineData(
        "var i=E('img');Object.assign(i,{name:'n',align:'left',border:'1',hspace:3,vspace:4,useMap:'#m',isMap:true,crossOrigin:'',referrerPolicy:'Origin',fetchPriority:'HIGH'});i.outerHTML+[i.crossOrigin,i.referrerPolicy,i.fetchPriority,i.hspace].join()",
        "<img name=\"n\" align=\"left\" border=\"1\" hspace=\"3\" vspace=\"4\" usemap=\"#m\" ismap=\"\" crossorigin=\"\" referrerpolicy=\"Origin\" fetchpriority=\"HIGH\">anonymous,origin,high,3"
    )]
    [InlineData(
        "var i=E('img');i.crossOrigin='x';i.referrerPolicy='x';var r=[i.crossOrigin,i.referrerPolicy];i.crossOrigin=null;r.push(i.outerHTML);r.join()",
        "anonymous,,<img referrerpolicy=\"x\">"
    )]
    [InlineData(
        "[E('video').crossOrigin,E('a').referrerPolicy,E('iframe').referrerPolicy,E('script').referrerPolicy,E('link').referrerPolicy].map(String).join()",
        "null,,,,"
    )]
    [InlineData(
        "var a=E('a');Object.assign(a,{name:'n',hreflang:'en',type:'t',coords:'1',shape:'s',charset:'c',rev:'r',ping:'p',referrerPolicy:'no-referrer'});a.outerHTML",
        "<a name=\"n\" hreflang=\"en\" type=\"t\" coords=\"1\" shape=\"s\" charset=\"c\" rev=\"r\" ping=\"p\" referrerpolicy=\"no-referrer\"></a>"
    )]
    [InlineData(
        "var d=E('div');d.innerHTML='<input list=l><datalist id=l></datalist><input list=m><p id=m></p>';document.body.append(d);var r=[d.firstChild.list===d.children[1],d.children[2].list].join();d.remove();r",
        "true,"
    )]
    [InlineData(
        "var f=E('form');var r=[f.autocomplete,f.rel,String(f.relList)];f.autocomplete='off';f.rel='nofollow';r.push(f.outerHTML,f.relList.contains('nofollow'));f.autocomplete='x';r.push(f.autocomplete);r.join()",
        "on,,,<form autocomplete=\"off\" rel=\"nofollow\"></form>,true,on"
    )]
    [InlineData("var s=E('script');s.event='e';s.htmlFor='f';s.outerHTML", "<script event=\"e\" for=\"f\"></script>")]
    [InlineData(
        "var d=E('div');d.style.cssFloat='left';[d.style.cssText,d.style.cssFloat,d.style.float,getComputedStyle(document.body).cssFloat,'cssFloat' in d.style].join()",
        "float: left;,left,left,none,true"
    )]
    [InlineData("var d=E('div');d.innerText='a\\r\\n\\rb\\nc\\n';d.innerHTML", "a<br><br>b<br>c<br>")]
    [InlineData("var d=E('div');d.innerText='\\n';d.innerHTML+d.childNodes.length", "<br>1")]
    [InlineData(
        "[navigator.appName,navigator.appCodeName,navigator.product,navigator.productSub,navigator.vendorSub==='',navigator.doNotTrack,navigator.javaEnabled(),typeof navigator.hardwareConcurrency].join()",
        "Netscape,Mozilla,Gecko,20030107,true,,false,number"
    )]
    [InlineData(
        "[document.prerendering,document.wasDiscarded,document.dir,document.fullscreenElement,document.queryCommandSupported('nope'),document.queryCommandEnabled('nope'),document.queryCommandState('nope'),document.queryCommandIndeterm('nope'),document.queryCommandValue('nope')===''].join()",
        "false,false,,,false,false,false,false,true"
    )]
    [InlineData(
        "var d=E('div');var r=[d.accessKey,d.draggable,d.spellcheck,d.translate,d.inputMode,d.enterKeyHint,d.autocapitalize,d.autofocus,d.nonce];r.map(q=>typeof q+':'+q).join()",
        "string:,boolean:false,boolean:true,boolean:true,string:,string:,string:,boolean:false,string:"
    )]
    [InlineData(
        "var i=E('img');[i.name,i.align,i.border,i.hspace,i.vspace,i.useMap,i.isMap,i.crossOrigin,i.referrerPolicy,i.fetchPriority].map(q=>typeof q+':'+q).join()",
        "string:,string:,string:,number:0,number:0,string:,boolean:false,object:null,string:,string:auto"
    )]
    [InlineData(
        "var i=E('input');var r=[i.src,i.width,i.height,i.align,i.dirName,i.useMap,i.list,i.webkitdirectory].map(q=>typeof q+':'+q);Object.assign(i,{src:'http://x.test/y',width:5,height:6,align:'a',dirName:'d',webkitdirectory:true});r.push(i.outerHTML,i.src);r.join()",
        "string:,number:0,number:0,string:,string:,string:,object:null,boolean:false,<input src=\"http://x.test/y\" width=\"5\" height=\"6\" align=\"a\" dirname=\"d\" webkitdirectory=\"\">,http://x.test/y"
    )]
    [InlineData(
        "var f=new FontFace('My F','url(x.woff2)');[f.family,f.style,f.weight,f.stretch,f.unicodeRange,f.variant,f.featureSettings,f.display,f.ascentOverride,f.descentOverride,f.lineGapOverride,f.sizeAdjust,f.status,String(f)].join('|')",
        "\"My F\"|normal|normal|normal|U+0-10FFFF|normal|normal|auto|normal|normal|normal|100%|unloaded|[object FontFace]"
    )]
    [InlineData(
        "var f=new FontFace('A','url(x.woff2)',{style:'italic',weight:700,display:'swap'});[f.family,f.style,f.weight,f.display].join('|')",
        "A|italic|700|swap"
    )]
    [InlineData("new FontFace('A')", "! TypeError: Failed to construct 'FontFace': 2 arguments required, but only 1 present.")]
    [InlineData("new FontFace()", "! TypeError: Failed to construct 'FontFace': 2 arguments required, but only 0 present.")]
    [InlineData(
        "FontFace('A','x')",
        "! TypeError: Failed to construct 'FontFace': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
    )]
    [InlineData(
        "var f=new FontFace('A','url(x)'),s=document.fonts;var r=[s.add(f)===s,s.add(f).size,s.has(f),[...s][0]===f,[...s.entries()][0].length];s.forEach((a,b,c)=>r.push(a===f,b===f,c===s));r.push(s.delete(f),s.delete(f),s.size);s.add(f);r.push(s.clear(),s.size);r.join()",
        "true,1,true,true,2,true,true,true,true,false,0,,0"
    )]
    [InlineData(
        "document.fonts.add({})",
        "! TypeError: Failed to execute 'add' on 'FontFaceSet': parameter 1 is not of type 'FontFace'."
    )]
    [InlineData(
        "document.fonts.add()",
        "! TypeError: Failed to execute 'add' on 'FontFaceSet': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "document.fonts.has({})",
        "! TypeError: Failed to execute 'has' on 'FontFaceSet': parameter 1 is not of type 'FontFace'."
    )]
    [InlineData(
        "document.fonts.delete({})",
        "! TypeError: Failed to execute 'delete' on 'FontFaceSet': parameter 1 is not of type 'FontFace'."
    )]
    [InlineData(
        "[document.queryCommandSupported('Copy'),document.queryCommandEnabled('copy'),document.queryCommandState('copy')].join()",
        "true,false,false"
    )]
    public void A_script_gets_what_Chrome_gives(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        string script =
            $"(() => {{ try {{ const E = (t) => document.createElement(t); {(source.Contains(';') ? source.Insert(source.LastIndexOf(';') + 1, "return ") : "return " + source)} }} catch (e) {{ return `! ${{e.name}}: ${{e.message}}`; }} }})()";
        Assert.Equal(expected, page.Eval(script));
    }

    [Theory]
    [InlineData("", "EncodingError The source image cannot be decoded.")]
    [InlineData("i.src = 'data:image/gif;base64,AAAA';", "EncodingError The source image cannot be decoded.")]
    [InlineData("i.src = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7';", "read")]
    public void An_image_says_when_it_can_be_drawn(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            $"const i = new Image(); {source} i.decode().then(() => console.log('read'), (e) => console.log(e.name, e.message));"
        );
        page.Settle();
        Assert.Equal([expected], page.Log);
    }

    [Fact]
    public void An_image_of_the_network_says_so_once_it_is_read()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/dir/a.png", "image/png", WebImageStoreTests.Png(7, 5))
            .Give("https://site.test/dir/b.png", "image/png", WebImageStoreTests.Png(7, 5));
        using NetworkPage page = network.OpenHtml("<script></script>");
        page.Run(
            """
            const make = (src) => Object.assign(new Image(), { src }), changed = make('b.png');
            for (const [name, i] of Object.entries({ good: make('a.png'), gone: make('gone.png'), changed }))
                i.decode().then(() => console.log(name, i.naturalWidth), (e) => console.log(name, e.name));
            changed.src = 'a.png';
            """
        );
        page.Settle();
        Assert.Equal(["changed EncodingError", "gone EncodingError", "good 7"], page.Log.Order());
    }

    [Fact]
    public void Fonts_are_ready()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            document.fonts.ready.then((f) => console.log(f === document.fonts, f.status, f.size, f.check('12px serif'), [...f].length));
            document.fonts.load('12px serif').then((f) => console.log(Array.isArray(f), f.length));
            """
        );
        page.Settle();
        Assert.Equal(["true 0", "true loaded 0 true 0"], page.Log);
    }

    [Fact]
    public void A_font_that_a_script_makes_does_not_load()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const f = new FontFace('A', 'url(nope.woff2)'), p = f.load();
            console.log(f.load() === p, f.loaded === p, f.status);
            p.catch((e) => console.log(e.name, e.message, f.status));
            """
        );
        page.Settle();
        Assert.Equal(["true true loading", "NetworkError A network error occurred. error"], page.Log);
    }

    [Fact]
    public void An_observer_hears_of_an_attribute_that_a_property_takes_away()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const i = new Image();
            i.crossOrigin = '';
            i.ariaLabel = 'x';
            new MutationObserver((l) => console.log(l.map((r) => r.attributeName).join())).observe(i, { attributes: true });
            i.crossOrigin = null;
            i.ariaLabel = null;
            """
        );
        page.Settle();
        Assert.Equal(["crossorigin,aria-label"], page.Log);
    }
}
