// Tagged templates.
const parts = (strings, ...values) => JSON.stringify([strings, strings.raw, values]);
console.log(parts`plain`, parts``, parts`${1}`, parts`a${1}b${2}`);
console.log(parts`line\n\u0041\
next`, parts`\t${'x'}\${}\``);
console.log(parts`bad \u{ and \x4 then ${1} \01 \8 fine \\ ${2}\unicode`);
console.log(String.raw`C:\new\table ${1 + 1}\``, String.raw`\u{zz}`, String.raw`multi
line`);
console.log(JSON.stringify(((s) => [s[0], s.raw[0]])`\xg`), ((s) => s[0])`\u{110000}` === undefined);

// One frozen array per place, the same each time it runs.
const identity = (strings) => strings;
const at = () => identity`same${0}`;
console.log(at() === at(), at() === identity`same${0}`, Object.isFrozen(at()), Object.isFrozen(at().raw), Array.isArray(at()));
console.log(JSON.stringify(Object.getOwnPropertyDescriptor(at(), 'raw')), Object.keys(at()).join(), at().length);
const cache = new WeakMap();
const html = (strings, ...values) => {
  cache.set(strings, (cache.get(strings) ?? 0) + 1);
  return strings.reduce((text, part, i) => text + part + (i < values.length ? String(values[i]).replaceAll('<', '&lt;') : ''), '') + '#' + cache.get(strings);
};
for (const name of ['a<b', 'c']) console.log(html`<p class="${'x'}">${name}</p>`);

// The receiver, chains of tags, and what the tag may be.
const object = {
  name: 'object',
  tag(strings, ...values) { return `${this.name}:${strings.join('|')}:${values.join()}`; },
  make() { return (strings) => (more) => `${strings[0]}+${more[0]}`; },
};
console.log(object.tag`a${1}b`, object['tag']`c`, object.make()`first``second`);
class Tagger { #prefix = '>'; #tag(strings) { return this.#prefix + strings[0]; } run() { return this.#tag`private`; } static of = String.raw`\field`; }
console.log(new Tagger().run(), Tagger.of);
function Made(strings) { this.text = strings?.[0]; }
const pick = () => Made;
console.log(new pick`x`('given')?.text, new (pick`x`)().text);
console.log((() => (s) => s.raw[0])()`\arrow`, (function (s) { return s.length + arguments.length; })`${1}${2}${3}`);
try { ({}).missing`x`; } catch (e) { console.log(e.name); }
try { (5)`x`; } catch (e) { console.log(e.name); }
const order = [];
const note = (x) => { order.push(x); return x; };
(note('tag'), (...a) => order.push('call'))`${note('one')}${note('two')}`;
console.log(order.join());
console.log(parts`${parts`in${1}ner`}`, `untagged ${String.raw`\n`} inside`);
const many = 'v'.repeat(70).split('');
console.log(String.raw({ raw: many }, ...many.map((_, i) => i)).length, typeof async`x`);
function async(strings) { return strings[0]; }
