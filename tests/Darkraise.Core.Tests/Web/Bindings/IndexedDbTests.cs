using Darkraise.Scripting;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// IndexedDB. Values, orders and messages are those that Chrome 150 gives for the same scripts.
[Trait("Category", "Webview")]
public sealed class IndexedDbTests
{
    // Opens a database of four stores as `d`, which has records in `s`, and gives a transaction of all of them as `t`.
    private const string Script = """
        const log = [];
        const R = r => new Promise((y, n) => { r.onsuccess = () => y(r.result); r.onerror = e => { e.preventDefault(); n(r.error) } });
        const D = t => new Promise(y => { t.oncomplete = () => y('complete'); t.onabort = () => y('abort ' + (t.error && t.error.name)) });
        const T = f => { try { return f() } catch (e) { return e.name + ': ' + e.message } };
        const J = JSON.stringify;
        const walk = (q, out = []) => new Promise(y => q.onsuccess = () => {
            const c = q.result; if (!c) return y(out); out.push([c.key, c.primaryKey]); c.continue() });
        const make = (d) => {
            const s = d.createObjectStore('s', { keyPath: 'id' });
            s.createIndex('byN', 'n'); s.createIndex('tags', 't', { multiEntry: true }); s.createIndex('u', 'u', { unique: true });
            d.createObjectStore('q', { autoIncrement: true }); d.createObjectStore('k');
            d.createObjectStore('ki', { keyPath: 'a.b', autoIncrement: true });
            return s };
        const open = async () => {
            const o = indexedDB.open('a', 3); o.onupgradeneeded = () => make(o.result);
            const d = await R(o), t = d.transaction(['s', 'q', 'k', 'ki'], 'readwrite'), s = t.objectStore('s');
            s.put({ id: 2, n: 'b', t: ['x', 'y', 'x'], u: 1 }); s.put({ id: 1, n: 'a', t: ['y'], u: 2 });
            s.put({ id: 's', n: 'b' }); s.put({ id: new Date(5), n: 3 }); s.put({ id: [1, 'z'], n: 1 });
            return { d, t, s, k: t.objectStore('k'), q: t.objectStore('q'), ki: t.objectStore('ki') } };
        const use = f => open().then(f).then(v => console.log(typeof v === 'string' ? v : J(v)), e => console.log(e.name + ': ' + e.message));
        """;

    private static Scripted.Page Open(WebLimits? limits = null) => Scripted.Open("", Script, limits: limits);

    private static string Last(Scripted.Page page, string script)
    {
        page.Do(script);
        for (int i = 0; i < 4; i++)
        {
            page.Settle();
            page.Advance(25);
        }
        page.Settle();
        return page.Log[^1];
    }

    [Theory]
    [InlineData("s.getAllRecords({ query: IDBKeyRange.bound(1, 2), count: 1 })", """[[1,1,"a"]]""")]
    [InlineData("s.getAllRecords({ query: IDBKeyRange.bound(1, 2), direction: 'prev' })", """[[2,2,"b"],[1,1,"a"]]""")]
    [InlineData("s.index('byN').getAllRecords({ query: 'b' })", """[["b",2,"b"],["b","s","b"]]""")]
    [InlineData("s.index('byN').getAllRecords({ query: 'b', direction: 'prev' })", """[["b","s","b"],["b",2,"b"]]""")]
    [InlineData(
        "s.index('byN').getAllRecords({ query: IDBKeyRange.lowerBound('a'), direction: 'nextunique' })",
        """[["a",1,"a"],["b",2,"b"]]"""
    )]
    [InlineData(
        "s.index('byN').getAllRecords({ query: IDBKeyRange.lowerBound('a'), direction: 'prevunique' })",
        """[["b",2,"b"],["a",1,"a"]]"""
    )]
    [InlineData("s.getAllRecords({ count: 0, query: 1 })", """[[1,1,"a"]]""")]
    public void All_records_come_with_their_keys_in_either_direction(string script, string expected)
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            expected,
            Last(page, $"use(({{ s }}) => R({script}).then(all => all.map(r => [r.key, r.primaryKey, r.value.n])))")
        );
    }

    [Theory]
    [InlineData("R(s.getAll({ query: IDBKeyRange.bound(1, 2), direction: 'prev' })).then(all => all.map(v => v.id))", "[2,1]")]
    [InlineData("R(s.getAll({ count: 1 })).then(all => all.map(v => v.id))", "[1]")]
    [InlineData("R(s.getAll({ query: null }, 1)).then(all => all.length)", "5")]
    [InlineData("R(s.index('byN').getAllKeys({ direction: 'prev', query: 'b' }))", """["s",2]""")]
    [InlineData("R(s.getAll([1]))", "[]")]
    [InlineData("R(s.getAllRecords(IDBKeyRange.only(2))).then(all => all.length)", "5")]
    [InlineData("R(s.getAllRecords()).then(all => Object.prototype.toString.call(all[0]))", "[object IDBRecord]")]
    [InlineData(
        "T(() => s.getAllRecords(2))",
        "TypeError: Failed to execute 'getAllRecords' on 'IDBObjectStore': The provided value is not of type 'IDBGetAllOptions'."
    )]
    [InlineData(
        "T(() => s.getAllRecords({ direction: 'x' }))",
        "TypeError: Failed to execute 'getAllRecords' on 'IDBObjectStore': Failed to read the 'direction' property from 'IDBGetAllOptions': The provided value 'x' is not a valid enum value of type IDBCursorDirection."
    )]
    [InlineData(
        "T(() => s.getAllRecords({ query: {} }))",
        "DataError: Failed to execute 'getAllRecords' on 'IDBObjectStore': The parameter is not a valid key."
    )]
    [InlineData(
        "T(() => s.getAllRecords({ count: -1 }))",
        "TypeError: Failed to execute 'getAllRecords' on 'IDBObjectStore': Failed to read the 'count' property from 'IDBGetAllOptions': Value is outside the 'unsigned long' value range."
    )]
    [InlineData(
        "T(() => s.name = 'q')",
        "InvalidStateError: Failed to set the 'name' property on 'IDBObjectStore': The database is not running a version change transaction."
    )]
    [InlineData(
        "T(() => s.index('byN').name = 'q')",
        "InvalidStateError: Failed to set the 'name' property on 'IDBIndex': The database is not running a version change transaction."
    )]
    public void Options_say_what_all_of_a_store_are(string script, string expected)
    {
        using Scripted.Page page = Open();

        Assert.Equal(expected, Last(page, $"use(({{ s }}) => {script})"));
    }

    [Theory]
    [InlineData(
        "s.name = 's2'; [s.name, [...d.objectStoreNames], [...t.objectStoreNames], t.objectStore('s2') === s]",
        """["s2",["k","ki","q","s2"],["k","ki","q","s2"],true]"""
    )]
    [InlineData("s.name = 's'; s.name", "s")]
    [InlineData(
        "T(() => s.name = 'k')",
        "ConstraintError: Failed to set the 'name' property on 'IDBObjectStore': An object store with the specified name already exists."
    )]
    [InlineData(
        "s.name = 's2'; T(() => t.objectStore('s'))",
        "NotFoundError: Failed to execute 'objectStore' on 'IDBTransaction': The specified object store was not found."
    )]
    [InlineData(
        "i = s.index('byN'); i.name = 5; [i.name, [...s.indexNames], s.index('5') === i]",
        """["5",["5","tags","u"],true]"""
    )]
    [InlineData(
        "T(() => s.index('byN').name = 'u')",
        "ConstraintError: Failed to set the 'name' property on 'IDBIndex': An index with the specified name already exists."
    )]
    [InlineData(
        "k = t.objectStore('k'); k.name = 't'; s.name = 'k'; k.name = 's'; [...d.objectStoreNames]",
        """["k","ki","q","s"]"""
    )]
    [InlineData(
        "n = d.createObjectStore('n'); d.deleteObjectStore('n'); T(() => n.name = 'm')",
        "InvalidStateError: Failed to set the 'name' property on 'IDBObjectStore': The object store has been deleted."
    )]
    [InlineData(
        "n = s.createIndex('n', 'n'); s.deleteIndex('n'); T(() => n.name = 'm')",
        "InvalidStateError: Failed to set the 'name' property on 'IDBIndex': The index or its object store has been deleted."
    )]
    [InlineData(
        "n = d.createObjectStore('f'); n.name = 'g'; s.name = 's2'; i = s.index('byN'); i.name = 'z'; t.abort(); setTimeout(() => console.log(J([n.name, s.name, i.name, [...d.objectStoreNames]])), 20)",
        """["f","s","byN",["k","ki","q","s"]]"""
    )]
    [InlineData(
        "t.abort(); T(() => s.name = 'v')",
        "TransactionInactiveError: Failed to set the 'name' property on 'IDBObjectStore': The transaction has finished."
    )]
    public void A_store_and_an_index_take_another_name_while_the_version_changes(string script, string expected)
    {
        using Scripted.Page page = Open();
        int last = script.LastIndexOf("; ", StringComparison.Ordinal);
        string code = last < 0 ? $"return {script}" : $"{script[..last]}; return {script[(last + 2)..]}";

        Assert.Equal(
            expected,
            Last(
                page,
                "open().then(({ d }) => { d.close(); const o = indexedDB.open('a', 4); o.onerror = e => e.preventDefault(); o.onupgradeneeded = () => {"
                    + "let i, n, k; const d = o.result, t = o.transaction, s = t.objectStore('s');"
                    + $"const v = (() => {{ {code} }})(); console.log(typeof v === 'string' ? v : J(v)) }} }})"
            )
        );
    }

    [Theory]
    [InlineData(
        "R(s.getAll())",
        """[{"id":1,"n":"a","t":["y"],"u":2},{"id":2,"n":"b","t":["x","y","x"],"u":1},{"id":"1970-01-01T00:00:00.005Z","n":3},{"id":"s","n":"b"},{"id":[1,"z"],"n":1}]"""
    )]
    [InlineData("R(s.getAllKeys(IDBKeyRange.lowerBound(1, true), 2))", """[2,"1970-01-01T00:00:00.005Z"]""")]
    [InlineData("R(s.index('byN').getAllKeys())", """[[1,"z"],"1970-01-01T00:00:00.005Z",1,2,"s"]""")]
    [InlineData("R(s.index('tags').getAllKeys())", "[2,1,2]")]
    [InlineData("R(s.index('byN').get('b'))", """{"id":2,"n":"b","t":["x","y","x"],"u":1}""")]
    [InlineData("R(s.index('byN').getKey('b'))", "2")]
    [InlineData("R(s.get(99)).then(String)", "undefined")]
    [InlineData("Promise.all([R(s.count()), R(s.index('byN').count('b')), R(s.count(1))])", "[5,2,1]")]
    [InlineData(
        "walk(s.index('byN').openCursor())",
        """[[1,[1,"z"]],[3,"1970-01-01T00:00:00.005Z"],["a",1],["b",2],["b","s"]]"""
    )]
    [InlineData(
        "walk(s.index('byN').openCursor(null, 'nextunique'))",
        """[[1,[1,"z"]],[3,"1970-01-01T00:00:00.005Z"],["a",1],["b",2]]"""
    )]
    [InlineData(
        "walk(s.index('byN').openKeyCursor(null, 'prev'))",
        """[["b","s"],["b",2],["a",1],[3,"1970-01-01T00:00:00.005Z"],[1,[1,"z"]]]"""
    )]
    [InlineData(
        "walk(s.index('byN').openCursor(null, 'prevunique'))",
        """[["b",2],["a",1],[3,"1970-01-01T00:00:00.005Z"],[1,[1,"z"]]]"""
    )]
    [InlineData("R(s.add({ id: 1 }))", "ConstraintError: Key already exists in the object store.")]
    [InlineData(
        "R(s.put({ id: 77, u: 2 }))",
        "ConstraintError: Unable to add key to index 'u': at least one key does not satisfy the uniqueness requirements."
    )]
    [InlineData("Promise.all([R(q.put('a')), R(q.put('b', 7)), R(q.put('c')), R(q.get(8))])", """[1,7,8,"c"]""")]
    [InlineData("Promise.all([R(ki.put({})), R(ki.getAll())])", """[1,[{"a":{"b":1}}]]""")]
    [InlineData("(s.delete(IDBKeyRange.bound(1, 2)), R(s.index('tags').count()))", "0")]
    [InlineData("(s.clear(), Promise.all([R(s.count()), R(s.index('byN').count())]))", "[0,0]")]
    public void A_transaction_reads_and_writes(string script, string expected)
    {
        using Scripted.Page page = Open();

        Assert.Equal(expected, Last(page, $"use(({{ d, t, s, k, q, ki }}) => {script})"));
    }

    [Theory]
    [InlineData(
        "s.put({ n: 1 })",
        "DataError: Failed to execute 'put' on 'IDBObjectStore': Evaluating the object store's key path did not yield a value."
    )]
    [InlineData(
        "s.put({ id: undefined })",
        "DataError: Failed to execute 'put' on 'IDBObjectStore': Evaluating the object store's key path yielded a value that is not a valid key."
    )]
    [InlineData(
        "s.put({ id: 1 }, 1)",
        "DataError: Failed to execute 'put' on 'IDBObjectStore': The object store uses in-line keys and the key parameter was provided."
    )]
    [InlineData(
        "s.put({ id: 1, f() {} })",
        "DataCloneError: Failed to execute 'put' on 'IDBObjectStore': f() {} could not be cloned."
    )]
    [InlineData("s.get({})", "DataError: Failed to execute 'get' on 'IDBObjectStore': The parameter is not a valid key.")]
    [InlineData("s.get(NaN)", "DataError: Failed to execute 'get' on 'IDBObjectStore': The parameter is not a valid key.")]
    [InlineData("s.get(null)", "DataError: Failed to execute 'get' on 'IDBObjectStore': No key or key range specified.")]
    [InlineData("s.get()", "TypeError: Failed to execute 'get' on 'IDBObjectStore': 1 argument required, but only 0 present.")]
    [InlineData(
        "ki.put({ a: 1 })",
        "DataError: Failed to execute 'put' on 'IDBObjectStore': A generated key could not be inserted into the value."
    )]
    [InlineData(
        "s.count().result",
        "InvalidStateError: Failed to read the 'result' property from 'IDBRequest': The request has not finished."
    )]
    [InlineData(
        "t.objectStore('x')",
        "NotFoundError: Failed to execute 'objectStore' on 'IDBTransaction': The specified object store was not found."
    )]
    [InlineData(
        "s.index('x')",
        "NotFoundError: Failed to execute 'index' on 'IDBObjectStore': The specified index was not found."
    )]
    [InlineData(
        "d.transaction('x')",
        "NotFoundError: Failed to execute 'transaction' on 'IDBDatabase': One of the specified object stores was not found."
    )]
    [InlineData(
        "d.transaction([])",
        "InvalidAccessError: Failed to execute 'transaction' on 'IDBDatabase': The storeNames parameter was empty."
    )]
    [InlineData(
        "d.transaction('s').objectStore('s').clear()",
        "ReadOnlyError: Failed to execute 'clear' on 'IDBObjectStore': The transaction is read-only."
    )]
    [InlineData(
        "d.createObjectStore('x')",
        "InvalidStateError: Failed to execute 'createObjectStore' on 'IDBDatabase': The database is not running a version change transaction."
    )]
    [InlineData(
        "(t.commit(), s.get(1))",
        "TransactionInactiveError: Failed to execute 'get' on 'IDBObjectStore': The transaction has finished."
    )]
    [InlineData(
        "IDBKeyRange.bound(2, 1)",
        "DataError: Failed to execute 'bound' on 'IDBKeyRange': The lower key is greater than the upper key."
    )]
    [InlineData(
        "IDBKeyRange.bound(1, 1, true)",
        "DataError: Failed to execute 'bound' on 'IDBKeyRange': The lower key and upper key are equal and one of the bounds is open."
    )]
    [InlineData(
        "indexedDB.open('a', 0)",
        "TypeError: Failed to execute 'open' on 'IDBFactory': The version provided must not be 0."
    )]
    [InlineData(
        "[indexedDB.cmp(1, 2), indexedDB.cmp('a', 1), indexedDB.cmp([1], [1]), indexedDB.cmp(new Date(1), 'a')].join()",
        "-1,1,0,-1"
    )]
    [InlineData(
        "[d.name, d.version, [...d.objectStoreNames], d, d.objectStoreNames.contains('s'), d.objectStoreNames.item(9)].join()",
        "a,3,k,ki,q,s,[object IDBDatabase],true,"
    )]
    [InlineData(
        "[t.mode, t.durability, t.db === d, t.error, t.objectStore('s') === s, s.keyPath, s.autoIncrement, [...s.indexNames]].join()",
        "readwrite,default,true,,true,id,false,byN,tags,u"
    )]
    public void A_member_answers_or_refuses(string script, string expected)
    {
        using Scripted.Page page = Open();

        Assert.Equal(expected, Last(page, $"use(({{ d, t, s, k, q, ki }}) => T(() => {script}))"));
    }

    [Fact]
    public void A_database_is_made_before_it_is_open()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            "up 0 3 done versionchange|complete|success null",
            Last(
                page,
                """
                const o = indexedDB.open('a', 3);
                o.onupgradeneeded = e => { make(o.result); o.transaction.oncomplete = () => log.push('complete');
                    log.push(['up', e.oldVersion, e.newVersion, o.readyState, o.transaction.mode].join(' ')) };
                o.onsuccess = () => { log.push('success ' + o.transaction); console.log(log.join('|')) }
                """
            )
        );
    }

    [Fact]
    public void Transactions_run_in_the_order_they_were_made()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["t1","t1b","t2 6"]""",
            Last(
                page,
                """
                use(async ({ d }) => {
                    const t1 = d.transaction('k', 'readwrite'), t2 = d.transaction('k');
                    t2.objectStore('k').get('a').onsuccess = e => log.push('t2 ' + e.target.result);
                    t1.objectStore('k').put(5, 'a').onsuccess = () => { log.push('t1');
                        t1.objectStore('k').put(6, 'a').onsuccess = () => log.push('t1b') };
                    await D(t2); return log })
                """
            )
        );
    }

    [Fact]
    public void An_error_goes_up_to_the_database_and_takes_everything_back()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["abort ConstraintError",["req","tx true","db 3"],1,5]""",
            Last(
                page,
                """
                use(async ({ d, t, k }) => {
                    k.put(1, 'a'); await D(t);
                    const u = d.transaction(['k', 's'], 'readwrite'), s = u.objectStore('k');
                    u.objectStore('s').clear(); s.put(2, 'a');
                    const r = s.add(3, 'a'); r.onerror = () => log.push('req');
                    u.onerror = e => log.push('tx ' + (e.target === r)); d.onerror = e => log.push('db ' + e.eventPhase);
                    const end = await D(u), v = d.transaction(['k', 's']);
                    return [end, log, await R(v.objectStore('k').get('a')), await R(v.objectStore('s').index('byN').count())] })
                """
            )
        );
    }

    [Fact]
    public void An_aborted_transaction_tells_each_request()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["tx error","AbortError truetrue","tx error","tx abort null","db abort true"]""",
            Last(
                page,
                """
                use(async ({ d, t }) => {
                    await D(t);
                    const u = d.transaction('s', 'readwrite'), s = u.objectStore('s');
                    s.clear(); const r = s.count();
                    r.onerror = e => log.push(r.error.name + ' ' + e.bubbles + e.cancelable);
                    u.onerror = () => log.push('tx error'); u.onabort = () => log.push('tx abort ' + u.error);
                    d.onabort = e => log.push('db abort ' + (e.target === u));
                    u.abort(); await new Promise(y => setTimeout(y, 50)); return log })
                """
            )
        );
    }

    [Fact]
    public void A_cursor_changes_and_deletes_what_it_is_at()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["1 DataError InvalidStateError 1","2","s","end",["z",3,"b",1]]""",
            Last(
                page,
                """
                use(({ s }) => new Promise(y => {
                    const q = s.openCursor(); let n = 0; const name = f => { try { f() } catch (e) { return e.name } };
                    q.onsuccess = () => { const c = q.result;
                        if (!c) { log.push('end'); return s.getAll().onsuccess = e => y([...log, e.target.result.map(v => v.n)]) }
                        if (n++ == 0) { c.update({ ...c.value, n: 'z' }); const back = name(() => c.continue(0)); c.continue(2);
                            log.push([1, back, name(() => c.continue()), c.key].join(' ')) }
                        else if (n == 2) { log.push(String(c.key)); c.delete(); c.advance(2) }
                        else { log.push(String(c.key)); c.advance(9) } } }))
                """
            )
        );
    }

    [Fact]
    public void A_new_version_waits_for_the_open_connections()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["AbortError",["vc 3 4","blocked 34","up 3"],3,["k","ki","q","s"],"InvalidStateError"]""",
            Last(
                page,
                """
                use(async ({ d }) => {
                    d.onversionchange = e => { log.push(`vc ${e.oldVersion} ${e.newVersion}`); setTimeout(() => d.close(), 20) };
                    const r = indexedDB.open('a', 4);
                    r.onblocked = e => log.push('blocked ' + e.oldVersion + e.newVersion);
                    r.onupgradeneeded = e => { log.push('up ' + e.oldVersion); r.result.deleteObjectStore('q'); r.transaction.abort() };
                    const end = await R(r).catch(e => e.name), again = await R(indexedDB.open('a'));
                    return [end, log, again.version, [...again.objectStoreNames], T(() => d.transaction('s')).split(':')[0]] })
                """
            )
        );
    }

    [Fact]
    public void A_deleted_database_is_gone()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["[object IDBVersionChangeEvent]",3,null,"undefined",1,0]""",
            Last(
                page,
                """
                use(async ({ d }) => {
                    d.close(); const before = (await indexedDB.databases()).length, r = indexedDB.deleteDatabase('a');
                    const e = await new Promise(y => r.onsuccess = y);
                    return [String(e), e.oldVersion, e.newVersion, String(r.result), before, (await indexedDB.databases()).length] })
                """
            )
        );
    }

    [Fact]
    public void A_lower_version_is_refused()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            "VersionError: The requested version (2) is less than the existing version (3).",
            Last(page, "use(() => R(indexedDB.open('a', 2)))")
        );
    }

    [Fact]
    public void Many_openings_do_not_wait_a_turn_each()
    {
        using Scripted.Page page = Open();
        page.Do("let n = 0; for (let i = 0; i < 100; i++) indexedDB.open('b').onsuccess = () => n++");

        for (int i = 0; i < 4; i++)
            page.Advance(1);

        Assert.Equal("100", page.Eval("n"));
    }

    [Fact]
    public void A_request_that_a_limit_ends_ends_its_transaction()
    {
        using Scripted.Page page = Open(new WebLimits { Scripts = new ScriptLimits { MaxTaskAllocation = 8 * 1024 * 1024 } });
        page.Do(
            """
            use(async ({ d, t }) => {
                await D(t);
                for (let i = 0; i < 6; i++) {
                    const w = d.transaction('k', 'readwrite'); w.objectStore('k').put(new Array(3e4).fill(i), i); await D(w) }
                const v = d.transaction('k'), r = v.objectStore('k').getAll();
                r.onerror = e => { log.push(r.error.name); e.preventDefault() };
                return [await D(v), log] })
            """
        );
        for (int i = 0; i < 20; i++)
            page.Advance(1);

        Assert.Equal("""["abort AbortError",["AbortError"]]""", page.Log[^1]);
    }

    // §5.9 and §5.10; a promise that a listener leaves refused is none.
    [Theory]
    [InlineData(
        "k.put(1, 1).onsuccess = () => { throw new TypeError('q') }",
        "abort AbortError: Uncaught exception in event handler."
    )]
    [InlineData(
        "{ k.add(1, 1); k.add(1, 1).onerror = e => { e.preventDefault(); throw 1 } }",
        "abort AbortError: Uncaught exception in event handler."
    )]
    [InlineData("k.put(1, 1).onsuccess = () => { t.abort(); throw 1 }", "abort AbortError: Uncaught exception in event handler.")]
    [InlineData("k.put(1, 1).onsuccess = () => { t.commit(); throw 1 }", "complete")]
    [InlineData("k.put(1, 1).onsuccess = () => { Promise.reject(1) }", "complete")]
    public void What_a_listener_throws_ends_the_transaction(string script, string expected)
    {
        using Scripted.Page page = Open();
        page.Do(
            $"use(({{ t, k }}) => new Promise(y => {{ t.oncomplete = () => y('complete'); t.onabort = () => y('abort ' + t.error.name + ': ' + t.error.message); {script} }}))"
        );
        for (int i = 0; i < 4; i++)
            page.Advance(25);

        Assert.Equal(expected, page.Log[^1]);
    }

    [Fact]
    public void What_is_thrown_as_a_database_is_made_ends_it()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            """["AbortError: Version change transaction was aborted in upgradeneeded event handler.",0]""",
            Last(
                page,
                """
                use(async () => { const r = indexedDB.open('t'); r.onupgradeneeded = () => { r.result.createObjectStore('s'); throw 1 };
                    const end = await R(r).catch(e => e.name + ': ' + e.message);
                    return [end, (await indexedDB.databases()).filter(d => d.name == 't').length] })
                """
            )
        );
    }

    [Theory]
    [InlineData("put({}, Infinity)", "put({})", "ConstraintError: Maximum key generator value reached.")]
    [InlineData("put({}, 2 ** 53 - 1)", "put({})", "9007199254740992")]
    [InlineData("put({}, 2 ** 53)", "put({})", "ConstraintError: Maximum key generator value reached.")]
    [InlineData("put({ u: 0 })", "put({ u: 2 })", "1")]
    [InlineData("put({ u: 0 }, 9)", "put({ u: 2 })", "1")]
    [InlineData("put({}, 2.7)", "put({})", "3")]
    public void A_made_key_follows_the_numbers_that_were_stored(string first, string then, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        page.Do(
            $$"""
            let end;
            const o = indexedDB.open('made');
            o.onupgradeneeded = () => {
                const s = o.result.createObjectStore('s', { autoIncrement: true });
                s.createIndex('u', 'u', { unique: true });
                s.put({ u: 0 }, 'a');
                s.{{first}}.onerror = e => e.preventDefault();
                const r = s.{{then}};
                r.onsuccess = () => end = String(r.result);
                r.onerror = () => end = `${r.error.name}: ${r.error.message}`;
            }
            """
        );
        for (int i = 0; i < 20 && page.Eval("end") == "undefined"; i++)
            page.Advance(1);

        Assert.Equal(expected, page.Eval("end"));
    }

    // Each step has the time of a task, and taking all of it back takes longer.
    [Fact]
    public void Changes_that_take_long_to_take_back_are_taken_back_whole()
    {
        using Scripted.Page page = Open();
        page.Do(
            """
            let waits = false, go = false, end;
            use(async ({ d, t, s }) => {
                await D(t);
                let w = d.transaction('s', 'readwrite');
                for (let i = 0; i < 40; i++) w.objectStore('s').put({ id: 'r' + i, t: Array.from({ length: 1000 }, (_, n) => n + i / 50) });
                await D(w);
                w = d.transaction('s', 'readwrite'); s = w.objectStore('s');
                for (let i = 0; i < 40; i++) s.delete('r' + i);
                const ask = () => { if (go) w.abort(); else { waits = true; s.get(1).onsuccess = ask } };
                s.count().onsuccess = ask;
                end = await D(w); return 0 })
            """
        );
        for (int i = 0; i < 200 && page.Eval("waits") == "false"; i++)
            page.Advance(1);
        page.Do("go = true");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(40);
        for (int i = 0; i < 200 && page.Eval("end") == "undefined"; i++)
        {
            page.Advance(1);
            if (page.ScriptIssues.Any())
                page.Host.AdvancePerCheck = TimeSpan.Zero;
        }

        Assert.Equal(
            """["abort null",45,40003]""",
            Last(
                page,
                """
                (async () => { const s = (await R(indexedDB.open('a'))).transaction('s').objectStore('s');
                    console.log(J([end, await R(s.count()), await R(s.index('tags').count())])) })()
                """
            )
        );
        Assert.Contains(page.View.Report.Items, item => item.Kind == PageIssueKind.Limit);
    }

    [Theory]
    [InlineData("'x'.repeat(1e6) + i, i++")]
    [InlineData("0, ['x'.repeat(1e6) + i++]")]
    public void Records_count_on_the_heap(string record)
    {
        using Scripted.Page page = Open(
            new WebLimits
            {
                Scripts = new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = 24 * 1024 * 1024 },
            }
        );
        page.Do(
            $$"""
            use(({ d }) => { let i = 0; const next = () => {
                const t = d.transaction('k', 'readwrite'); t.objectStore('k').put({{record}}); t.oncomplete = next };
                next() })
            """
        );

        for (int i = 0; i < 400 && page.View.Dom!.Engine.StoppedBy is null; i++)
            page.Advance(1);

        Assert.Equal(ScriptErrorKind.Limit, page.View.Dom!.Engine.StoppedBy?.Kind);
    }

    // A script can keep the object of a store for good, which nobody counts any more.
    [Theory]
    [InlineData("const v = indexedDB.open('a', 4); v.onupgradeneeded = () => v.result.deleteObjectStore('k'); await R(v)")]
    [InlineData("await R(indexedDB.deleteDatabase('a'))")]
    public void A_store_that_is_gone_keeps_no_records(string script)
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            "1",
            Last(
                page,
                $"let kept; use(async ({{ d, t, k }}) => {{ kept = k; k.put(1, 1); await D(t); d.close(); {script}; return 1 }})"
            )
        );
        var kept = (DomObjectStore)page.View.Dom!.Engine.Evaluate("kept").Value.ObjectOrNull!;
        Assert.Equal(0, kept.Records.Count);
    }

    // The names of those that wait are looked up at each step.
    [Fact]
    public void Long_names_that_wait_are_limited()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            "QuotaExceededError: Failed to execute 'open' on 'IDBFactory': Too many databases are asked for at once.",
            page.Eval("T(() => { for (let i = 0; i < 20; i++) indexedDB.open('n'.repeat(1e5) + i) })")
        );
    }

    [Fact]
    public void A_key_that_holds_itself_is_none()
    {
        using Scripted.Page page = Open();

        Assert.Equal("DataError", Last(page, "const a = []; a.push(a, a); use(({ s }) => T(() => s.get(a)).split(':')[0])"));
    }

    // The listeners of several steps run in one task, and the first may be the end of the page.
    [Fact]
    public void A_page_that_was_left_hears_no_more_of_its_databases()
    {
        var log = new List<string>();
        var host = new ManualWebHost();
        WebPage? page = null;
        WebPageOptions options = new()
        {
            TextMeasurer = Darkraise.Tests.Layout.WebUnitLayout.Measurer(),
            ScriptConsole = (level, line) =>
            {
                log.Add(line);
                page!.Dispose();
            },
        };
        using (page = WebPage.Create(options, host))
        {
            _ = page.LoadHtml(
                "<body><script>for (let i = 0; i < 20; i++) indexedDB.open('d' + i).onsuccess = () => console.log('d' + i)</script>",
                AppContext.BaseDirectory
            );
            host.RunUntilIdle();
            page.Update();
            host.RunUntilIdle();
        }
        Assert.Equal("d0", string.Join(",", log));
    }
}
