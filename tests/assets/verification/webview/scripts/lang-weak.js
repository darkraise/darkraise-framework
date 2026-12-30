// WeakSet, WeakRef and FinalizationRegistry.
const tell = (f) => { try { console.log(show(f())); } catch (e) { console.log(e.name + ': ' + e.message); } };
const a = {}, b = () => 1, s = Symbol('s');
const set = new WeakSet([a, b, a]);
tell(() => [set.has(a), set.has(b), set.has({}), set.has(1), set.delete(a), set.delete(a), set.has(a), set.delete('x'), set.add(s) === set, set.has(s)]);
class Tagged extends WeakSet { add(x) { console.log('add', typeof x); return super.add(x); } }
tell(() => new Tagged([a, b]).has(b));
tell(() => [String(set), WeakSet.length, WeakSet.prototype.add.length, set.size, Reflect.ownKeys(WeakSet.prototype).map(String).sort().join()]);
const ref = new WeakRef(a);
tell(() => [ref.deref() === a, new WeakRef(s).deref() === s, String(ref), WeakRef.length, ref instanceof WeakRef]);
const registry = new FinalizationRegistry(() => console.log('never'));
tell(() => [registry.register(a, 1), registry.unregister(a), registry.register(a, 1, b), registry.unregister(b), registry.unregister(b), String(registry), FinalizationRegistry.length, registry.register.length]);
for (const f of [
  () => WeakSet(), () => new WeakSet([1]), () => new WeakSet().add(Symbol.for('x')), () => WeakSet.prototype.has.call(new WeakMap(), {}), () => new WeakSet(5), () => WeakRef({}),
  () => new WeakRef(1), () => new WeakRef(Symbol.for('a')), () => WeakRef.prototype.deref.call({}), () => FinalizationRegistry(b), () => new FinalizationRegistry(1),
  () => registry.register(1), () => registry.register(a, a), () => registry.register(a, 1, 1), () => registry.unregister(1), () => registry.register.call({}, a),
]) tell(f);
