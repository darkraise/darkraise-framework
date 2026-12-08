wide: BigMul
field: 51

# Decision, Windows x64

`classification-windows-x64.md` classifies every conditional jump, division and indexed operand of the listings of
all three forms of `Field51`'s wide product, under the JIT and NativeAOT, and none is secret. `secret-rows.tsv` holds
its header line only.

- **Wide form: `BigMul`.** It is the first of `BigMul`, `UInt128`, `Bmi2` with no secret row under either compiler,
  and it is already the project's default, so `RemoteCryptoSpike.csproj` is unchanged. `UInt128` and `Bmi2` have no
  secret row either. What separates them is cost, not safety: `UInt128` keeps calls to `UInt128`'s operators even at
  Tier1, and `Bmi2` is `BigMul` under NativeAOT's default instruction set.
- **Field: 51.** `Field51` has no secret row under the chosen form, so `Ed25519` stays on it. `Field26` has none
  either.
- Under NativeAOT's default instruction set no form is one multiply instruction: each product is a call to
  `Math.BigMul`'s software fallback (four `imul`, no jump). The numbers of `cost-W-AOT.json` beside
  `cost-W-AOT-v3.json` say what that costs.

The Windows results beside this file (`vectors`, `probe`, `cost` and `throughput` for W-JIT, W-AOT and W-AOT-v3)
were taken with this decision in force, from one build of the default form each. `cost` and `throughput` ran pinned
to one core at high priority.
