namespace Darkraise.Tests.Web.Bindings;

// Interfaces that scripts test for and make objects of, as Chrome 150 has them: Notification, BroadcastChannel,
// PerformanceObserver, crypto.subtle, FileList, DOMRect, the media elements and contentEditable.
[Trait("Category", "Webview")]
public sealed class ServiceInterfaceTests
{
    [Theory]
    [InlineData(
        "var a=new Audio('x.mp3');[a.tagName,a.getAttribute('src'),a.preload,a instanceof HTMLAudioElement,new Audio().hasAttribute('src'),Audio.name,Audio===HTMLAudioElement].join()",
        "AUDIO,x.mp3,auto,true,false,Audio,false"
    )]
    [InlineData("var v=document.createElement('video');v.currentTime=5;v.currentTime", "5")]
    [InlineData("var c=document.createElement('canvas');c.width=0;[c.toDataURL(),c.toBlob(()=>1)].join()", "data:,,")]
    [InlineData(
        "document.createElement('canvas').toBlob(5)",
        "! TypeError: Failed to execute 'toBlob' on 'HTMLCanvasElement': parameter 1 is not of type 'Function'."
    )]
    [InlineData(
        "var i=document.createElement('input');[i.files,(i.type='file',i.files.length),i.files.item(0),i.files===i.files,i.files[0],i.files instanceof FileList,[...i.files].length].join()",
        ",0,,true,,true,0"
    )]
    [InlineData(
        "new Notification()",
        "! TypeError: Failed to construct 'Notification': 1 argument required, but only 0 present."
    )]
    [InlineData("var w=new BroadcastChannel('x');[w.name,w.onmessage,w.onmessageerror,(w.close(),w.name)].join()", "x,,,x")]
    [InlineData(
        "var w=new BroadcastChannel('x');w.close();w.postMessage(1)",
        "! InvalidStateError: Failed to execute 'postMessage' on 'BroadcastChannel': Channel is closed"
    )]
    [InlineData(
        "new BroadcastChannel()",
        "! TypeError: Failed to construct 'BroadcastChannel': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "new BroadcastChannel('a').postMessage(()=>1)",
        "! DataCloneError: Failed to execute 'postMessage' on 'BroadcastChannel': ()=>1 could not be cloned."
    )]
    [InlineData(
        "new PerformanceObserver()",
        "! TypeError: Failed to construct 'PerformanceObserver': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "new PerformanceObserver(1)",
        "! TypeError: Failed to construct 'PerformanceObserver': parameter 1 is not of type 'Function'."
    )]
    [InlineData(
        "new PerformanceObserver(()=>1).observe()",
        "! TypeError: Failed to execute 'observe' on 'PerformanceObserver': An observe() call must include either entryTypes or type arguments."
    )]
    [InlineData(
        "new PerformanceObserver(()=>1).observe({})",
        "! TypeError: Failed to execute 'observe' on 'PerformanceObserver': An observe() call must include either entryTypes or type arguments."
    )]
    [InlineData(
        "new PerformanceObserver(()=>1).observe({type:'mark',entryTypes:['mark']})",
        "! TypeError: Failed to execute 'observe' on 'PerformanceObserver': An observe() call must not include both entryTypes and type arguments."
    )]
    [InlineData("new PerformanceObserver(()=>1).observe({type:'foo'})", "undefined")]
    [InlineData("new PerformanceObserver(()=>1).observe({entryTypes:['foo']})", "undefined")]
    [InlineData("new PerformanceObserver(()=>1).observe({entryTypes:['mark'],buffered:true})", "undefined")]
    [InlineData(
        "var o=new PerformanceObserver(()=>1);o.observe({type:'mark'});o.observe({entryTypes:['mark']})",
        "! InvalidModificationError: Failed to execute 'observe' on 'PerformanceObserver': This PerformanceObserver has performed observe({type:...}, therefore it cannot perform observe({entryTypes:...})"
    )]
    [InlineData(
        "var o=new PerformanceObserver(()=>1);o.observe({entryTypes:['mark']});o.observe({type:'mark'})",
        "! InvalidModificationError: Failed to execute 'observe' on 'PerformanceObserver': This observer has performed observe({entryTypes:...}, therefore it cannot perform observe({type:...})"
    )]
    [InlineData(
        "var o=new PerformanceObserver(()=>1);o.observe({type:'mark'});performance.mark('m1');performance.measure('m2');var t=o.takeRecords();[t.length,t[0].name,o.takeRecords().length].join()",
        "1,m1,0"
    )]
    [InlineData(
        "reportError()",
        "! TypeError: Failed to execute 'reportError' on 'Window': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "[typeof crypto.subtle.digest,Object.prototype.toString.call(crypto.subtle),crypto.subtle===crypto.subtle].join()",
        "function,[object SubtleCrypto],true"
    )]
    [InlineData(
        "var v=document.createElement('video');[v.canPlayType(''),v.canPlayType('foo/bar'),v.paused,v.ended,v.currentTime,v.duration,v.volume,v.muted,v.readyState,v.networkState,v.error,v.playbackRate,v.defaultPlaybackRate,v.autoplay,v.loop,v.controls,v.seeking,v.buffered.length,v.preload,v.defaultMuted,v.currentSrc,v.videoWidth,v.poster,v.pause(),v.load(),v.textTracks.length,v.HAVE_NOTHING,HTMLMediaElement.NETWORK_NO_SOURCE].join()",
        ",,true,false,0,NaN,1,false,0,0,,1,1,false,false,false,false,0,metadata,false,,0,,,,0,0,3"
    )]
    [InlineData(
        "var c=document.createElement('canvas');[c.width,c.height,c.getContext('foo'),c.getContext.length].join()",
        "300,150,,1"
    )]
    [InlineData(
        "c=document.createElement('canvas').getContext()",
        "! TypeError: Failed to execute 'getContext' on 'HTMLCanvasElement': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "[b.isContentEditable,b.contentEditable,(b.contentEditable=true,b.outerHTML),b.isContentEditable,b.firstChild.parentNode.contentEditable].join()",
        "false,inherit,<b id=\"b\" contenteditable=\"true\">big</b>,true,true"
    )]
    [InlineData(
        "b.contentEditable='nope'",
        "! SyntaxError: Failed to set the 'contentEditable' property on 'HTMLElement': The value provided ('nope') is not one of 'true', 'false', 'plaintext-only', or 'inherit'."
    )]
    [InlineData(
        "b.contentEditable='true';var i=b.appendChild(document.createElement('i'));[i.isContentEditable,i.contentEditable,(i.contentEditable='FALSE',i.isContentEditable),i.contentEditable,(i.contentEditable='plaintext-only',i.outerHTML),(i.contentEditable='inherit',i.outerHTML)].join()",
        "true,inherit,false,false,<i contenteditable=\"plaintext-only\"></i>,<i></i>"
    )]
    [InlineData(
        "var r=new DOMRect(1,2,-3,4);[r.left,r.right,r.top,r.bottom,r.x,r.width,JSON.stringify(r)].join()",
        "-2,1,2,6,1,-3,{\"x\":1,\"y\":2,\"width\":-3,\"height\":4,\"top\":2,\"right\":1,\"bottom\":6,\"left\":-2}"
    )]
    [InlineData("var r=new DOMRect();r.x='5';[r.x,r.left,r.right].join()", "5,5,5")]
    public void A_script_gets_what_Chrome_gives(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("<b id=\"b\">big</b>");
        string script =
            $"(() => {{ try {{ var b = document.getElementById('b'); {(source.Contains(';') ? source.Insert(source.LastIndexOf(';') + 1, "return ") : "return " + source)} }} catch (e) {{ return `! ${{e.name}}: ${{e.message}}`; }} }})()";
        Assert.Equal(expected, page.Eval(script));
    }

    [Fact]
    public void A_notification_is_refused_and_says_so()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const L = (...a) => console.log(a.join(' '));
            L(Notification.permission);
            Notification.requestPermission((p) => L('cb', p)).then((p) => L('then', p));
            const n = new Notification('t', { body: 'b', tag: 'x', data: 5 });
            L(n.title, n.body, n.tag, n.data);
            n.onerror = (e) => L(e.type, e.constructor.name);
            """
        );
        page.Settle();
        Assert.Equal(["denied", "t b x 5"], page.Log.Take(2));
        Assert.Equal(["cb denied", "error Event", "then denied"], page.Log.Skip(2).Order());
    }

    [Fact]
    public void A_broadcast_reaches_the_other_channels_of_its_name()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const a = new BroadcastChannel('q'), b = new BroadcastChannel('q'), c = new BroadcastChannel('z');
            for (const [k, x] of [['a', a], ['b', b], ['c', c]])
                x.onmessage = (e) => console.log(k, JSON.stringify(e.data), e.origin === self.origin, e.source, e.ports.length);
            a.postMessage({ x: 1 });
            console.log('posted');
            const gone = new BroadcastChannel('g'), from = new BroadcastChannel('g');
            gone.onmessage = () => console.log('gone');
            from.postMessage(1);
            gone.close();
            from.postMessage(2);
            """
        );
        page.Settle();
        Assert.Equal(["posted", "b {\"x\":1} true null 0"], page.Log);
    }

    [Theory]
    [InlineData("'SHA-1', abc", "a9993e364706816aba3e25717850c26c9cd0d89d")]
    [InlineData("'sha-256', abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData(
        "{ name: 'SHA-384' }, abc",
        "cb00753f45a35e8bb5a03d699ac65007272c32ab0eded1631a8b605a43ff5bed8086072ba1e7cc2358baeca134c825a7"
    )]
    [InlineData(
        "'SHA-512', abc",
        "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f"
    )]
    [InlineData("'SHA-256', new DataView(abc.buffer, 1, 1)", "3e23e8160039594a33894f6564e1b1348bbd7a0088d42c4acb73eeaed59c009d")]
    [InlineData("'MD5', abc", "NotSupportedError Failed to execute 'digest' on 'SubtleCrypto': Algorithm: Unrecognized name")]
    [InlineData(
        "'SHA-1', 'x'",
        "TypeError Failed to execute 'digest' on 'SubtleCrypto': The provided value is not of type '(ArrayBuffer or ArrayBufferView)'."
    )]
    [InlineData("'SHA-1'", "TypeError Failed to execute 'digest' on 'SubtleCrypto': 2 arguments required, but only 1 present.")]
    [InlineData("{}, abc", "TypeError Failed to execute 'digest' on 'SubtleCrypto': Algorithm: name: Missing or not a string")]
    public void A_digest_is_the_one_of_its_name(string arguments, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            $$"""
            const abc = new TextEncoder().encode('abc');
            crypto.subtle.digest({{arguments}}).then(
                (made) => console.log([...new Uint8Array(made)].map((v) => v.toString(16).padStart(2, '0')).join('')),
                (e) => console.log(e.name, e.message));
            """
        );
        page.Settle();
        Assert.Equal([expected], page.Log);
    }

    [Fact]
    public void Keys_are_refused()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "crypto.subtle.importKey('raw', new Uint8Array(3), 'HMAC', false, ['sign']).catch((e) => console.log(e.name))"
        );
        page.Settle();
        Assert.Equal(["NotSupportedError"], page.Log);
    }

    [Fact]
    public void A_performance_observer_is_told_of_the_marks_after_it()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const L = (...a) => console.log(a.join(' '));
            const o = new PerformanceObserver(function (l, ob, x) {
                L(this === o, ob === o, JSON.stringify(x), l.constructor.name, l.getEntries().map((e) => e.name).join('+'),
                    l.getEntriesByType('mark').length, l.getEntriesByName('k1').length);
                o.disconnect();
                performance.mark('k3');
            });
            o.observe({ type: 'mark' });
            performance.mark('k1');
            performance.mark('k2');
            L('sync');
            """
        );
        page.Settle();
        Assert.Equal(["sync", "true true {\"droppedEntriesCount\":0} PerformanceObserverEntryList k1+k2 2 1"], page.Log);
    }

    [Fact]
    public void A_performance_observer_may_ask_for_the_entries_before_it_and_the_page()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            performance.mark('old1', { startTime: 5 });
            const seen = new PerformanceObserver((l) => console.log(l.getEntries().map((e) => e.name).join('+')));
            seen.observe({ type: 'mark', buffered: true });
            seen.observe({ type: 'measure', buffered: true });
            performance.measure('old2');
            new PerformanceObserver((l) => console.log(l.getEntries().length, l.getEntries()[0].entryType, document.readyState))
                .observe({ type: 'navigation', buffered: true });
            """
        );
        page.Settle();
        Assert.Equal(["old2+old1", "1 navigation complete"], page.Log);
    }

    [Fact]
    public void An_error_that_a_script_reports_is_one_no_script_caught()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            const x = new TypeError('bad');
            addEventListener('error', (e) => { console.log(e.type, e.message, e.error === x, e.cancelable); if (e.error === x) e.preventDefault(); });
            reportError(x);
            reportError(5);
            console.log('end');
            """
        );
        Assert.Equal(["error Uncaught TypeError: bad true true", "error Uncaught 5 false true", "end"], page.Log);
        Assert.Contains("5", Assert.Single(page.ScriptIssues).Message);
    }

    [Fact]
    public void A_video_without_formats_refuses_to_play()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "document.createElement('video').play().then(() => console.log('plays'), (e) => console.log(e.name))"
        );
        page.Settle();
        Assert.Equal(["NotSupportedError"], page.Log);
    }
}
