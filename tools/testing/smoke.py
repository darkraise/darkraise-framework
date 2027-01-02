#!/usr/bin/env python3
"""Exercise the local template and generated runner under JIT and host NativeAOT."""

import os
import shutil
import subprocess
import tempfile
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parents[1]


def check(executable, args, expected, markers):
    run = subprocess.run([*executable, "--workers", "1", *args], capture_output=True, text=True, timeout=60)
    lines = run.stdout.splitlines()
    events = [line[1:] for line in lines if line.startswith("@")]
    if run.returncode or expected not in lines or events != markers.split():
        raise SystemExit(
            f"{run.args} exited {run.returncode}\nExpected {expected} and events {markers}\n"
            f"{run.stdout}{run.stderr}"
        )
    print(f"  {' '.join(args) or 'full suite'} -> {expected}", flush=True)


def exercise(executable):
    check(executable, [], "result: 12 passed, 0 failed, 2 skipped",
          "+run +group +local row1 row2 row3 1a 1b 2a 2b -local attempt1 attempt2 attempt3 -group -run")
    check(executable, ["--trait", "Row=async"], "result: 1 passed, 0 failed",
          "+run +group +local row2 -local -group -run")
    check(executable, ["--id", "Data.Rows[#async]"], "result: 1 passed, 0 failed",
          "+run +group +local row2 -local -group -run")
    check(executable, ["--id", "Data.Rows[2]"], "result: 1 passed, 0 failed",
          "+run +group +local row3 -local -group -run")
    check(executable, ["--id", "Policies.OptIn", "--id", "Data.Rows[0]", "--exclude", "Rows", "--explicit"],
          "result: 1 passed, 0 failed", "+run +group explicit -group -run")


def smoke(directory):
    project = directory / "project"
    outputs = directory / "outputs"
    native = directory / "native"
    hive = ["--debug:custom-hive", directory / "hive"]
    subprocess.run(["dotnet", "new", "install", TOOLS / "templates/darkraise-tests", *hive], check=True)
    subprocess.run(["dotnet", "new", "darkraise-tests", "-n", "Smoke", "-o", project,
                    "--framework-root", ROOT, *hive], check=True)
    shutil.copyfile(TOOLS / "SmokeTests.cs", project / "SmokeTests.cs")
    build = [project / "Smoke.csproj", "--artifacts-path", outputs, "-c", "Release", "-nodeReuse:false", "-v:q"]
    subprocess.run(["dotnet", "build", *build], check=True)
    jit = outputs / "bin/Smoke/release"
    dependencies = (jit / "Smoke.deps.json").read_text(encoding="utf-8")
    for name in ("Microsoft.CodeAnalysis", "Darkraise.Testing.CodeFixes", "Darkraise.Testing.Generators"):
        if name in dependencies:
            raise SystemExit(f"Unexpected runtime dependency on {name}")
    print("JIT", flush=True)
    exercise(["dotnet", jit / "Smoke.dll"])
    subprocess.run(["dotnet", "publish", *build, "-p:IlcTreatWarningsAsErrors=true", "-o", native], check=True)
    print("NativeAOT", flush=True)
    if any(native.glob("*.dll")):
        raise SystemExit("Expected a standalone native executable without DLLs")
    exercise([native / ("Smoke.exe" if os.name == "nt" else "Smoke")])


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="darkraise-smoke-") as scratch:
        smoke(Path(scratch))
