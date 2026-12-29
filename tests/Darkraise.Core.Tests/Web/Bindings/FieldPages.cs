namespace Darkraise.Tests.Web.Bindings;

// What the pages of the form, field and table tests share: short names, and an answer as JSON.
internal static class FieldPages
{
    internal const string Script = """
        const $ = id => document.getElementById(id), make = (tag, markup = '') => { const e = document.createElement(tag); e.innerHTML = markup; return e; },
        input = (type, value) => { const e = make('input'); e.type = type; if (value !== undefined) e.value = value; return e; },
        texts = list => [...list].map(o => o.text), ids = list => [...list].map(e => e.id);
        const show = f => { try { return JSON.stringify(f()) ?? 'undefined'; } catch (e) { return '!' + e.name + ': ' + e.message; } };
        """;
}
