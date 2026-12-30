// Class fields, private names and static blocks.
const print = (...values) => console.log(...values.map((v) => (typeof v === 'string' ? v : JSON.stringify(v) ?? String(v))));
const caught = (f) => { try { return f(); } catch (e) { return `${e.name}: ${e.message}`; } };

class Counter {
  count = 0;
  step = 2;
  'quoted name' = 'q';
  7 = 'seven';
  empty;
  total = this.count + this.step;
  increment = () => { this.count += this.step; return this.count; };
}
const counter = new Counter();
const { increment } = counter;
increment(); increment();
print(counter.count, counter.total, Object.keys(counter), 'empty' in counter, counter.empty);
print(new Counter().increment !== counter.increment, Object.keys(Counter.prototype));

// Order: a base class's fields, its constructor, then the derived class's fields, then the rest of its constructor.
const order = [];
const mark = (name) => { order.push(name); return name; };
class Base { a = mark('Base.a'); constructor(p = mark('parameter')) { mark('Base()'); this.show?.(); } }
class Derived extends Base {
  b = mark('Derived.b');
  constructor() { mark('before'); super(); mark('after'); }
  show() { mark('show ' + this.b); }
}
new Derived();
print(order.splice(0).join());
class Implicit extends Base { c = mark('Implicit.c ' + this.a); }
new Implicit();
print(order.splice(0).join());
class ByArrow extends Base { d = mark('d'); constructor() { const init = () => super(); init(); mark(typeof this.d); } }
new ByArrow();
print(order.splice(0).join());

// Computed keys are evaluated once, with the class; values with each instance.
let n = 0;
class Computed {
  [mark('k' + n++)] = mark('value ' + n);
  static [mark('s' + n++)] = mark('static ' + n);
  [mark('m' + n++)]() {}
  [Symbol.toStringTag] = 'Tagged';
}
print(order.splice(0).join());
print(new Computed(), String(new Computed()), Computed.s1);
print(order.splice(0).join());

// Names of anonymous functions.
const symbol = Symbol('sym');
class Names {
  f = function () {};
  g = () => {};
  h = class {};
  ['computed'] = () => {};
  [symbol] = () => {};
  #p = () => {};
  named = function own() {};
  static s = () => {};
  static inner = class { static name = 'mine'; };
  static ['late'] = class { static name = 'mine too'; };
  p() { return this.#p.name; }
}
const names = new Names();
print(names.f.name, names.g.name, names.h.name, names.computed.name, names[symbol].name, names.p(), names.named.name, Names.s.name, Names.inner.name, Names.late.name);

// A field is defined, not assigned.
class Setter { set x(v) { print('setter ran'); } get x() { return 'getter'; } }
class Own extends Setter { x = 1; }
print(new Own().x, Object.getOwnPropertyDescriptor(new Own(), 'x'));
class Same { a = 1; a = this.a + 1; }
print(new Same().a);

// Static fields and blocks run in order, `this` being the class.
class Statics {
  static first = 1;
  static second = this.first + 1;
  static { this.third = this.first + this.second; var local = 5; this.local = local; }
  static name = 'Renamed';
  static self = Statics;
  static { let local = 6; Statics.local += local; }
  static make = () => new this();
  static get = 'word'; static set = 1; static async = 2; static static = 3;
  static
  newline = 4
}
print(Statics.second, Statics.third, Statics.name, Statics.self === Statics, Statics.local, Statics.make() instanceof Statics);
print(Statics.get, Statics.set, Statics.async, Statics.static, Statics.newline, typeof local);
class Words { get; set; static; async; 'use strict'; get = 5; constructor() { this.keys = Object.keys(this).join(); } }
print(new Words().keys, new Words().get);

// Private fields, methods and accessors.
class Account {
  #balance = 0;
  #log = [];
  static #count = 0;
  static created() { return Account.#count; }
  constructor(start) { this.#balance = start; Account.#count++; }
  #record(kind, amount) { this.#log.push(`${kind}:${amount}`); return this; }
  get #text() { return `${this.#balance} EUR`; }
  set #text(value) { this.#balance = parseFloat(value); }
  deposit(amount) { this.#balance += amount; return this.#record('in', amount); }
  bump() { return [this.#balance++, ++this.#balance, this.#balance--, this.#balance **= 2, this.#log?.length]; }
  parse(text) { this.#text = text; return this.#text; }
  history() { return this.#log.join(); }
  logical() { this.#balance = null; this.#balance ??= 4; this.#balance ||= 5; this.#balance &&= 6; return this.#balance; }
  pattern() { [this.#balance, ...this.#log] = [1, 2, 3]; ({ a: this.#balance = 9 } = {}); return [this.#balance, this.#log]; }
  static is(value) { return #balance in value; }
  static has(value) { return #record in value && #text in value; }
  same(other) { return this.#balance === other?.#balance; }
  static read(value) { return value.#balance; }
  static write(value) { value.#balance = 1; }
  static call(value) { return value.#record('x', 1); }
  static text(value) { return value.#text; }
  overwrite() { this.#record = 1; }
}
const account = new Account(10);
print(account.deposit(5).deposit(1).history(), account.bump(), account.parse('12.5'), account.logical(), account.pattern());
print(Object.keys(account), JSON.stringify(account), Account.created(), Reflect_ownKeys(account));
function Reflect_ownKeys(o) { return Object.getOwnPropertyNames(o).length + Object.getOwnPropertySymbols(o).length; }
print(Account.is(account), Account.is({}), Account.has(account), Account.has({}), account.same(new Account(9)), account.same(null));
print(caught(() => Account.read({})), caught(() => Account.write({})), caught(() => Account.call({})), caught(() => Account.text({})));
print(caught(() => account.overwrite()), caught(() => Account.is(1)), caught(() => Account.read(null)), caught(() => Account.write(undefined)));
Object.freeze(account);
print(account.deposit(1).history(), Object.isFrozen(account));

// Each evaluation of a class has names of its own.
const make = () => class { #x = 1; static has(o) { return #x in o; } };
const One = make(), Two = make();
print(One.has(new One()), One.has(new Two()));
class Outer {
  #v = 'outer';
  static Inner = class { #w = 'inner'; both(o) { return o.#v + this.#w; } };
  shadow() { return new (class { #v = 'shadow'; read(o) { return caught(() => o.#v) + this.#v; } })().read(this); }
}
print(new Outer.Inner().both(new Outer()), new Outer().shadow());

// A constructor's returned object gets the fields.
class Stamp { constructor(o) { return o; } }
class Stamper extends Stamp { #mark = 1; plain = 2; #m() {} static marked(o) { return #mark in o && #m in o; } }
const stamped = {};
new Stamper(stamped);
print(Stamper.marked(stamped), stamped, caught(() => new Stamper(stamped)));
print(caught(() => { class F extends Stamp { x = 1; } new F(Object.freeze({})); }), caught(() => { class F extends Stamp { x = 1; } new F(Object.freeze({ x: 0 })); }));
class GetOnly { get #a() { return 1; } set #b(v) {} static #c() {} t(k) { if (k) this.#a = 1; else return this.#b; } static u(o) { o.#c(); } }
print(caught(() => new GetOnly().t(1)), caught(() => new GetOnly().t(0)), caught(() => GetOnly.u({})));

// super, new.target and arrows in fields.
class Parent { hello() { return 'hello'; } static hi() { return 'hi'; } }
class Child extends Parent {
  greeting = super.hello() + '!';
  target = String(new.target);
  lazy = () => super.hello();
  static greeting = super.hi();
  static { this.block = (() => super.hi() + ' block')(); }
  #secret() { return super.hello() + ' secret'; }
  reveal() { return this.#secret(); }
}
const child = new Child();
print(child.greeting, child.target, child.lazy(), Child.greeting, Child.block, child.reveal());

// Built-in bases, async methods, errors on the way.
class List extends Array { label = 'list'; #size = () => this.length; size() { return this.#size(); } }
const list = List.from([1, 2, 3]);
print(list.label, list.size(), list.map((x) => x * 2).size(), Object.keys(list));
class Failing { ok = 1; bad = missing; }
print(caught(() => new Failing()), caught(() => { class A { static x = A.y.z; } }), caught(() => { class A { static [null] = 1; static 'proto' = 2; } return A.null + A.proto; }));
class Service {
  #data = null;
  async load() { this.#data ??= await Promise.resolve('data'); return this.#data; }
  async #hidden() { return await this.load() + ' hidden'; }
  run() { return this.#hidden(); }
}
new Service().run().then((text) => print(text));
const local2 = [];
for (const i of [1, 2]) { class Loop { v = i; #p = i * 10; sum() { return this.v + this.#p; } } local2.push(new Loop()); }
print(local2.map((o) => o.sum()));
print(class { a = 1; #b; static { } }.toString());
// A class named by a computed key has the name before its static members run.
print({ ['k' + 1]: class { static seen = this.name; } }.k1.seen, { ['k']: class { static ['name'] = 5; } }.k.name);
class Keyed { ['f' + 1] = class { static seen = this.name; }; static [Symbol('s')] = class {}; ['g'] = class { static name = 'own'; }; ['h'] = () => {}; }
print(new Keyed().f1.seen, Keyed[Object.getOwnPropertySymbols(Keyed)[0]].name, new Keyed().g.name, new Keyed().h.name);
