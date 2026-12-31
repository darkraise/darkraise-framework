using System.Diagnostics; using System.Runtime.CompilerServices; using System.Runtime.InteropServices; using System.Runtime.Intrinsics; using System.Runtime.Intrinsics.X86;
Console.WriteLine($"load {File.ReadAllText("/proc/loadavg").Trim()}  tiered={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "default"}"); T.Run(); Console.WriteLine($"load {File.ReadAllText("/proc/loadavg").Trim()}");
[StructLayout(LayoutKind.Sequential, Pack = 1)] unsafe struct Q4K { public ushort D, DMin; public fixed byte Scales[12]; public fixed byte Qs[128]; }
[StructLayout(LayoutKind.Sequential, Pack = 1)] unsafe struct Q8K { public float D; public fixed sbyte Qs[256]; public fixed short Sums[16]; }
[StructLayout(LayoutKind.Sequential, Pack = 1)] unsafe struct Packed { public fixed ushort D[16]; public fixed ushort DMin[16]; public fixed byte Scales[128]; public fixed byte Mins[128]; public fixed byte Qs[2048]; }
static unsafe class K
{
    const MethodImplOptions Opt = MethodImplOptions.AggressiveOptimization, In = MethodImplOptions.AggressiveInlining;
    [MethodImpl(In)] static float H(ushort h) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(BitConverter.Int32BitsToSingle((h & 0x7fff) << 13) * 5.192296858534828e33f) | (h & 0x8000) << 16);
    [MethodImpl(In)] static Vector512<float> H16(ushort* p) { var h = Avx512F.ConvertToVector512Int32(Vector256.Load(p)); return ((((h & Vector512.Create(0x7fff)) << 13).AsSingle() * Vector512.Create(5.192296858534828e33f)).AsInt32() | ((h & Vector512.Create(0x8000)) << 16)).AsSingle(); }
    [MethodImpl(In)] static (ulong s, ulong m) Unpack(byte* p) { ulong a = Unsafe.ReadUnaligned<ulong>(p); uint u2 = Unsafe.ReadUnaligned<uint>(p + 8); uint u0 = (uint)a, u1 = (uint)(a >> 32);
        ulong s = (u0 & 0x3f3f3f3f) | (ulong)((u2 & 0x0f0f0f0f) | ((u0 >> 6) & 0x03030303) << 4) << 32; ulong m = (u1 & 0x3f3f3f3f) | (ulong)(((u2 >> 4) & 0x0f0f0f0f) | ((u1 >> 6) & 0x03030303) << 4) << 32; return (s, m); }
    [MethodImpl(Opt)] public static float Dot256(Q4K* x, Q8K* y, int nb)
    {
        var m4 = Vector256.Create((byte)15); var acc = Vector256<float>.Zero; var accM = acc;
        for (int b = 0; b < nb; b++, x++, y++) { (ulong s, ulong m) = Unpack(x->Scales); float d = y->D;
            var mv = Sse2.UnpackLow(Vector128.CreateScalarUnsafe(m).AsByte(), Vector128.CreateScalarUnsafe(m).AsByte());
            accM = Fma.MultiplyAdd(Vector256.Create(d * H(x->DMin)), Avx.ConvertToVector256Single(Avx2.MultiplyAddAdjacent(Avx2.ConvertToVector256Int16(mv), Vector256.Load(y->Sums))), accM);
            var sc = Vector256.Create(Sse41.ConvertToVector128Int16(Vector128.CreateScalarUnsafe(s).AsByte())).AsByte(); var sum = Vector256<int>.Zero; byte* q = x->Qs; sbyte* v = y->Qs;
            for (int j = 0; j < 4; j++, q += 32, v += 64) { var bits = Vector256.Load(q); int o = j * 4; var sl = Avx2.Shuffle(sc, Vector256.Create((short)(o | (o + 1) << 8)).AsByte()).AsInt16(); var sh = Avx2.Shuffle(sc, Vector256.Create((short)(o + 2 | (o + 3) << 8)).AsByte()).AsInt16();
                sum += Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(bits & m4, Vector256.Load(v)), sl) + Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(Avx2.ShiftRightLogical(bits.AsUInt16(), 4).AsByte() & m4, Vector256.Load(v + 32)), sh); }
            acc = Fma.MultiplyAdd(Vector256.Create(d * H(x->D)), Avx.ConvertToVector256Single(sum), acc); }
        return Vector256.Sum(acc - accM);
    }
    [MethodImpl(Opt)] public static float Dot512(Q4K* x, Q8K* y, int nb)
    {
        var m4 = Vector512.Create((byte)15); var acc = Vector512<float>.Zero; var accM = Vector256<float>.Zero;
        for (int b = 0; b < nb; b++, x++, y++) { (ulong s, ulong m) = Unpack(x->Scales); float d = y->D;
            var mv = Sse2.UnpackLow(Vector128.CreateScalarUnsafe(m).AsByte(), Vector128.CreateScalarUnsafe(m).AsByte());
            accM = Fma.MultiplyAdd(Vector256.Create(d * H(x->DMin)), Avx.ConvertToVector256Single(Avx2.MultiplyAddAdjacent(Avx2.ConvertToVector256Int16(mv), Vector256.Load(y->Sums))), accM);
            var sum = Vector512<int>.Zero; byte* q = x->Qs; sbyte* v = y->Qs;
            for (int j = 0; j < 4; j++, q += 32, v += 64, s >>= 16) { var bits = Vector256.Load(q); var w = Vector512.Create(bits, Avx2.ShiftRightLogical(bits.AsUInt16(), 4).AsByte()) & m4;
                sum += Avx512BW.MultiplyAddAdjacent(Avx512BW.MultiplyAddAdjacent(w, Vector512.Load(v)), Vector512.Create(Vector256.Create((short)(s & 255)), Vector256.Create((short)(s >> 8 & 255)))); }
            acc = Avx512F.FusedMultiplyAdd(Vector512.Create(d * H(x->D)), Avx512F.ConvertToVector512Single(sum), acc); }
        return Vector512.Sum(acc) - Vector256.Sum(accM);
    }
    public static void Pack(Q4K* rows, int stride, int nb, Packed* dst)
    { byte* v = stackalloc byte[256]; for (int b = 0; b < nb; b++) { Packed* o = dst + b; for (int r = 0; r < 16; r++) { Q4K* s = rows + r * stride + b; o->D[r] = s->D; o->DMin[r] = s->DMin; (ulong sc, ulong mn) = Unpack(s->Scales); for (int j = 0; j < 8; j++) { o->Scales[j * 16 + r] = (byte)(sc >> 8 * j); o->Mins[j * 16 + r] = (byte)(mn >> 8 * j); }
        for (int i = 0; i < 256; i++) { byte q = s->Qs[(i / 64) * 32 + i % 32]; v[i] = (byte)((i & 32) == 0 ? q & 15 : q >> 4); } for (int g = 0; g < 64; g += 2) for (int k = 0; k < 4; k++) o->Qs[(g / 2) * 64 + r * 4 + k] = (byte)(v[g * 4 + k] | v[g * 4 + 4 + k] << 4); } } }
    // each row's 6-bit scale as the int32 lane (s | s << 16), i.e. a pair of equal int16
    [MethodImpl(In)] static Vector512<short> Pair(byte* p) { var w = Avx512F.ConvertToVector512Int32(Vector128.Load(p)); return (w | (w << 16)).AsInt16(); }
    [MethodImpl(In)] static Vector512<sbyte> B4(sbyte* p) => Vector512.Create(*(int*)p).AsSByte();
    [MethodImpl(Opt)] public static void Mv(Packed* x, Q8K* y, int nb, float* dst)
    {
        var m4 = Vector512.Create((byte)15); Vector512<float> f = default;
        for (int b = 0; b < nb; b++, x++, y++) { byte* w = x->Qs; sbyte* q = y->Qs; Vector512<int> i0 = default, n0 = default;
            for (int j = 0; j < 8; j++) { Vector512<short> s = default;
                for (int g = 0; g < 4; g++, w += 64, q += 8) { var bits = Vector512.Load(w); s += Avx512BW.MultiplyAddAdjacent(bits & m4, B4(q)) + Avx512BW.MultiplyAddAdjacent(Avx512BW.ShiftRightLogical(bits.AsUInt16(), 4).AsByte() & m4, B4(q + 4)); }
                i0 += Avx512BW.MultiplyAddAdjacent(s, Pair(x->Scales + j * 16)); n0 += Avx512BW.MultiplyAddAdjacent(Pair(x->Mins + j * 16), Vector512.Create(*(int*)(y->Sums + 2 * j)).AsInt16()); }
            f += (H16(x->D) * Avx512F.ConvertToVector512Single(i0) - H16(x->DMin) * Avx512F.ConvertToVector512Single(n0)) * y->D; }
        f.Store(dst);
    }
    [MethodImpl(Opt)] public static void Mm(Packed* x, Q8K* y, int ys, int nb, float* dst, int ds)
    {
        var m4 = Vector512.Create((byte)15); Vector512<float> f0 = default, f1 = default, f2 = default, f3 = default;
        for (int b = 0; b < nb; b++, x++) { Q8K* y0 = y + b, y1 = y0 + ys, y2 = y1 + ys, y3 = y2 + ys; byte* w = x->Qs; sbyte* q0 = y0->Qs, q1 = y1->Qs, q2 = y2->Qs, q3 = y3->Qs; Vector512<int> i0 = default, i1 = default, i2 = default, i3 = default, n0 = default, n1 = default, n2 = default, n3 = default;
            for (int j = 0; j < 8; j++) { Vector512<short> s0 = default, s1 = default, s2 = default, s3 = default;
                for (int g = 0; g < 4; g++, w += 64, q0 += 8, q1 += 8, q2 += 8, q3 += 8) { var bits = Vector512.Load(w); var lo = bits & m4; var hi = Avx512BW.ShiftRightLogical(bits.AsUInt16(), 4).AsByte() & m4;
                    s0 += Avx512BW.MultiplyAddAdjacent(lo, B4(q0)) + Avx512BW.MultiplyAddAdjacent(hi, B4(q0 + 4)); s1 += Avx512BW.MultiplyAddAdjacent(lo, B4(q1)) + Avx512BW.MultiplyAddAdjacent(hi, B4(q1 + 4));
                    s2 += Avx512BW.MultiplyAddAdjacent(lo, B4(q2)) + Avx512BW.MultiplyAddAdjacent(hi, B4(q2 + 4)); s3 += Avx512BW.MultiplyAddAdjacent(lo, B4(q3)) + Avx512BW.MultiplyAddAdjacent(hi, B4(q3 + 4)); }
                var sc = Pair(x->Scales + j * 16); var mn = Pair(x->Mins + j * 16); i0 += Avx512BW.MultiplyAddAdjacent(s0, sc); i1 += Avx512BW.MultiplyAddAdjacent(s1, sc); i2 += Avx512BW.MultiplyAddAdjacent(s2, sc); i3 += Avx512BW.MultiplyAddAdjacent(s3, sc);
                n0 += Avx512BW.MultiplyAddAdjacent(mn, Vector512.Create(*(int*)(y0->Sums + 2 * j)).AsInt16()); n1 += Avx512BW.MultiplyAddAdjacent(mn, Vector512.Create(*(int*)(y1->Sums + 2 * j)).AsInt16()); n2 += Avx512BW.MultiplyAddAdjacent(mn, Vector512.Create(*(int*)(y2->Sums + 2 * j)).AsInt16()); n3 += Avx512BW.MultiplyAddAdjacent(mn, Vector512.Create(*(int*)(y3->Sums + 2 * j)).AsInt16()); }
            var d = H16(x->D); var dm = H16(x->DMin); f0 += (d * Avx512F.ConvertToVector512Single(i0) - dm * Avx512F.ConvertToVector512Single(n0)) * y0->D; f1 += (d * Avx512F.ConvertToVector512Single(i1) - dm * Avx512F.ConvertToVector512Single(n1)) * y1->D; f2 += (d * Avx512F.ConvertToVector512Single(i2) - dm * Avx512F.ConvertToVector512Single(n2)) * y2->D; f3 += (d * Avx512F.ConvertToVector512Single(i3) - dm * Avx512F.ConvertToVector512Single(n3)) * y3->D; }
        f0.Store(dst); f1.Store(dst + ds); f2.Store(dst + 2 * ds); f3.Store(dst + 3 * ds);
    }
    public static void Quantize(float* x, Q8K* y, int nb) { for (int b = 0; b < nb; b++, x += 256) { float m = 0; for (int i = 0; i < 256; i++) m = MathF.Max(m, MathF.Abs(x[i])); y[b].D = m / 127; for (int j = 0; j < 16; j++) { int s = 0; for (int i = j * 16; i < j * 16 + 16; i++) s += y[b].Qs[i] = (sbyte)MathF.Round(x[i] * 127 / m); y[b].Sums[j] = (short)s; } } }
}
/// Chunk-claiming pool. The epoch sits in the high half of the ticket, so a late worker can never claim a chunk of another job; a descheduled worker that holds no chunk delays nobody.
sealed class Pool : IDisposable
{
    readonly Thread[] workers; readonly object gate = new(); long ticket; int remaining, sleepers; Action<int>? body; volatile bool stop; readonly long spinTicks = Stopwatch.Frequency / 1000000 * 50;
    public Pool(int threads) { workers = new Thread[threads - 1]; for (int i = 0; i < workers.Length; i++) { workers[i] = new Thread(Work) { IsBackground = true }; workers[i].Start(); } }
    public void Run(int chunks, Action<int> work) { body = work; remaining = chunks; long epoch = (Volatile.Read(ref ticket) >> 32) + 1; Interlocked.Exchange(ref ticket, epoch << 32 | (uint)chunks); if (Volatile.Read(ref sleepers) > 0) lock (gate) Monitor.PulseAll(gate); Drain(); while (Volatile.Read(ref remaining) != 0) Thread.SpinWait(4); }
    void Drain() { while (true) { long t = Volatile.Read(ref ticket); int left = (int)(t & uint.MaxValue); if (left == 0) return; if (Interlocked.CompareExchange(ref ticket, t - 1, t) != t) continue; body!(left - 1); Interlocked.Decrement(ref remaining); } }
    void Work() { long idle = Stopwatch.GetTimestamp(); while (!stop) { if ((int)(Volatile.Read(ref ticket) & uint.MaxValue) != 0) { Drain(); idle = Stopwatch.GetTimestamp(); } else if (Stopwatch.GetTimestamp() - idle < spinTicks) Thread.SpinWait(8); else { lock (gate) { Interlocked.Increment(ref sleepers); while ((int)(Volatile.Read(ref ticket) & uint.MaxValue) == 0 && !stop) Monitor.Wait(gate); Interlocked.Decrement(ref sleepers); } idle = Stopwatch.GetTimestamp(); } } }
    public void Dispose() { stop = true; lock (gate) Monitor.PulseAll(gate); foreach (var w in workers) w.Join(); }
}
static unsafe class T
{
    static X* A<X>(long n) where X : unmanaged => (X*)NativeMemory.AlignedAlloc((nuint)(n * sizeof(X)), 64);
    static double Best(int reps, Action a) { double b = double.MaxValue; for (int i = 0; i < reps; i++) { long t = Stopwatch.GetTimestamp(); a(); b = Math.Min(b, Stopwatch.GetElapsedTime(t).TotalSeconds); } return b; }
    public static void Run()
    {
        const int nb = 8, rows = 6144, cols = 128; var r = new Random(1); var w = A<Q4K>(rows * nb); r.NextBytes(new Span<byte>(w, rows * nb * sizeof(Q4K))); for (int i = 0; i < rows * nb; i++) { w[i].D = BitConverter.HalfToUInt16Bits((Half)0.01f); w[i].DMin = BitConverter.HalfToUInt16Bits((Half)0.02f); }
        var x = A<float>(cols * nb * 256); for (int i = 0; i < cols * nb * 256; i++) x[i] = (float)(r.NextDouble() * 2 - 1); var q = A<Q8K>(cols * nb); for (int c = 0; c < cols; c++) K.Quantize(x + c * nb * 256, q + c * nb, nb);
        var p = A<Packed>(rows / 16 * nb); double pk = Best(3, () => { for (int i = 0; i < rows / 16; i++) K.Pack(w + i * 16 * nb, nb, nb, p + i * nb); }); Console.WriteLine($"packed block {sizeof(Packed)} B for 16 x {sizeof(Q4K)} = {16 * sizeof(Q4K)} B; scalar pack {rows * nb * sizeof(Q4K) / pk / 1e9:F2} GB/s");
        var o = A<float>(rows * cols); var e = A<float>(rows * cols); for (int c = 0; c < 4; c++) for (int i = 0; i < 64; i++) e[c * rows + i] = K.Dot256(w + i * nb, q + c * nb, nb);
        void Rep(string n, double macs, Action a) { double t = Best(3000, a), err = 0; for (int c = 0; c < 4; c++) for (int i = 0; i < 64; i++) err = Math.Max(err, Math.Abs(o[c * rows + i] - e[c * rows + i]) / (1 + Math.Abs(e[c * rows + i]))); Console.WriteLine($"{n,-30} {macs / t / 1e9,7:F1} GMAC/s  maxrel {err:E1}"); }
        double mac = 64.0 * 4 * nb * 256; Rep("Q4_K row dot AVX2", mac, () => { for (int c = 0; c < 4; c++) for (int i = 0; i < 64; i++) o[c * rows + i] = K.Dot256(w + i * nb, q + c * nb, nb); }); Rep("Q4_K row dot AVX-512BW", mac, () => { for (int c = 0; c < 4; c++) for (int i = 0; i < 64; i++) o[c * rows + i] = K.Dot512(w + i * nb, q + c * nb, nb); });
        Rep("packed 16 rows x 1", mac, () => { for (int c = 0; c < 4; c++) for (int i = 0; i < 4; i++) K.Mv(p + i * nb, q + c * nb, nb, o + c * rows + i * 16); }); Rep("packed 16 rows x 4", mac, () => { for (int i = 0; i < 4; i++) K.Mm(p + i * nb, q, nb, nb, o + i * 16, rows); });
        foreach (int t in new[] { 1, 2, 4, 6, 8, 10, 12 }) { using var pool = new Pool(t); int u = rows / 16; double m = Best(40, () => pool.Run(u / 8, k => { for (int i = k * 8; i < k * 8 + 8; i++) for (int c = 0; c < cols; c += 4) K.Mm(p + i * nb, q + c * nb, nb, nb, o + c * rows + i * 16, rows); }));
            var lat = new double[5000]; for (int i = 0; i < 5000; i++) { long s = Stopwatch.GetTimestamp(); pool.Run(t, static _ => { }); lat[i] = Stopwatch.GetElapsedTime(s).TotalMicroseconds; } Array.Sort(lat); Console.WriteLine($"prefill 6144x2048x128, {t,2} threads: {(double)rows * nb * 256 * cols / m / 1e9:F0} GMAC/s; empty job p50 {lat[2500]:F1} p99 {lat[4950]:F1} us"); }
        long brows = (900L << 20) / sizeof(Q4K) / nb / 16 * 16; var bw = A<Q4K>(brows * nb); for (long i = 0; i < brows * nb; i++) bw[i] = w[i % (rows * nb)]; var bp = A<Packed>(brows / 16 * nb); for (long i = 0; i < brows / 16 * nb; i++) bp[i] = p[i % (rows / 16 * nb)]; var bo = A<float>(brows);
        foreach (int t in new[] { 1, 2, 4, 6, 8, 12 }) { using var pool = new Pool(t); int n = 512; long u = brows / 16; double a = Best(6, () => pool.Run(n, k => { for (long i = brows * k / n; i < brows * (k + 1) / n; i++) bo[i] = K.Dot512(bw + i * nb, q, nb); })), g = Best(6, () => pool.Run(n, k => { for (long i = u * k / n; i < u * (k + 1) / n; i++) K.Mv(bp + i * nb, q, nb, bo + i * 16); }));
            double gb = brows * nb * sizeof(Q4K) / 1e9; Console.WriteLine($"matvec over {gb:F2} GB, {t,2} threads: row dot {gb / a:F1} GB/s, packed {gb / g:F1} GB/s (= {1 / g:F0} passes/s)"); }
    }
}
