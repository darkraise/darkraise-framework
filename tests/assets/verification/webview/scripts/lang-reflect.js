// Reflect.
const tell = (f) => { try { console.log(show(f())); } catch (e) { console.log(e.name + ': ' + e.message); } };
const base = { get who() { return this.name; }, set who(v) { this.name = v + '!'; } };
const child = Object.create(base, { name: { value: 'child', writable: true, enumerable: true, configurable: true } });
tell(() => Reflect.get(child, 'who'));
tell(() => Reflect.get(child, 'who', { name: 'other' }));
tell(() => { const to = { name: '' }; return [Reflect.set(child, 'who', 'x', to), to.name, child.name]; });
tell(() => { const to = {}; return [Reflect.set({ a: 1 }, 'a', 2, to), to.a, Reflect.set({}, 'a', 1, 5)]; });
tell(() => [Reflect.set(Object.freeze({ a: 1 }), 'a', 2), Reflect.set([], 'length', 3), Reflect.set(child, 'fresh', 1), child.fresh]);
tell(() => [Reflect.has(child, 'who'), Reflect.has(child, 'nope'), Reflect.has([1], 0), Reflect.has([1], 'length')]);
tell(() => Reflect.ownKeys(Object.assign([7], { b: 1, 5: 2, a: 3, [Symbol('s')]: 4 })).map(String));
tell(() => Reflect.ownKeys(class { static x = 1; static m() {} }));
tell(() => [Reflect.deleteProperty(child, 'fresh'), Reflect.deleteProperty(Object.freeze({ a: 1 }), 'a'), Reflect.deleteProperty({}, 'a')]);
tell(() => [Reflect.defineProperty({}, 'a', { value: 1 }), Reflect.defineProperty(Object.freeze({}), 'a', { value: 1 }), Reflect.defineProperty([], 'length', { value: 2 })]);
tell(() => Reflect.getOwnPropertyDescriptor(child, 'name'));
tell(() => [Reflect.getOwnPropertyDescriptor(child, 'who'), Reflect.getPrototypeOf(child) === base, Reflect.getPrototypeOf(Object.prototype)]);
tell(() => { const o = {}; return [Reflect.isExtensible(o), Reflect.preventExtensions(o), Reflect.isExtensible(o), Reflect.setPrototypeOf(o, base), Reflect.setPrototypeOf(o, Object.prototype)]; });
tell(() => [Reflect.setPrototypeOf({}, null), Reflect.setPrototypeOf(base, child), Reflect.setPrototypeOf(Object.prototype, {})]);
tell(() => [Reflect.apply(Math.max, null, [1, 3, 2]), Reflect.apply(function () { return this.name + arguments.length; }, child, { length: 2 })]);
class A { constructor(x) { this.x = x; this.target = new.target.name; } }
class B extends A { constructor(...a) { super(...a); } hi() { return 'hi'; } }
tell(() => { const made = Reflect.construct(A, [1], B); return [made.x, made.target, made.hi(), made instanceof B]; });
tell(() => { const made = Reflect.construct(B, [2]); return [made.x, made.target]; });
tell(() => Array.isArray(Reflect.construct(Array, [3], A)));
for (const f of [
  () => Reflect.apply(1), () => Reflect.apply({}, null, []), () => Reflect.apply(() => 1), () => Reflect.construct(1), () => Reflect.construct(() => 1, []),
  () => Reflect.construct(Object, 1), () => Reflect.construct(Object, [], 1), () => Reflect.get(1, 'a'), () => Reflect.has('a', 'a'), () => Reflect.setPrototypeOf({}, 1),
  () => Reflect.setPrototypeOf(1, null), () => Reflect.defineProperty({}, 'a', 1), () => Reflect.ownKeys(1), () => Reflect.construct(), () => new Reflect(), () => Reflect.isExtensible(),
]) tell(f);
tell(() => [typeof Reflect, String(Reflect), Object.keys(Reflect).length, Reflect.get.length, Reflect.set.length, Reflect.apply.name, Reflect.construct.length]);
tell(() => Reflect.ownKeys(Reflect).map(String).sort().join());
