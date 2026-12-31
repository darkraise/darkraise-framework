using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.BuiltIns;

// Expected values are Node 24's.
[Trait("Category", "Webview")]
public sealed class ProxyTests
{
    [Theory]
    [InlineData(
        "const p = new Proxy({ a: 1 }, { get: (t, k, r) => k in t ? Reflect.get(t, k, r) : k + '?' }); [p.a, p.b, p[1]].join()",
        "1,b?,1?"
    )]
    [InlineData(
        "const t = {}; const p = new Proxy(t, { set(o, k, v) { o[k] = v * 2; return true; } }); p.x = 2; p.x + ',' + t.x",
        "4,4"
    )]
    [InlineData(
        "'use strict'; const p = new Proxy({}, { set: () => false }); try { p.x = 1 } catch (e) { e.message }",
        "'set' on proxy: trap returned falsish for property 'x'"
    )]
    [InlineData(
        "'use strict'; const p = new Proxy({ x: 1 }, { deleteProperty: () => false }); try { delete p.x } catch (e) { e.message }",
        "'deleteProperty' on proxy: trap returned falsish for property 'x'"
    )]
    [InlineData(
        "const log = []; const p = new Proxy({ a: 1, b: 2 }, { ownKeys(t) { log.push('keys'); return Reflect.ownKeys(t); }, getOwnPropertyDescriptor(t, k) { log.push(k); return Reflect.getOwnPropertyDescriptor(t, k); }, get(t, k) { log.push('get ' + k); return t[k]; } }); JSON.stringify({ ...p }) + log.join()",
        "{\"a\":1,\"b\":2}keys,a,get a,b,get b"
    )]
    [InlineData(
        "const p = new Proxy({ a: 1 }, { ownKeys: () => ['a', 'z'], getOwnPropertyDescriptor: (t, k) => ({ value: k, enumerable: true, configurable: true }), get: (t, k) => k }); const s = []; for (const k in p) s.push(k); JSON.stringify(p) + s.join() + Object.keys(p)",
        "{\"a\":\"a\",\"z\":\"z\"}a,za,z"
    )]
    [InlineData(
        "const p = new Proxy([1, 2, 3], {}); p.push(4); [Array.isArray(p), p.length, p.map(x => x * 2), [0].concat(p), [[p]].flat(2), JSON.stringify(p), [...p]].join('|')",
        "true|4|2,4,6,8|0,1,2,3,4|1,2,3,4|[1,2,3,4]|1,2,3,4"
    )]
    [InlineData(
        "const f = new Proxy(function (a) { return this.n + a }, { apply: (t, self, args) => Reflect.apply(t, { n: 10 }, args) }); [typeof f, f(1), f.call(null, 2), f.name, typeof new Proxy({}, {})].join()",
        "function,11,12,,object"
    )]
    [InlineData(
        "class A { constructor(x) { this.x = x } } const P = new Proxy(A, { construct: (t, a, n) => Reflect.construct(t, [a[0] + 1], n) }); class B extends P { get y() { return this.x } } const b = new B(1); [new P(1).x, b.y, b instanceof A, b instanceof P, new P(1) instanceof P].join()",
        "2,2,true,true,true"
    )]
    [InlineData(
        "const { proxy, revoke } = Proxy.revocable({ a: 1 }, {}); const before = proxy.a; revoke(); revoke(); try { proxy.a } catch (e) { before + e.message }",
        "1Cannot perform 'get' on a proxy that has been revoked"
    )]
    [InlineData(
        "const p = new Proxy({}, { has: (t, k) => k === 'q' }); [('q' in p), ('r' in p), Reflect.has(p, 'q')].join()",
        "true,false,true"
    )]
    [InlineData(
        "const o = Object.create(new Proxy({}, { get: (t, k, r) => k === 'n' ? r === o : undefined })); o.n + ',' + o.m",
        "true,undefined"
    )]
    [InlineData(
        "const t = Object.freeze({ a: 1 }); try { new Proxy(t, { get: () => 2 }).a } catch (e) { e.message }",
        "'get' on proxy: property 'a' is a read-only and non-configurable data property on the proxy target but the proxy did not return its actual value (expected '1' but got '2')"
    )]
    [InlineData(
        "try { new Proxy(Object.freeze({ a: 1 }), { ownKeys: () => [] }).x; Object.keys(new Proxy(Object.freeze({ a: 1 }), { ownKeys: () => [] })) } catch (e) { e.message }",
        "'ownKeys' on proxy: trap result did not include 'a'"
    )]
    [InlineData(
        "const p = new Proxy({ a: 1 }, {}); Object.freeze(p); [Object.isFrozen(p), Object.isExtensible(p), Object.getPrototypeOf(p) === Object.prototype, Object.prototype.toString.call(p), String(p)].join()",
        "true,false,true,[object Object],[object Object]"
    )]
    [InlineData("try { Proxy({}, {}) } catch (e) { e.message + '|' } ", "Constructor Proxy requires 'new'|")]
    [InlineData("try { new Proxy(1, {}) } catch (e) { e.message }", "Cannot create proxy with a non-object as target or handler")]
    [InlineData(
        "try { structuredClone(new Proxy({}, {})) } catch (e) { e.name + e.message }",
        "DataCloneErrorFailed to execute 'structuredClone' on 'Window': #<Object> could not be cloned."
    )]
    public void A_proxy_answers_as_its_handler_says(string script, string expected) =>
        Assert.Equal(expected, new ScriptEngine().Evaluate(script).Value.ToString());

    // A store as Vue's: reads are noted, writes run what read.
    [Fact]
    public void A_reactive_store_follows_its_readers() =>
        Assert.Equal(
            "1 item|2 items|2 items|3 items|3 items",
            new ScriptEngine()
                .Evaluate(
                    """
                    const readers = new WeakMap(); let active = null;
                    const reactive = target => new Proxy(target, {
                        get(t, k, r) { if (active) { let of = readers.get(t); if (!of) readers.set(t, of = new Map()); if (!of.has(k)) of.set(k, new Set()); of.get(k).add(active); }
                            const v = Reflect.get(t, k, r); return v !== null && typeof v === 'object' ? reactive(v) : v; },
                        set(t, k, v, r) { const was = t[k], had = Array.isArray(t) ? Number(k) < t.length : k in t; const done = Reflect.set(t, k, v, r);
                            if (!had && Array.isArray(t)) for (const f of readers.get(t)?.get('length') ?? []) f(); else if (was !== v) for (const f of readers.get(t)?.get(k) ?? []) f(); return done; } });
                    const effect = f => { const run = () => { active = run; try { f() } finally { active = null } }; run(); };
                    const log = []; const state = reactive({ list: ['a'] });
                    effect(() => log.push(`${state.list.length} item${state.list.length > 1 ? 's' : ''}`));
                    state.list.push('b'); state.list.push('c');
                    log.join('|')
                    """
                )
                .Value.ToString()
        );

    [Theory]
    [InlineData("let p = {}; for (let i = 0; i < 200000; i++) p = new Proxy(p, {}); try { p.x } catch (e) { e.name }")]
    [InlineData("const t = {}; const p = new Proxy(t, {}); Object.setPrototypeOf(t, p); try { p.x } catch (e) { e.name }")]
    [InlineData("const p = new Proxy({}, { get(t, k, r) { return r[k] } }); try { p.x } catch (e) { e.name }")]
    public void A_proxy_that_asks_itself_without_end_is_an_error(string script) =>
        Assert.Equal("RangeError", new ScriptEngine().Evaluate(script).Value.ToString());
}
