#!/usr/bin/env python3
"""Checks the GLB files GlbWriter writes with the Khronos glTF-Validator (R56): every model of the glTF and FBX
conformance sets and of the model fixtures is written by GlbRoundTripTests, then validated; any error fails.

  python3 tools/assets/glb_validate.py            run the round-trip tests, keep their GLBs, validate them
  python3 tools/assets/glb_validate.py DIR        validate the GLBs already in DIR

The validator is the npm package gltf-validator at a pinned version, installed on first use into
artifacts/tools/gltf-validator (git-ignored); it needs Node.js and npm. A development-host tool, not run in CI.
Warnings and hints are printed, not failed.
"""

import argparse
import json
import os
import shutil
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
VALIDATOR = "gltf-validator@2.0.0-dev.3.10"
TOOL = os.path.join(ROOT, "artifacts", "tools", "gltf-validator")
EXPORTS = os.path.join(ROOT, "artifacts", "glb-validate")

SCRIPT = r"""
const validator = require('gltf-validator');
const fs = require('fs');
const path = require('path');
(async () => {
  const results = [];
  for (const file of process.argv.slice(2)) {
    const report = await validator.validateBytes(new Uint8Array(fs.readFileSync(file)), { maxIssues: 0 });
    results.push({ file: path.basename(file), issues: report.issues });
  }
  process.stdout.write(JSON.stringify(results));
})().catch(error => { console.error(error); process.exit(2); });
"""


def install():
    if os.path.isdir(os.path.join(TOOL, "node_modules", "gltf-validator")):
        return
    os.makedirs(TOOL, exist_ok=True)
    npm = shutil.which("npm")
    if npm is None:
        sys.exit("glb_validate: npm is not on PATH")
    subprocess.run([npm, "install", "--prefix", TOOL, "--no-save", "--no-audit", "--no-fund", VALIDATOR], check=True, timeout=600)


def export():
    shutil.rmtree(EXPORTS, ignore_errors=True)
    env = dict(os.environ, DARKRAISE_GLB_EXPORT_DIR=EXPORTS)
    bash = shutil.which("bash") or "bash"
    subprocess.run(
        [bash, os.path.join(ROOT, "tools", "test.sh"), "--project", "core", "FullyQualifiedName~GlbRoundTripTests"],
        cwd=ROOT,
        env=env,
        check=True,
        timeout=1800,
    )
    return EXPORTS


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", nargs="?", help="a folder of GLB files; omitted, the round-trip tests write them")
    args = parser.parse_args()
    install()
    # The validator runs in its own folder, so a relative one has to be made whole first.
    folder = os.path.abspath(args.folder or export())
    files = sorted(os.path.join(folder, name) for name in os.listdir(folder) if name.endswith(".glb"))
    if not files:
        sys.exit(f"glb_validate: no GLB files in {folder}")

    script = os.path.join(TOOL, "validate.js")
    with open(script, "w", encoding="utf-8") as handle:
        handle.write(SCRIPT)
    node = shutil.which("node") or "node"
    output = subprocess.run([node, script, *files], cwd=TOOL, capture_output=True, text=True, check=True, timeout=600)
    errors = 0
    for result in json.loads(output.stdout):
        issues = result["issues"]
        counts = (issues["numErrors"], issues["numWarnings"], issues["numInfos"], issues["numHints"])
        print(f"{result['file']}: {counts[0]} errors, {counts[1]} warnings, {counts[2]} infos, {counts[3]} hints")
        for message in issues["messages"]:
            if message["severity"] <= 1:
                kind = "error" if message["severity"] == 0 else "warning"
                print(f"  {kind} {message['code']} at {message.get('pointer', '')}: {message['message']}")
        errors += counts[0]
    print(f"{len(files)} files, {errors} errors")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
