# Milestone B: measured

Measured on 2027-01-01 with `darklm`, published with NativeAOT and `x86-64-v3`, on the RTX 2060 (driver 595.99.02, Vulkan 1.4.329) and the Ryzen 9 8945HX of the host, which other programs share. The model and the 500 texts are those of [milestone A](milestone-a.md): the owner's int8 file, 4 beams, 300 texts with tags or values and 200 without.

## Speed

Five turns, the processor directly before the card. Texts per second; no text failed.

| Load | Processor, 8 threads | Card, first round | Card, second round | Ratio, first | Ratio, second |
|---|---|---|---|---|---|
| 32 | 25.62 | 95.4 | 109.32 | 3.7 | 4.3 |
| 38 | 25.31 | 108.6 | 111.20 | 4.3 | 4.4 |
| 43 | 23.84 | 110.4 | 112.55 | 4.6 | 4.7 |
| 81 | 23.21 | 112.4 | 113.98 | 4.8 | 4.9 |
| 101 | 21.74 | 111.5 | 114.06 | 5.1 | 5.2 |

**The gate of 3 times holds in every round.** The very first round took 1.8 s of processor time where later ones took 0.4 or less, probably because the driver had no compiled shaders of this program in its cache yet (inference). Loading the model takes 0.35 to 0.41 s on the card.
The processor is slower under load and the card is not, so an idle host would give a lower ratio. Against the best that the processor reached at all, 32.5 texts/s with 512 bits under the JIT compiler, the card's 109 are still 3.4 times as fast.

## Tokens and quality

| `darklm evaluate` | Card | Processor |
|---|---|---|
| All 4,313 rows with tags or values: translated | 4,311 (99.95 %) | 4,311 in milestone A |
| of these in parts | 36 | 35 in milestone A |
| Successes with a changed, missing or moved token | **0** | 0 in milestone A |
| chrF++ of the 500 texts | 55.40 | 55.24 |

## Where the time went, and what changed it

Each row has all changes above it. JIT build, same 500 texts.

| Change | Texts/s on the card |
|---|---|
| As the parts were put together | 48.9 |
| Waiting texts take the places of those that are done, and the largest logits are selected on the card | 62.7 |
| The cache has four times the rows, 65,536 | 72.4 |
| Rows and weights of 8 bits are multiplied as integers | 108.2 |
| The cache has only twice the rows, 32,768 | 106.2 |
| 64 texts at a time instead of 32 | 112 |

- **Steps were mostly empty.** A batch ended with its longest text, so a step had 34 rows on average where 128 fit. Now the search takes waiting texts as soon as a quarter of its places is free, and the work of 500 texts needs 1,088 steps instead of 2,788. The processor gains too: 24.7 to 30.8 texts/s under the JIT compiler.
- **Integers.** 16-bit floats gave about 1.1 TMAC/s at 128 rows. With the card's instruction for four 8-bit products the output product takes 0.50 ms instead of 1.50, the other products of a step 1.4 instead of 2.9. The rows are rounded as the processor's backend does it, so CTranslate2's int8 logits are a reference for the card now, and a text gets the same bits alone and among others. A card without the instruction uses floats as before.
- Keys and values in 16 bits were tried and taken back: unpacking them costs more than the smaller reads save (attention 0.17 ms instead of 0.10), 94 texts/s instead of 108.

## Reading logits back

Measured with the final code, with and without the node `SelectLargest`, for a step of the decoder:

| | All logits | Selected |
|---|---|---|
| Copy to the host's memory, or selection and copy, 128 rows | 0.93 ms | 0.17 ms |
| The same, 256 rows | 1.87 ms | 0.25 ms |
| The host chooses the next tokens | 1.02 ms | 0.04 ms |
| Whole step on average | 5.4 ms | 3.6 ms |
| Texts/s | 79.0 | 111.8 |

So whole rows cost **about a third of a step**, more than the tenth that the design allows, and the node stays. With it the share is about 6 %.

## Longest submission

15.5 ms, for 70 texts of about 400 tokens, which are more than one batch holds; 14.5 ms for the 500 texts. The limit is 200 ms.

## Without a card, and when it is lost

With the driver hidden from the native program, `--gpu` translates on the processor and names the reason, and `--require-gpu` ends with it. A loss is simulated by the fake driver of the tests: what runs gives results with an error, the next text loads the model again, and a second loss within a minute ends the model for good.

## Not measured

Cards of AMD and Intel, Windows, and a card without integer products at full speed.
