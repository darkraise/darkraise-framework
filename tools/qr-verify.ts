// Scannability proof for the QR encoder.
//
// This script decodes the REFERENCE (web) encoder's output — the TypeScript `encodeQr` function
// from darkraise-web-template — NOT the C# QrEncoder output directly. Scannability transfers to
// the C# implementation because the bit-exact known-answer test
// (QrEncoderTests.Encode_MatchesReferenceVectors_BitExact) proves that the C# encoder produces
// matrices that are identical, bit-for-bit, to the web encoder's output for the same inputs.
// Therefore: web output scans correctly (shown here) + C# output == web output (shown by tests)
// ⟹ C# output scans correctly.
import jsQR from "jsqr"
import { encodeQr, type QrEcc } from "../../darkraise-web-template/packages/ui/src/components/qr-code/qrEncoder"

const inputs: { text: string; ecc: QrEcc }[] = [
  { text: "HELLO", ecc: "M" },
  { text: "https://example.com", ecc: "M" },
  { text: "https://example.com", ecc: "H" },
  { text: "X".repeat(100), ecc: "M" },
]

const SCALE = 8
const QUIET = 4
let allOk = true
for (const { text, ecc } of inputs) {
  const m = encodeQr(text, ecc)
  const dim = (m.size + QUIET * 2) * SCALE
  const data = new Uint8ClampedArray(dim * dim * 4).fill(255) // white
  for (let y = 0; y < m.size; y++)
    for (let x = 0; x < m.size; x++)
      if (m.modules[y][x])
        for (let py = 0; py < SCALE; py++)
          for (let px = 0; px < SCALE; px++) {
            const gx = (x + QUIET) * SCALE + px
            const gy = (y + QUIET) * SCALE + py
            const i = (gy * dim + gx) * 4
            data[i] = data[i + 1] = data[i + 2] = 0
          }
  const decoded = jsQR(data, dim, dim)
  const ok = decoded?.data === text
  allOk &&= ok
  console.log(`${ok ? "OK " : "FAIL"} (${ecc}) ${JSON.stringify(text.slice(0, 24))} -> ${JSON.stringify(decoded?.data?.slice(0, 24) ?? null)}`)
}
process.exit(allOk ? 0 : 1)
