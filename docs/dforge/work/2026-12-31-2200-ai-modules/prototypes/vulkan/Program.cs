using System.Diagnostics; using System.Reflection; using System.Runtime.InteropServices; using System.Text;
unsafe
{
    using var gpu = new Gpu(args.Contains("--cpu")); var rnd = new Random(1); int rows = args.Contains("--small") ? 512 : 6144, blocks = 8, layers = args.Contains("--small") ? 2 : 32; long words = (long)rows * blocks * 36 * layers;
    uint Arg(string n, uint d) { int i = Array.IndexOf(args, n); return i < 0 ? d : uint.Parse(args[i + 1]); } uint G = Arg("--group", 128), R = Arg("--rows", 4), SG = Arg("--subgroup", 0);
    var w = gpu.Buffer(words * 4, false); var x = gpu.Buffer(blocks * 256 * 4, false); var y = gpu.Buffer((long)rows * layers * 4, false); var stage = gpu.Buffer(Math.Max(words * 4, 1 << 20), true); var back = gpu.Buffer((long)rows * layers * 4, true);
    var ws = new Span<uint>(stage.Map, (int)words); rnd.NextBytes(MemoryMarshal.AsBytes(ws)); ushort d = BitConverter.HalfToUInt16Bits((Half)0.01f), dm = BitConverter.HalfToUInt16Bits((Half)0.02f); for (int i = 0; i < words; i += 36) ws[i] = (uint)(d | dm << 16);
    var refW = ws[..(rows * blocks * 36)].ToArray(); double up = gpu.Submit(c => gpu.Copy(c, stage, w, words * 4)); Console.WriteLine($"upload {words * 4 / 1e6:F0} MB staging -> device local: {words * 4 / up / 1e9:F1} GB/s");
    var xs = new float[blocks * 256]; for (int i = 0; i < xs.Length; i++) xs[i] = (float)(rnd.NextDouble() * 2 - 1); xs.CopyTo(new Span<float>(stage.Map, xs.Length)); gpu.Submit(c => gpu.Copy(c, stage, x, xs.Length * 4));
    var sw = Stopwatch.StartNew(); var pipe = gpu.Pipeline("matvec_q4k", 32, [G, R], SG); Console.WriteLine($"pipeline created in {sw.Elapsed.TotalMilliseconds:F1} ms");
    var cmd = gpu.Record(c => { for (int l = 0; l < layers; l++) { gpu.Dispatch(c, pipe, new Push { W = w.Address + (ulong)((long)l * rows * blocks * 144), X = x.Address, Y = y.Address + (ulong)(l * rows * 4), Rows = (uint)rows, Blocks = (uint)blocks }, ((uint)rows + R - 1) / R); gpu.Barrier(c); } });
    double best = 9, wall = 9; for (int i = 0; i < 30; i++) { long t = Stopwatch.GetTimestamp(); best = Math.Min(best, gpu.Run(cmd)); wall = Math.Min(wall, Stopwatch.GetElapsedTime(t).TotalSeconds); }
    Console.WriteLine($"Q4_K matvec {rows}x{blocks * 256}, {layers} dispatches with barriers: {best / layers * 1e6:F1} us each on the GPU clock, {words * 4 / best / 1e9:F0} GB/s of weights, {(double)rows * blocks * 256 * layers / best / 1e9:F0} GMAC/s; wall {wall * 1e6:F0} us (re-submitted recorded command buffer)");
    var empty = gpu.Record(c => { }); double lat = 9; for (int i = 0; i < 300; i++) { long t = Stopwatch.GetTimestamp(); gpu.Run(empty); lat = Math.Min(lat, Stopwatch.GetElapsedTime(t).TotalSeconds); } Console.WriteLine($"empty submit + timeline wait: {lat * 1e6:F0} us");
    gpu.Submit(c => gpu.Copy(c, y, back, (long)rows * layers * 4)); var got = new Span<float>(back.Map, rows); double err = 0; for (int r = 0; r < rows; r++) { float e = Ref(refW.AsSpan(r * blocks * 36, blocks * 36), xs); err = Math.Max(err, Math.Abs(e - got[r]) / (1 + Math.Abs(e))); } Console.WriteLine($"max relative error against C#: {err:E1} {(err < 1e-3 ? "OK" : "WRONG")}"); return err < 1e-3 ? 0 : 1;
    static float Ref(Span<uint> w, float[] x) { double acc = 0; for (int b = 0; b * 36 < w.Length; b++) { var q = MemoryMarshal.AsBytes(w.Slice(b * 36, 36)); double d = (double)MemoryMarshal.Read<Half>(q), m = (double)MemoryMarshal.Read<Half>(q[2..]); var s = q.Slice(4, 12); for (int i = 0; i < 256; i++) { int j = i / 32; int sc = j < 4 ? s[j] & 63 : (s[j + 4] & 15) | s[j - 4] >> 6 << 4, mn = j < 4 ? s[j + 4] & 63 : s[j + 4] >> 4 | s[j] >> 6 << 4; int v = q[16 + i / 64 * 32 + i % 32]; v = (j & 1) == 0 ? v & 15 : v >> 4; acc += (d * sc * v - m * mn) * x[b * 256 + i]; } } return (float)acc; }
}
[StructLayout(LayoutKind.Sequential)] struct Push { public ulong W, X, Y; public uint Rows, Blocks; }
unsafe struct Buf { public ulong Handle, Memory, Address; public long Size; public void* Map; }

/// Smallest usable Vulkan 1.3 compute device: one queue, one timeline semaphore, buffer device addresses, push constants, no descriptor set.
sealed unsafe class Gpu : IDisposable
{
    readonly nint lib, instance, phys, device, queue; readonly ulong pool, timeline, queries; ulong tick; readonly uint family; readonly float period; readonly uint[] typeFlags = new uint[32]; readonly uint typeCount; readonly delegate* unmanaged<nint, byte*, void*> gipa, gdpa;
    void* I(string n) { fixed (byte* p = Encoding.UTF8.GetBytes(n + "\0")) return gipa(instance, p); }
    void* D(string n) { fixed (byte* p = Encoding.UTF8.GetBytes(n + "\0")) { void* f = gdpa(device, p); return f != null ? f : throw new MissingMethodException(n); } }
    static void Check(int r, string what) { if (r < 0) throw new InvalidOperationException($"{what}: VkResult {r}{(r == -4 ? " (device lost)" : "")}"); }
    static readonly string[] Names = OperatingSystem.IsWindows() ? ["vulkan-1.dll"] : OperatingSystem.IsMacOS() ? ["libvulkan.1.dylib", "/usr/local/lib/libvulkan.1.dylib", "libMoltenVK.dylib"] : ["libvulkan.so.1"];
    public Gpu(bool wantCpu)
    {
        foreach (string n in Names) if (NativeLibrary.TryLoad(n, out lib)) break; if (lib == 0) throw new DllNotFoundException("no Vulkan loader");
        gipa = (delegate* unmanaged<nint, byte*, void*>)NativeLibrary.GetExport(lib, "vkGetInstanceProcAddr");
        uint ver = 0; ((delegate* unmanaged<uint*, int>)I("vkEnumerateInstanceVersion"))(&ver);
        var app = stackalloc ulong[6] { 0, 0, 0, 0, 0, 0 }; *(uint*)&app[5 - 0] = 0; // VkApplicationInfo: sType, pNext, pApplicationName, applicationVersion, pEngineName, engineVersion + apiVersion
        ((uint*)app)[11] = 1u << 22 | 3 << 12; var portability = "VK_KHR_portability_enumeration\0"u8; bool mac = OperatingSystem.IsMacOS();
        fixed (byte* pe = portability) { byte* ext = pe; ulong* ici = stackalloc ulong[8]; ici[0] = 1; ici[1] = 0; ici[2] = mac ? 1u : 0; ici[3] = (ulong)app; ici[4] = 0; ici[5] = 0; ici[6] = mac ? 1u : 0; ici[7] = mac ? (ulong)&ext : 0; nint inst; Check(((delegate* unmanaged<void*, void*, nint*, int>)I("vkCreateInstance"))(ici, null, &inst), "vkCreateInstance"); instance = inst; }
        uint count = 0; var enumerate = (delegate* unmanaged<nint, uint*, nint*, int>)I("vkEnumeratePhysicalDevices"); enumerate(instance, &count, null); var devs = stackalloc nint[(int)count]; enumerate(instance, &count, devs);
        byte* props = stackalloc byte[1024]; var getProps = (delegate* unmanaged<nint, void*, void>)I("vkGetPhysicalDeviceProperties"); int bestScore = -1;
        for (int i = 0; i < count; i++) { getProps(devs[i], props); uint api = *(uint*)props, type = ((uint*)props)[4]; Console.WriteLine($"[{i}] {Marshal.PtrToStringUTF8((nint)(props + 20))} api {api >> 22}.{api >> 12 & 1023}.{api & 4095} type {type}"); if (api < (1u << 22 | 3 << 12)) continue; int score = wantCpu ? type == 4 ? 9 : 0 : type switch { 2 => 4, 1 => 3, 3 => 2, 4 => 1, _ => 0 }; if (score > bestScore) { bestScore = score; phys = devs[i]; } }
        if (phys == 0) throw new NotSupportedException("no Vulkan 1.3 device"); getProps(phys, props); period = *(float*)(props + 296 + 0) ; period = Limit(props);
        // features: query the whole chain, then enable only what is used
        uint* f13 = stackalloc uint[20], f12 = stackalloc uint[52], f11 = stackalloc uint[16], f2 = stackalloc uint[60]; Clear(f13, 20); Clear(f12, 52); Clear(f11, 16); Clear(f2, 60); f13[0] = 53; f12[0] = 51; f11[0] = 49; f2[0] = 1000059000; *(void**)(f2 + 2) = f11; *(void**)(f11 + 2) = f12; *(void**)(f12 + 2) = f13; ((delegate* unmanaged<nint, void*, void>)I("vkGetPhysicalDeviceFeatures2"))(phys, f2);
        Console.WriteLine($"features: storage16 {f11[4]} storage8 {f12[6]} float16 {f12[11]} int8 {f12[12]} scalar {f12[35]} timeline {f12[41]} bda {f12[42]} memoryModel {f12[45]} | sgSize {f13[11]} fullSg {f13[12]} sync2 {f13[13]} intDot {f13[17]} maint4 {f13[18]} | int64 {f2[4 + 40]} int16 {f2[4 + 41]}");
        uint s = f12[35], t = f12[41], a = f12[42], i8 = f12[12], y2 = f13[13], sz = f13[11]; if ((s & t & a & y2 & i8) == 0) throw new NotSupportedException("a required feature is missing"); Clear(f12 + 4, 48); Clear(f13 + 4, 16); Clear(f11 + 4, 12); Clear(f2 + 4, 56); f12[12] = f12[35] = f12[41] = f12[42] = 1; f13[13] = 1; f13[11] = sz; f13[18] = 1;
        uint qn = 0; var getQ = (delegate* unmanaged<nint, uint*, uint*, void>)I("vkGetPhysicalDeviceQueueFamilyProperties"); getQ(phys, &qn, null); uint* q = stackalloc uint[(int)qn * 6]; getQ(phys, &qn, q); family = uint.MaxValue; for (uint i = 0; i < qn; i++) if ((q[i * 6] & 2) != 0 && (family == uint.MaxValue || (q[i * 6] & 1) == 0)) { family = i; if ((q[i * 6] & 1) == 0) break; }
        uint* mem = stackalloc uint[130]; ((delegate* unmanaged<nint, void*, void>)I("vkGetPhysicalDeviceMemoryProperties"))(phys, mem); typeCount = mem[0]; for (int i = 0; i < typeCount; i++) typeFlags[i] = mem[1 + i * 2];
        float pri = 1; ulong* dq = stackalloc ulong[5]; dq[0] = 2; dq[1] = 0; dq[2] = (ulong)family << 32; dq[3] = 1; dq[4] = (ulong)&pri; ulong* dc = stackalloc ulong[9]; Clear((uint*)dc, 18); dc[0] = 3; dc[1] = (ulong)f2; dc[2] = 1UL << 32; dc[3] = (ulong)dq; nint dev; Check(((delegate* unmanaged<nint, void*, void*, nint*, int>)I("vkCreateDevice"))(phys, dc, null, &dev), "vkCreateDevice"); device = dev;
        gdpa = (delegate* unmanaged<nint, byte*, void*>)I("vkGetDeviceProcAddr"); nint qu; ((delegate* unmanaged<nint, uint, uint, nint*, void>)D("vkGetDeviceQueue"))(device, family, 0, &qu); queue = qu;
        ulong h; ulong* cp = stackalloc ulong[3]; cp[0] = 39; cp[1] = 0; cp[2] = 2UL | (ulong)family << 32; Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkCreateCommandPool"))(device, cp, null, &h), "pool"); pool = h;
        ulong* st = stackalloc ulong[4]; st[0] = 1000207002; st[1] = 0; st[2] = 1; st[3] = 0; ulong* sc = stackalloc ulong[3]; sc[0] = 9; sc[1] = (ulong)st; sc[2] = 0; Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkCreateSemaphore"))(device, sc, null, &h), "semaphore"); timeline = h;
        ulong* qp = stackalloc ulong[4]; qp[0] = 11; qp[1] = 0; qp[2] = 2UL << 32; qp[3] = 2; Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkCreateQueryPool"))(device, qp, null, &h), "queries"); queries = h;
        Matrices();
    }
    static float Limit(byte* props) { // timestampPeriod: VkPhysicalDeviceProperties.limits starts at 296; the field sits 424 bytes into VkPhysicalDeviceLimits
        return *(float*)(props + 296 + 424); }
    static void Clear(uint* p, int n) => new Span<uint>(p, n).Clear();
    bool HasExtension(string name)
    {
        var f = (delegate* unmanaged<nint, byte*, uint*, byte*, int>)I("vkEnumerateDeviceExtensionProperties"); uint n = 0; f(phys, null, &n, null); var b = new byte[n * 260]; fixed (byte* p = b) { f(phys, null, &n, p); for (int i = 0; i < n; i++) if (Marshal.PtrToStringUTF8((nint)(p + i * 260)) == name) return true; } return false;
    }
    void Matrices()
    {
        // The loader returns a non-null trampoline even when the driver lacks the extension, and calling it crashes: ask the extension list first.
        if (!HasExtension("VK_KHR_cooperative_matrix")) { Console.WriteLine("cooperative matrix: extension absent"); return; }
        var f = (delegate* unmanaged<nint, uint*, void*, int>)I("vkGetPhysicalDeviceCooperativeMatrixPropertiesKHR"); uint n = 0; if (f(phys, &n, null) < 0 || n == 0) { Console.WriteLine("cooperative matrix: none"); return; }
        uint* p = stackalloc uint[(int)n * 14]; Clear(p, (int)n * 14); for (int i = 0; i < n; i++) p[i * 14] = 1000506001; f(phys, &n, p); string[] ty = ["f16", "f32", "f64", "i8", "i16", "i32", "i64", "u8", "u16", "u32", "u64"]; string N(uint t) => t < 11 ? ty[t] : "type" + t; for (int i = 0; i < n; i++) { uint* m = p + i * 14; Console.WriteLine($"cooperative matrix {m[4]}x{m[5]} k{m[6]}: {N(m[7])} x {N(m[8])} + {N(m[9])} -> {N(m[10])}{(m[11] != 0 ? " saturating" : "")} scope {m[12]}"); }
    }
    public Buf Buffer(long size, bool host)
    {
        ulong* ci = stackalloc ulong[7]; Clear((uint*)ci, 14); ci[0] = 12; ci[3] = (ulong)size; ci[4] = 0x20 | 3 | 0x20000; ulong b; Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkCreateBuffer"))(device, ci, null, &b), "vkCreateBuffer"); ulong* req = stackalloc ulong[3]; ((delegate* unmanaged<nint, ulong, void*, void>)D("vkGetBufferMemoryRequirements"))(device, b, req); uint bits = (uint)req[2], want = host ? 14u : 1u; int type = Pick(bits, want); if (type < 0) type = Pick(bits, host ? 6u : 0u);
        ulong* fl = stackalloc ulong[3]; fl[0] = 1000060000; fl[1] = 0; fl[2] = 2; ulong* ai = stackalloc ulong[4]; ai[0] = 5; ai[1] = (ulong)fl; ai[2] = req[0]; ai[3] = (ulong)type; ulong m; Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkAllocateMemory"))(device, ai, null, &m), "vkAllocateMemory"); Check(((delegate* unmanaged<nint, ulong, ulong, ulong, int>)D("vkBindBufferMemory"))(device, b, m, 0), "bind");
        ulong* bi = stackalloc ulong[3]; bi[0] = 1000244001; bi[1] = 0; bi[2] = b; var r = new Buf { Handle = b, Memory = m, Size = size, Address = ((delegate* unmanaged<nint, void*, ulong>)D("vkGetBufferDeviceAddress"))(device, bi) }; if (host) { void* p; Check(((delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, int>)D("vkMapMemory"))(device, m, 0, ulong.MaxValue, 0, &p), "map"); r.Map = p; } owned.Add(r); return r;
        int Pick(uint bits, uint want) { for (int i = 0; i < typeCount; i++) if ((bits & 1u << i) != 0 && (typeFlags[i] & want) == want) return i; return -1; }
    }
    readonly List<Buf> owned = []; readonly List<(ulong p, ulong l, ulong m)> pipes = [];
    public (ulong pipe, ulong layout, uint push) Pipeline(string name, uint push, uint[] constants, uint subgroup = 0)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!; var code = new byte[s.Length]; s.ReadExactly(code); ulong module, layout, pipe; ulong* mi = stackalloc ulong[5]; mi[0] = 16; mi[1] = mi[2] = 0; mi[3] = (ulong)code.Length; fixed (byte* c = code) { mi[4] = (ulong)c; Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkCreateShaderModule"))(device, mi, null, &module), "module"); }
        uint* range = stackalloc uint[3] { 0x20, 0, push }; ulong* li = stackalloc ulong[6]; Clear((uint*)li, 12); li[0] = 30; li[2 + 0] = 0; li[4] = 1; ((uint*)li)[5] = 0; li[5] = (ulong)range; // flags+setLayoutCount, pSetLayouts, pushConstantRangeCount, pPushConstantRanges
        Check(((delegate* unmanaged<nint, void*, void*, ulong*, int>)D("vkCreatePipelineLayout"))(device, li, null, &layout), "layout");
        ulong* entries = stackalloc ulong[constants.Length * 2]; for (int i = 0; i < constants.Length; i++) { entries[i * 2] = (ulong)i | (ulong)(i * 4) << 32; entries[i * 2 + 1] = 4; } fixed (uint* k = constants) fixed (byte* main = "main\0"u8) { ulong* sp = stackalloc ulong[4]; sp[0] = (ulong)constants.Length; sp[1] = (ulong)entries; sp[2] = (ulong)constants.Length * 4; sp[3] = (ulong)k; ulong* rs = stackalloc ulong[3]; rs[0] = 1000225001; rs[1] = 0; rs[2] = subgroup;
            ulong* pi = stackalloc ulong[12]; Clear((uint*)pi, 24); pi[0] = 29; pi[3] = 18; pi[4] = subgroup > 0 ? (ulong)rs : 0; pi[5] = 0x20UL << 32; pi[6] = module; pi[7] = (ulong)main; pi[8] = (ulong)sp; pi[9] = layout; ((int*)pi)[22] = -1; Check(((delegate* unmanaged<nint, ulong, uint, void*, void*, ulong*, int>)D("vkCreateComputePipelines"))(device, 0, 1, pi, null, &pipe), "vkCreateComputePipelines"); }
        pipes.Add((pipe, layout, module)); return (pipe, layout, push);
    }
    public nint Record(Action<nint> body)
    {
        ulong* ai = stackalloc ulong[4]; ai[0] = 40; ai[1] = 0; ai[2] = pool; ai[3] = 1UL << 32; nint c; Check(((delegate* unmanaged<nint, void*, nint*, int>)D("vkAllocateCommandBuffers"))(device, ai, &c), "cmd"); ulong* bi = stackalloc ulong[4]; Clear((uint*)bi, 8); bi[0] = 42; Check(((delegate* unmanaged<nint, void*, int>)D("vkBeginCommandBuffer"))(c, bi), "begin"); var stamp = (delegate* unmanaged<nint, ulong, ulong, uint, void>)D("vkCmdWriteTimestamp2"); ((delegate* unmanaged<nint, ulong, uint, uint, void>)D("vkCmdResetQueryPool"))(c, queries, 0, 2); stamp(c, 0x10000, queries, 0); body(c); stamp(c, 0x10000, queries, 1); Check(((delegate* unmanaged<nint, int>)D("vkEndCommandBuffer"))(c), "end"); return c;
    }
    public double Run(nint cmd, ulong timeoutNs = 5_000_000_000)
    {
        ulong value = ++tick; ulong* cs = stackalloc ulong[4]; cs[0] = 1000314006; cs[1] = 0; cs[2] = (ulong)cmd; cs[3] = 0; ulong* ss = stackalloc ulong[6]; ss[0] = 1000314005; ss[1] = 0; ss[2] = timeline; ss[3] = value; ss[4] = 0x10000; ss[5] = 0; ulong* si = stackalloc ulong[8]; Clear((uint*)si, 16); si[0] = 1000314004; si[4] = 1; si[5] = (ulong)cs; si[6] = 1; si[7] = (ulong)ss; Check(((delegate* unmanaged<nint, uint, void*, ulong, int>)D("vkQueueSubmit2"))(queue, 1, si, 0), "vkQueueSubmit2");
        ulong sem = timeline; ulong* wi = stackalloc ulong[5]; wi[0] = 1000207004; wi[1] = 0; wi[2] = 1UL << 32; wi[3] = (ulong)&sem; wi[4] = (ulong)&value; int r = ((delegate* unmanaged<nint, void*, ulong, int>)D("vkWaitSemaphores"))(device, wi, timeoutNs); Check(r, "vkWaitSemaphores"); if (r == 2) throw new TimeoutException(); ulong* ts = stackalloc ulong[2]; Check(((delegate* unmanaged<nint, ulong, uint, uint, nuint, void*, ulong, uint, int>)D("vkGetQueryPoolResults"))(device, queries, 0, 2, 16, ts, 8, 3), "queries"); return (ts[1] - ts[0]) * (double)period * 1e-9;
    }
    public double Submit(Action<nint> body) => Run(Record(body));
    public void Copy(nint c, Buf s, Buf d, long size) { ulong* r = stackalloc ulong[3]; r[0] = r[1] = 0; r[2] = (ulong)size; ((delegate* unmanaged<nint, ulong, ulong, uint, void*, void>)D("vkCmdCopyBuffer"))(c, s.Handle, d.Handle, 1, r); Barrier(c); }
    public void Dispatch<T>(nint c, (ulong pipe, ulong layout, uint push) p, T push, uint x) where T : unmanaged { ((delegate* unmanaged<nint, int, ulong, void>)D("vkCmdBindPipeline"))(c, 1, p.pipe); ((delegate* unmanaged<nint, ulong, uint, uint, uint, void*, void>)D("vkCmdPushConstants"))(c, p.layout, 0x20, 0, p.push, &push); ((delegate* unmanaged<nint, uint, uint, uint, void>)D("vkCmdDispatch"))(c, x, 1, 1); }
    /// One global barrier: everything written by compute or copy is visible to later compute, copy and host reads.
    public void Barrier(nint c) { ulong* b = stackalloc ulong[6]; b[0] = 1000314000; b[1] = 0; b[2] = 0x800 | 0x1000; b[3] = 0x40 | 0x1000; b[4] = 0x800 | 0x1000 | 0x4000; b[5] = 0x20 | 0x40 | 0x800 | 0x1000 | 0x2000; ulong* d = stackalloc ulong[8]; Clear((uint*)d, 16); d[0] = 1000314003; d[2] = 1UL << 32; d[3] = (ulong)b; ((delegate* unmanaged<nint, void*, void>)D("vkCmdPipelineBarrier2"))(c, d); }
    public void Dispose() { ((delegate* unmanaged<nint, int>)D("vkDeviceWaitIdle"))(device); foreach (var (p, l, m) in pipes) { ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroyPipeline"))(device, p, null); ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroyPipelineLayout"))(device, l, null); ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroyShaderModule"))(device, m, null); } foreach (var b in owned) { ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroyBuffer"))(device, b.Handle, null); ((delegate* unmanaged<nint, ulong, void*, void>)D("vkFreeMemory"))(device, b.Memory, null); }
        ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroyQueryPool"))(device, queries, null); ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroySemaphore"))(device, timeline, null); ((delegate* unmanaged<nint, ulong, void*, void>)D("vkDestroyCommandPool"))(device, pool, null); ((delegate* unmanaged<nint, void*, void>)D("vkDestroyDevice"))(device, null); ((delegate* unmanaged<nint, void*, void>)I("vkDestroyInstance"))(instance, null); }
}
