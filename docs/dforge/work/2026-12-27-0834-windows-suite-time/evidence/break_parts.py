"""break_parts.py: breaks copies of ci.yml and holds test_windows_parts.py against each; exit 0 when it is red for every one and green for the whole."""
import concurrent.futures as futures, os, shutil, subprocess, sys, tempfile

CI, TEST = ".github/workflows/ci.yml", "tools/tests/test_windows_parts.py"
BREAKS = {
    "whole": [],
    "a step in no part": [("steps.build.outcome == 'success' && matrix.part == 'solution' }}\n        shell: bash\n        run: tools/test.sh --project editor",
                           "steps.build.outcome == 'success' && matrix.part == 'none' }}\n        shell: bash\n        run: tools/test.sh --project editor")],
    "a step in two parts": [("steps.data-sqlserver.outcome == 'success' && matrix.part == 'jit' }}", "steps.data-sqlserver.outcome == 'success' }}")],
    "a program in two parts": [("program: framework }", "program: tests }")],
    "a trait more": [("--project win32ui --no-build -c Release", "--project win32ui --no-build -c Release --exclude-trait Category=Slow")],
    "a floor lower": [("data-aot.trx\" --minimum-expected-tests 979", "data-aot.trx\" --minimum-expected-tests 900")],
    "a limit higher": [("steps.data-sqlserver.outcome == 'success' && matrix.part == 'jit' }}\n        timeout-minutes: 20", "steps.data-sqlserver.outcome == 'success' && matrix.part == 'jit' }}\n        timeout-minutes: 25")],
    "a part that builds too little": [("target: Darkraise Framework.slnx", "target: tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj")],
    "agree waits for windows": [("needs: windows-data", "needs: [windows, windows-data]")],
}


def attempt(item):
    name, changes = item
    with tempfile.TemporaryDirectory() as root:
        for path in (CI, TEST, "tools/test.sh"):
            os.makedirs(os.path.dirname(os.path.join(root, path)), exist_ok=True)
            shutil.copy(path, os.path.join(root, path))
        with open(os.path.join(root, CI), encoding="utf-8") as f:
            text = f.read()
        for old, new in changes:
            assert text.count(old) == 1, (name, text.count(old))
            text = text.replace(old, new)
        with open(os.path.join(root, CI), "w", encoding="utf-8") as f:
            f.write(text)
        done = subprocess.run([sys.executable, os.path.join(root, TEST)], capture_output=True, text=True, timeout=50)
    return name, done.returncode, [line.split()[1] for line in done.stderr.splitlines() if line.startswith(("FAIL:", "ERROR:"))]


if __name__ == "__main__":
    bad = 0
    with futures.ThreadPoolExecutor(4) as pool:
        for name, code, red in pool.map(attempt, BREAKS.items()):
            ok = (code == 0) == (name == "whole") and bool(red) != (name == "whole")
            bad += not ok
            print("ok  " if ok else "BAD ", name, "->", ", ".join(red) or "green")
    sys.exit(bool(bad))
