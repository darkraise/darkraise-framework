"""local_tool_tests.py OUT FILE...: every test of the named tools/tests files on this Windows PC, two to a process, 14 processes side by side.
Run it from the repository root with a Python that has PyYAML and a python3.exe beside it, first on the PATH (a venv with both does). Writes
OUT.log, OUT.failed (compare it with tool-tests-windows-baseline.txt, what is red here without any change) and times.json beside OUT,
which starts the slowest first. Exit 1 when a test failed or has no result. Not for the SERIAL files of tools/tool-tests.py."""
import collections, concurrent.futures as cf, json, os, re, subprocess, sys, time
out, files = sys.argv[1], sys.argv[2:]
root = os.getcwd()
env = dict(os.environ, PYTHONPATH=os.path.join(root, "tools", "tests"), PYTHONUTF8="1")
listing = """import sys,unittest
def walk(s):
    for t in s:
        if isinstance(t, unittest.TestSuite): yield from walk(t)
        else: yield t
for n in sys.argv[1:]:
    for t in walk(unittest.defaultTestLoader.loadTestsFromName(n[:-3])): print(t.id())"""
got = subprocess.run([sys.executable, "-c", listing, *files], cwd=root, env=env, capture_output=True, text=True, encoding="utf-8", timeout=60)
ids = got.stdout.split()
# These start dotnet past this PC's build queue where bash works: the push run holds them.
left = [i for i in ids if "FrameworkTestsStepsTests" in i and "rebuild" in i]
ids = [i for i in ids if i not in left]
if got.returncode: sys.exit(got.stderr)
classes = collections.OrderedDict()
for i in ids: classes.setdefault(i.rsplit(".", 1)[0], []).append(i)
chunks = [v[k:k + 2] for v in classes.values() for k in range(0, len(v), 2)]
TIMES = os.path.join(os.path.dirname(os.path.abspath(out)), "times.json")
times = json.load(open(TIMES)) if os.path.exists(TIMES) else {}
chunks.sort(key=lambda c: -times.get(c[0], 0))
def run(chunk):
    t = time.monotonic()
    p = subprocess.Popen([sys.executable, "-m", "unittest", "-v", *chunk], cwd=root, env=env, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try: text = p.communicate(timeout=80)[0]; code = p.returncode
    except subprocess.TimeoutExpired:
        subprocess.run(["taskkill", "/F", "/T", "/PID", str(p.pid)], capture_output=True); text = p.communicate()[0] + b"\nCUT OFF"; code = None
    return chunk, code, time.monotonic() - t, text.decode("utf-8", "replace")
t0 = time.monotonic(); failed = set(); log = []; slow = []; ran = 0; bad = 0
with cf.ThreadPoolExecutor(14) as pool:
    for chunk, code, secs, text in pool.map(run, chunks):
        slow.append((secs, chunk[0])); n = re.findall(r"^Ran (\d+) test", text, re.M); ran += int(n[-1]) if n else 0
        if code != 0:
            bad += 1; log.append("##### " + " ".join(chunk) + "\n" + text)
            names = {re.sub(r" \((?!test_)[^)]*\)?.*", "", m).strip() for m in re.findall(r"^(?:FAIL|ERROR): (.*)$", text, re.M)}
            failed |= names or {"CUT OFF " + chunk[0]}
            if code is None: failed.add("CUT OFF " + chunk[0])
times.update({n: round(s, 1) for s, n in slow}); json.dump(times, open(TIMES, "w"))
open(out + ".log", "w", encoding="utf-8").write("\n".join(log)); open(out + ".failed", "w", encoding="utf-8").write("\n".join(sorted(failed)) + "\n")
print("left to CI:", *left)
print(f"{len(ids)} tests listed, {ran} ran in {len(chunks)} chunks, {bad} chunks red, {len(failed)} failed names, {time.monotonic()-t0:.0f} s; slowest", [(round(s), n) for s, n in sorted(slow)[-4:]])
sys.exit(bool(failed) or ran < len(ids))
