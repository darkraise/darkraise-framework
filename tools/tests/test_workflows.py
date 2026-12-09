import json
import os
import re
import shutil
import subprocess
import tempfile
import textwrap
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
LINUX_RUNNER = "ubuntu-24.04"
CONCURRENCY_GROUP = (
    "ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}"
    "-${{ inputs.bench_rows }}-${{ inputs.fuzz }}-${{ inputs.aot }}-${{ inputs.fuzz != '' && github.run_id || '' }}"
)
REFERENCES_IF = "github.event_name == 'workflow_dispatch' && inputs.references != ''"
PORTABLE_SKIP = (
    "github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '')"
)
BENCH_IF = "github.event_name == 'workflow_dispatch' && inputs.bench"
BENCH_REFUSAL_IF = (
    "${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.fuzz != '' || inputs.aot }}"
)
FUZZ_IF = "github.event_name == 'workflow_dispatch' && inputs.fuzz != ''"
REFERENCES_PATTERN = "^[a-z0-9-]+(:verify)?$"
POOL_GATES = "${{ inputs.corpus && 'commit,nightly,milestone' || 'commit' }}"
CORPUS_WIRING = "${{ github.event_name == 'workflow_dispatch' && inputs.corpus && inputs.references == '' }}"
CORPUS_STEP_IF = "${{ !cancelled() && inputs.corpus && steps.build.outcome == 'success' }}"
LFS_INCLUDE ="$(python3 tools/lfs-include.py ${{ inputs.corpus && '--all' || '--gate commit' }})"


def read(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return f.read().splitlines()


def top_level_block(lines, key):
    """Lines after the top-level `key:` line, up to the next top-level key."""
    block = None
    for line in lines:
        if block is None:
            if re.match(rf"^{re.escape(key)}:", line):
                block = [line]
            continue
        if re.match(r"^[A-Za-z_]", line):
            break
        block.append(line)
    return block


def child_keys(block):
    return [m.group(1) for line in block[1:] if (m := re.match(r"^  ([A-Za-z_][\w-]*):", line))]


def jobs(lines):
    """Map of job id to that job's lines, for keys indented two spaces under `jobs:`."""
    result, current = {}, None
    for line in top_level_block(lines, "jobs")[1:]:
        m = re.match(r"^  ([A-Za-z_][\w-]*):", line)
        if m:
            current = m.group(1)
            result[current] = []
        elif current is not None:
            result[current].append(line)
    return result


def job_value(body, key):
    """The value of a key indented four spaces in a job body, unquoted."""
    for line in body:
        m = re.match(rf"^    {re.escape(key)}:\s*(.*)$", line)
        if m:
            return m.group(1).strip()
    return None


def steps(body):
    """Each step of a job as its list of lines, in order."""
    result = []
    for line in body:
        if line.startswith("      - "):
            result.append([line])
        elif result and (line.startswith("        ") or not line.strip()):
            result[-1].append(line)
    return result


def windows_server_steps():
    """The Windows job's two suites run against its throwaway PostgreSQL cluster, so they alone there name its servers file."""
    named = {step[0]: step for step in steps(jobs(read("ci.yml"))["windows"])}
    return [named["      - name: Data tests"], named["      - name: Data tests (NativeAOT)"]]


def step_script(step):
    """The dedented `run: |` script of a step."""
    for i, line in enumerate(step):
        m = re.match(r"^(\s*)(?:- )?run: \|\s*$", line)
        if m:
            indent = len(m.group(1))
            body = []
            for rest in step[i + 1 :]:
                if rest.strip() and len(rest) - len(rest.lstrip()) <= indent:
                    break
                body.append(rest)
            return textwrap.dedent("\n".join(body)) + "\n"
    return None


class WorkflowTests(unittest.TestCase):
    def test_ci_triggers_are_push_and_dispatch_only(self):
        block = top_level_block(read("ci.yml"), "on")
        self.assertIsNotNone(block, "ci.yml has no top-level on:")
        self.assertEqual(sorted(child_keys(block)), ["push", "workflow_dispatch"])

    def test_every_job_runs_on_a_github_hosted_runner(self):
        for name in ("ci.yml", "portable-tests.yml", "publish.yml"):
            text = read(name)
            for label in ("self-hosted", "homelab", "darkraise-linux"):
                self.assertNotIn(label, text, name)
        self.assertEqual(job_value(jobs(read("portable-tests.yml"))["linux"], "runs-on"), LINUX_RUNNER)

    def test_windows_and_macos_run_only_from_their_dispatch_inputs(self):
        ci = jobs(read("ci.yml"))
        guard = "github.event_name == 'workflow_dispatch' && inputs."
        self.assertTrue(any(line.strip().startswith("if:") and guard + "windows" in line for line in ci["windows"]))
        self.assertTrue(any(line.strip().startswith("macos:") and guard + "macos" in line for line in ci["portable"]))
        self.assertFalse(os.path.exists(os.path.join(ROOT, "tools", "select-runner.sh")))
        self.assertFalse(os.path.exists(os.path.join(WORKFLOWS, "runner-probe.yml")))

    def test_concurrency_group_separates_events(self):
        block = top_level_block(read("ci.yml"), "concurrency")
        self.assertIsNotNone(block, "ci.yml has no top-level concurrency:")
        text = "\n".join(block)
        group = re.search(r"group:\s*(.+)", text)
        self.assertIsNotNone(group, text)
        self.assertIn("github.ref", group.group(1))
        self.assertIn("github.event_name", group.group(1))
        self.assertEqual(group.group(1).strip().strip('"'), CONCURRENCY_GROUP)
        self.assertRegex(text, r"cancel-in-progress:\s*true")

    def test_references_job_runs_only_on_linux_from_a_dispatch(self):
        body = jobs(read("ci.yml"))["references"]
        self.assertEqual(job_value(body, "runs-on"), LINUX_RUNNER)
        self.assertEqual(job_value(body, "if"), REFERENCES_IF)
        self.assertEqual(job_value(body, "timeout-minutes"), "15")

    def test_references_value_only_through_env(self):
        body = jobs(read("ci.yml"))["references"]
        for line in body:
            if "inputs.references" in line:
                self.assertRegex(line, r"^\s*(if: |REFERENCES: \$\{\{ inputs\.references \}\}$)", line)
        self.assertTrue(any(re.match(r"^\s*REFERENCES: \$\{\{ inputs\.references \}\}$", line) for line in body))
        scripts = [step_script(step) or "" for step in steps(body)]
        self.assertTrue(
            any(REFERENCES_PATTERN in script and "conformance/$format/source.json" in script for script in scripts),
            "no step validates the value against the pattern and its source.json directory",
        )

    def test_portable_linux_job_checks_bench_tools_before_tool_tests(self):
        job_steps = steps(jobs(read("portable-tests.yml"))["linux"])
        names = [re.sub(r"^\s*- (name|uses): ", "", step[0]) for step in job_steps]
        index = names.index("Tool tests")
        self.assertRegex(
            "\n".join(job_steps[index - 1]),
            r"(?m)^\s+run: tools/ci-tool-check\.sh cc=gcc pkg-config pkg:libpng=libpng-dev pkg:zlib=zlib1g-dev cmake nasm$",
            names[index - 1],
        )

    def test_references_validation_step_runs(self):
        job_steps = steps(jobs(read("ci.yml"))["references"])
        script = step_script(next(step for step in job_steps if "Validate the references value" in step[0]))
        work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, work)
        source = os.path.join(work, "tests", "assets", "verification", "conformance", "png")
        os.makedirs(source)
        with open(os.path.join(source, "source.json"), "w", encoding="utf-8") as f:
            f.write("{}\n")
        output = os.path.join(work, "github-output")
        for value, code, message in [
            ("png", 0, None),
            ("png:verify", 0, None),
            ("PNG", 1, "bad references value"),
            ("png;x", 1, "bad references value"),
            ("png:verify:verify", 1, "bad references value"),
            ("../png", 1, "bad references value"),
            ("jpeg", 1, "source.json"),
        ]:
            with self.subTest(value=value):
                open(output, "w").close()
                env = dict(os.environ, REFERENCES=value, GITHUB_OUTPUT=output)
                result = subprocess.run(
                    ["bash", "-e", "-c", script], cwd=work, env=env, capture_output=True, text=True, timeout=60
                )
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                with open(output, encoding="utf-8") as f:
                    written = f.read()
                if code == 0:
                    self.assertEqual(written, "format=png\n")
                else:
                    self.assertEqual(written, "")
                    self.assertIn(message, result.stdout)

    def test_references_job_accepts_encode_json(self):
        # An encode corpus's manifest is encode.json, never manifest.json; each step that looks for a committed corpus
        # must find either.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        for name in ("Committed corpus", "Generate twice", "Verify against the committed corpus"):
            script = step_script(next(step for step in job_steps if name in step[0]))
            for manifest in ("manifest.json", "encode.json"):
                self.assertIn(f'-f "$dir/{manifest}"', script, name)

    def test_references_sets_up_dotnet_for_the_encode_hosts(self):
        # png-encode and gif-encode record the managed encoder's output, built by a .NET host.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        dotnet = next(step for step in job_steps if any("uses: ./.github/actions/setup-dotnet" in line for line in step))
        condition = next(line.strip() for line in dotnet if line.strip().startswith(("- if:", "if:")))
        self.assertEqual(
            condition,
            "- if: steps.value.outputs.format == 'png-encode' || steps.value.outputs.format == 'gif-encode'",
        )

    def test_references_uploads_before_it_verifies(self):
        job_steps = steps(jobs(read("ci.yml"))["references"])
        texts = ["\n".join(step) for step in job_steps]
        upload = next(i for i, text in enumerate(texts) if "actions/upload-artifact" in text)
        verify = next(i for i, text in enumerate(texts) if "--verify" in text)
        self.assertLess(upload, verify)
        for marker in ("git lfs pull", "--carry-from"):
            step = next(text for text in texts if marker in text)
            self.assertIn("manifest.json", step, marker)

        script = step_script(job_steps[verify])
        for mode, committed, strict, code in [
            ("png", True, True, 0),
            ("png:verify", True, True, 1),
            ("png:verify", True, False, 0),
            ("png:verify", False, False, 1),
            ("png", False, False, 0),
        ]:
            with self.subTest(mode=mode, committed=committed, strict=strict):
                result = self.run_verify_step(script, mode, committed, strict)
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                if not committed and mode.endswith(":verify"):
                    self.assertIn("::error::no committed corpus to verify", result.stdout)
                if committed and strict and mode == "png":
                    self.assertIn("::notice::differs: references/a.pam", result.stdout)

    def run_verify_step(self, script, references, committed, strict):
        work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, work)
        stubs = os.path.join(work, "stubs")
        os.makedirs(stubs)
        with open(os.path.join(stubs, "python3"), "w", encoding="utf-8") as f:
            f.write("#!/bin/sh\n" + ('echo "differs: references/a.pam"; exit 1\n' if strict else "exit 0\n"))
        os.chmod(os.path.join(stubs, "python3"), 0o755)
        corpus = os.path.join(work, "tests", "assets", "verification", "conformance", "png")
        os.makedirs(corpus)
        if committed:
            with open(os.path.join(corpus, "manifest.json"), "w", encoding="utf-8") as f:
                f.write("{}\n")
        env = dict(os.environ, PATH=f"{stubs}:/usr/bin:/bin", REFERENCES=references, RUNNER_TEMP=work)
        return subprocess.run(
            ["bash", "-e", "-c", script], cwd=work, env=env, capture_output=True, text=True, timeout=60
        )

    def test_push_run_fetches_the_commit_gate(self):
        lines = read("portable-tests.yml")
        call = "\n".join(top_level_block(lines, "on"))
        self.assertRegex(call, r"corpus:\s*\n(\s+\w.*\n)*?\s+type: boolean\s*\n\s+default: false")
        for job in ("linux", "macos"):
            with self.subTest(job=job):
                job_steps = steps(jobs(lines)[job])
                texts = ["\n".join(step) for step in job_steps]
                checkout = next(text for text in texts if "actions/checkout" in text)
                self.assertNotRegex(checkout, r"lfs:\s*true")
                lfs = next(text for text in texts if "git lfs pull" in text)
                for fragment in (
                    "tools/ci-tool-check.sh git-lfs",
                    "git lfs install --local --skip-smudge",
                    'cache="${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"',
                    'git config lfs.storage "$cache"',
                    LFS_INCLUDE,
                    'echo "lfs: $downloaded objects downloaded into $cache on $(hostname)"',
                ):
                    self.assertIn(fragment, lfs)
                if job == "linux":
                    names = [re.sub(r"^\s*- (name|uses): ", "", step[0]) for step in job_steps]
                    lfs_index = texts.index(lfs)
                    self.assertEqual(names[lfs_index - 1], "Host check")
                    self.assertEqual(names[lfs_index + 1 : lfs_index + 3], ["Bench tools", "Tool tests"])
                test = next(text for text in texts if text.startswith("      - name: Test\n"))
                self.assertIn(f"DARKRAISE_CONFORMANCE_GATES: {POOL_GATES}", test)
                self.assertIn('--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"', test)
                self.assertIn("--minimum-expected-tests 4000", test)

    def test_corpus_dispatch_runs_every_corpus_test(self):
        ci = read("ci.yml")
        dispatch = "\n".join(top_level_block(ci, "on"))
        self.assertRegex(dispatch, r"\n      corpus:\s*\n(\s+\w.*\n)*?\s+type: boolean\s*\n\s+default: false")
        self.assertIn(f"      corpus: {CORPUS_WIRING}", jobs(ci)["portable"])

        job_steps = steps(jobs(read("portable-tests.yml"))["linux"])
        texts = ["\n".join(step) for step in job_steps]
        build = next(text for text in texts if text.startswith("      - name: Build\n"))
        self.assertRegex(build, r"\n        id: build\n")
        corpus = [text for text in texts if f"if: {CORPUS_STEP_IF}" in text]
        self.assertEqual(len(corpus), 1, "no single step runs under the corpus if:")
        self.assertIn("dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll", corpus[0])
        self.assertIn(
            '--filter-trait "Category=Corpus" --filter-not-trait "Category=Timing" --minimum-expected-tests 1', corpus[0]
        )
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/corpus"', corpus[0])
        summary = next(text for text in texts if text.startswith("      - name: Summary\n"))
        self.assertIn("--suite core=test-results/core", summary)
        self.assertRegex(summary, r"-d test-results/corpus\b[^\n]*--suite corpus=test-results/corpus")

    def test_corpus_generation_step(self):
        portable = jobs(read("portable-tests.yml"))
        texts = ["\n".join(step) for step in steps(portable["linux"])]
        names = [re.match(r"      - (?:name: )?(.*)", text).group(1) for text in texts]
        self.assertIn("Generate the nightly corpora", names)
        self.assertLess(names.index("Generate the nightly corpora"), names.index("Test"))
        step = texts[names.index("Generate the nightly corpora")]
        self.assertIn("        if: ${{ inputs.corpus }}\n", step)

        # The script, with generate.py stubbed, names every generated asset of the register and no other.
        work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, work)
        register = os.path.join(work, "tests", "assets", "verification", "register.json")
        os.makedirs(os.path.dirname(register))
        with open(register, "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "assets": [
                {"id": "conformance.jpeg", "storage": "lfs", "pathGlob": "conformance/jpeg/**"},
                {"id": "conformance.jpeg-full", "storage": "generated", "pathGlob": "conformance/jpeg-full/**"},
            ]}, f)
        log = os.path.join(work, "calls")
        stub = os.path.join(work, "python3")
        real = shutil.which("python3")
        with open(stub, "w", encoding="utf-8") as f:
            f.write(f'#!/bin/sh\nif [ "$1" = tools/conformance/generate.py ]; then shift; echo "$*" >> "{log}"; exit 0; fi\n'
                    f'exec "{real}" "$@"\n')
        os.chmod(stub, 0o755)
        env = dict(os.environ, PATH=f"{work}:/usr/bin:/bin")
        result = subprocess.run(["bash", "-e", "-c", step_script(steps(portable["linux"])[names.index(
            "Generate the nightly corpora")])], cwd=work, env=env, capture_output=True, text=True, timeout=60)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        with open(log, encoding="utf-8") as f:
            self.assertEqual(f.read(), "jpeg-full --materialize tests/assets/verification/conformance/jpeg-full\n")

        others = [("portable-tests.yml", "macos"), ("ci.yml", "windows"), ("publish.yml", "portable"),
                  ("publish.yml", "publish")]
        for workflow, job in others:
            self.assertNotIn("Generate the nightly corpora", "\n".join(jobs(read(workflow))[job]), f"{workflow} {job}")

    def test_portable_is_skipped_in_a_references_dispatch(self):
        self.assertEqual(job_value(jobs(read("ci.yml"))["portable"], "if"), PORTABLE_SKIP)

    def test_bench_job_runs_alone_on_linux(self):
        body = jobs(read("ci.yml"))["bench"]
        self.assertEqual(job_value(body, "if"), BENCH_IF)
        self.assertEqual(job_value(body, "runs-on"), LINUX_RUNNER)
        self.assertEqual(job_value(body, "timeout-minutes"), "45")
        first = steps(body)[0]
        self.assertIn(f"if: {BENCH_REFUSAL_IF}", [line.strip() for line in first])
        script = step_script(first)
        self.assertIsNotNone(script, first)
        self.assertIn("::error::bench runs alone: unset windows, macos, corpus, references, aot and fuzz", script)
        self.assertIn("exit 1", script.splitlines())
        for line in body:
            if "inputs.references" in line:
                self.assertTrue(line.strip().startswith("if:"), line)

    def test_bench_job_runs_the_harness_and_keeps_the_report(self):
        job_steps = steps(jobs(read("ci.yml"))["bench"])
        texts = ["\n".join(step) for step in job_steps]
        markers = [
            "tools/ci-tool-check.sh $(python3 tools/benchmarks/run.py --tools)",
            "python3 tools/benchmarks/run.py --preflight",
            "python3 tools/benchmarks/run.py --plan",
            "python3 tools/lfs-include.py --asset",
            "uses: ./.github/actions/setup-dotnet",
            "dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64",
            "python3 tools/data/servers.py up",
            "python3 tools/benchmarks/run.py --managed",
            "actions/upload-artifact@v4",
            "python3 tools/data/servers.py down",
            "dotnet build-server shutdown",
        ]
        positions = []
        for marker in markers:
            found = [i for i, text in enumerate(texts) if marker in text]
            self.assertTrue(found, marker)
            positions.append(found[0])
        self.assertEqual(positions, sorted(positions), positions)
        self.assertIn('--summary "$GITHUB_STEP_SUMMARY"', texts[positions[7]])
        upload = [line.strip() for line in job_steps[positions[8]]]
        for line in ("if: always()", "name: bench-report", "retention-days: 90", "if-no-files-found: warn"):
            self.assertIn(line, upload)
        self.assertIn("if: always()", [line.strip() for line in job_steps[positions[10]]])
        self.assertFalse(any(re.match(r"^\s*(- )?name: Smoke\s*$", line) for step in job_steps for line in step))


    def test_patch_tags_validate_the_package_api(self):
        lines = read("publish.yml")
        pack = [step for body in jobs(lines).values() for step in steps(body) if step[0].strip() == "- name: Pack"]
        self.assertEqual(1, len(pack))
        self.assertIn("REF: ${{ github.ref }}", [line.strip() for line in pack[0]])
        script = step_script(pack[0]).splitlines()
        decision = [line for line in script if line.strip().startswith("$baseline = ")]
        self.assertEqual(1, len(decision), script)
        gate = re.fullmatch(
            r"\$baseline = if \(\$env:REF -like 'refs/tags/v\*' -and \$env:VERSION -match '([^']+)'\) "
            r"\{ \"2\.\$\(\$Matches\[1\]\)\.0\" \} else \{ \$null \}",
            decision[0].strip(),
        )
        self.assertIsNotNone(gate, decision[0])
        for version, baseline in (
            ("2.0.1", "2.0.0"), ("2.3.12-rc.1", "2.3.0"), ("2.10.3", "2.10.0"),
            ("2.0.0", None), ("2.1.0-preview.4", None), ("3.0.1", None), ("2.5", None),
        ):
            with self.subTest(version):
                found = re.search(gate.group(1), version, re.IGNORECASE)
                self.assertEqual(baseline, f"2.{found.group(1)}.0" if found else None)

        def block(opener):
            start = next(i for i, line in enumerate(script) if line.strip().startswith(opener))
            indent = len(script[start]) - len(script[start].lstrip())
            body = []
            for line in script[start + 1 :]:
                if line.strip().startswith("}") and len(line) - len(line.lstrip()) == indent:
                    break
                body.append(line.strip())
            return body

        validation = ("-p:EnablePackageValidation=true", "-p:PackageValidationBaselineVersion=$baseline")
        with_baseline = block("if ($baseline)")
        restore = [i for i, line in enumerate(with_baseline) if line.startswith("dotnet restore $project")]
        self.assertEqual(1, len(restore), with_baseline)
        for prop in ("-p:Configuration=Release", *validation):
            self.assertIn(prop, with_baseline[restore[0]].split())
        packs = [line for line in with_baseline[restore[0] + 1 :] if line.startswith("dotnet pack $project --no-build")]
        self.assertEqual(1, len(packs), with_baseline)
        for prop in validation:
            self.assertIn(prop, packs[0].split())

        plain = [line for line in block("} else") if line.startswith("dotnet pack ")]
        self.assertEqual(1, len(plain), script)
        self.assertNotIn("EnablePackageValidation", plain[0])
        self.assertNotIn("PackageValidationBaselineVersion", plain[0])

        in_step = sum(line.count("EnablePackageValidation") for line in pack[0])
        self.assertEqual(in_step, sum(line.count("EnablePackageValidation") for line in lines))
        for name in ("ci.yml", "portable-tests.yml"):
            self.assertFalse([line for line in read(name) if "EnablePackageValidation" in line], name)

    def test_pool_publishes_and_runs_the_aot_app(self):
        linux = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["linux"])
        self.assertIn("Publish the AOT test app", linux)
        self.assertIn("AOT tests (linux-x64)", linux)
        publish_at, publish = linux["Publish the AOT test app"]
        self.assertIn("        id: aot", publish)
        self.assertIn("        if: ${{ !cancelled() && steps.build.outcome == 'success' }}", publish)
        self.assertIn("        timeout-minutes: 15", publish)
        script = step_script(publish)
        self.assertIsNotNone(script, publish)
        self.assertIn("tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", script)
        self.assertIn(
            'dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/aot" -m:2',
            script,
        )

        run_at, run = linux["AOT tests (linux-x64)"]
        self.assertIn("        if: ${{ !cancelled() && steps.aot.outcome == 'success' }}", run)
        self.assertIn("        timeout-minutes: 10", run)
        text = "\n".join(run)
        for part in (
            '"$RUNNER_TEMP/aot/darkraise-aot"',
            "--expect v128 ",
            "--minimum-expected-checks",
            '--results "$GITHUB_WORKSPACE/test-results/aot/aot.trx"',
        ):
            self.assertIn(part, text)

        self.assertGreater(publish_at, linux["Corpus tests"][0])
        self.assertGreater(run_at, publish_at)
        self.assertLess(run_at, linux["Start database servers"][0])
        if "Publish the data test app" in linux:
            self.assertLess(run_at, linux["Publish the data test app"][0])
        summary = "\n".join(linux["Summary"][1])
        self.assertIn('[ "${{ steps.aot.outcome }}" = success ]', summary)
        self.assertIn("--suite aot=test-results/aot", summary)

        self.assertIn("Publish the AOT test app (x86-64-v3)", linux)
        self.assertIn("AOT tests (linux-x64, x86-64-v3)", linux)
        v3_publish_at, v3_publish = linux["Publish the AOT test app (x86-64-v3)"]
        self.assertIn("        id: aot-v3", v3_publish)
        self.assertIn("        if: ${{ !cancelled() && steps.build.outcome == 'success' }}", v3_publish)
        self.assertIn("        timeout-minutes: 15", v3_publish)
        v3_script = step_script(v3_publish)
        self.assertIsNotNone(v3_script, v3_publish)
        self.assertIn("tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", v3_script)
        self.assertIn(
            "dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64"
            ' -p:IlcInstructionSet=x86-64-v3 -o "$RUNNER_TEMP/aot-v3" -m:2',
            v3_script,
        )

        v3_run_at, v3_run = linux["AOT tests (linux-x64, x86-64-v3)"]
        self.assertIn("        if: ${{ !cancelled() && steps.aot-v3.outcome == 'success' }}", v3_run)
        self.assertIn("        timeout-minutes: 10", v3_run)
        v3_text = "\n".join(v3_run)
        for part in (
            '"$RUNNER_TEMP/aot-v3/darkraise-aot"',
            "--expect v128,v256 ",
            "--minimum-expected-checks",
            '--results "$GITHUB_WORKSPACE/test-results/aot-v3/aot.trx"',
        ):
            self.assertIn(part, v3_text)

        self.assertGreater(v3_publish_at, run_at)
        self.assertGreater(v3_run_at, v3_publish_at)
        if "Publish the data test app" in linux:
            self.assertLess(v3_run_at, linux["Publish the data test app"][0])
        self.assertIn(
            'if [ "${{ steps.aot-v3.outcome }}" = success ]; then suites+=(--suite aot-v3=test-results/aot-v3); fi', summary
        )
        # The rebuild step names the default run's own report, which it writes only when that run left a journal alone.
        writers = [name for name, (_, step) in linux.items() if any("test-results/aot/" in line for line in step)]
        self.assertEqual(["AOT tests (linux-x64)", "Rebuild reports from journals"], writers)
        rebuild = "\n".join(linux["Rebuild reports from journals"][1])
        self.assertEqual(
            ["test-results/aot/aot.trx.journal", "test-results/aot/aot.trx"],
            re.findall(r'test-results/aot/[^"\s]*', rebuild),
        )

    def test_aot_dispatch_runs_three_hosted_legs(self):
        ci = read("ci.yml")
        dispatch = "\n".join(top_level_block(ci, "on"))
        self.assertRegex(
            dispatch,
            r"\n      aot:\n"
            r"        description: Also publish and run the NativeAOT test app on win-x64, linux-arm64 and osx-arm64\.?\n"
            r"        type: boolean\n"
            r"        default: false\n",
        )

        body = jobs(ci)["aot"]
        text = "\n".join(body)
        self.assertEqual(
            job_value(body, "if"),
            "github.event_name == 'workflow_dispatch' && inputs.aot && inputs.references == '' && !inputs.bench"
            " && inputs.fuzz == ''",
        )
        self.assertEqual(job_value(body, "timeout-minutes"), "45")
        legs = re.findall(r"- rid: (\S+)\n\s+os: (\S+)\n\s+exe: (\S+)\n\s+python: (\S+)", text)
        self.assertEqual(
            legs,
            [
                ("win-x64", "windows-latest", "darkraise-aot.exe", "python"),
                ("linux-arm64", "ubuntu-24.04-arm", "darkraise-aot", "python3"),
                ("osx-arm64", "macos-latest", "darkraise-aot", "python3"),
            ],
        )

        job_steps = steps(body)
        texts = ["\n".join(step) for step in job_steps]
        named = DatabaseServersTests.named_steps(body)
        checkout = next(t for t in texts if "uses: actions/checkout@v4" in t)
        self.assertIn("lfs: false", checkout)
        dotnet = next(t for t in texts if "uses: actions/setup-dotnet@v4" in t)
        self.assertIn("dotnet-version: 10.0.x", dotnet)
        tools = [t for t in texts if "tools/ci-tool-check.sh" in t]
        self.assertEqual(len(tools), 1)
        self.assertIn("tools/ci-tool-check.sh clang", tools[0])
        self.assertIn("if: matrix.rid == 'linux-arm64'", tools[0])

        publish = next(t for t in texts if "id: publish\n" in t + "\n")
        self.assertIn("timeout-minutes: 15", publish)
        self.assertIn(
            "dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r ${{ matrix.rid }}"
            ' -o "$RUNNER_TEMP/aot-${{ matrix.rid }}"',
            publish,
        )
        self.assertNotIn("IlcInstructionSet", publish)
        publish_v3 = next(t for t in texts if "id: publish-v3" in t)
        self.assertIn("timeout-minutes: 15", publish_v3)
        self.assertIn("matrix.rid == 'win-x64'", publish_v3)
        self.assertIn("-r win-x64 -p:IlcInstructionSet=x86-64-v3", publish_v3)
        self.assertIn('-o "$RUNNER_TEMP/aot-win-x64-v3"', publish_v3)

        self.assertIn("AOT tests (${{ matrix.rid }})", named)
        run = "\n".join(named["AOT tests (${{ matrix.rid }})"][1])
        self.assertIn("if: ${{ !cancelled() && steps.publish.outcome == 'success' }}", run)
        self.assertIn("timeout-minutes: 10", run)
        self.assertIn('"$RUNNER_TEMP/aot-${{ matrix.rid }}/${{ matrix.exe }}"', run)
        self.assertIn("--expect v128 ", run)
        self.assertIn("--minimum-expected-checks", run)
        self.assertIn('--results "$GITHUB_WORKSPACE/test-results/aot/${{ matrix.rid }}/aot.trx"', run)

        self.assertIn("AOT tests (win-x64, x86-64-v3)", named)
        run_v3 = "\n".join(named["AOT tests (win-x64, x86-64-v3)"][1])
        self.assertIn("matrix.rid == 'win-x64'", run_v3)
        self.assertIn("!cancelled()", run_v3)
        self.assertIn("steps.publish-v3.outcome == 'success'", run_v3)
        self.assertIn("timeout-minutes: 10", run_v3)
        self.assertIn('"$RUNNER_TEMP/aot-win-x64-v3/darkraise-aot.exe"', run_v3)
        self.assertIn("--expect v128,v256 ", run_v3)
        self.assertIn("--minimum-expected-checks", run_v3)
        self.assertIn('--results "$GITHUB_WORKSPACE/test-results/aot/win-x64-v3/aot.trx"', run_v3)

        upload = [line.strip() for line in next(s for s in job_steps if "uses: actions/upload-artifact@v4" in "\n".join(s))]
        for line in ("if: always()", "name: aot-${{ matrix.rid }}", "path: test-results/aot", "if-no-files-found: ignore"):
            self.assertIn(line, upload)
        summary = next(t for t in texts if "tools/ci-summary.py" in t)
        self.assertIn("if: always()", summary)
        self.assertIn("continue-on-error: true", summary)
        self.assertIn("--suite aot-${{ matrix.rid }}=", summary)
        self.assertIn("aot-win-x64-v3=", summary)
        shutdown = next(t for t in texts if "dotnet build-server shutdown" in t)
        self.assertIn("if: always()", shutdown)

        positions = [
            texts.index(checkout),
            texts.index(dotnet),
            texts.index(publish),
            texts.index(run),
            texts.index(publish_v3),
            texts.index(run_v3),
            texts.index(summary),
            texts.index(shutdown),
        ]
        self.assertEqual(positions, sorted(positions), positions)

    def test_aot_is_refused_beside_bench_and_fuzz(self):
        ci = read("ci.yml")
        all_jobs = jobs(ci)
        bench = steps(all_jobs["bench"])[0]
        self.assertIn("inputs.aot", "\n".join(bench[:3]))
        self.assertRegex(step_script(bench), r"::error::bench runs alone: unset .*\baot\b")
        fuzz = steps(all_jobs["fuzz"])[0]
        combined = next(line for line in fuzz if line.strip().startswith("COMBINED:"))
        self.assertIn("inputs.aot", combined)
        self.assertRegex(step_script(fuzz), r"::error::fuzz runs alone: unset .*\baot\b")
        group = "\n".join(top_level_block(ci, "concurrency"))
        self.assertIn("${{ inputs.aot }}", group)
        self.assertIn("inputs.references == ''", job_value(all_jobs["aot"], "if"))


class BenchJobTests(unittest.TestCase):
    def setUp(self):
        self.steps = steps(jobs(read("ci.yml"))["bench"])
        self.texts = ["\n".join(step) for step in self.steps]

    def step_with(self, marker):
        found = [step for step, text in zip(self.steps, self.texts) if marker in text]
        self.assertEqual(len(found), 1, marker)
        return found[0]

    def test_bench_rows_input(self):
        inputs = top_level_block(read("ci.yml"), "on")
        text = "\n".join(inputs)
        block = re.search(r"\n      bench_rows:\n((?:        .*\n)+)", text + "\n")
        self.assertIsNotNone(block, text)
        self.assertIn("type: string", block.group(1))
        self.assertIn("default: ''", block.group(1))
        for line in (line for step in self.steps for line in step):
            if "inputs.bench_rows" in line:
                self.assertEqual(line.strip(), "BENCH_ROWS: ${{ inputs.bench_rows }}")
        checkout = next(i for i, text in enumerate(self.texts) if "uses: actions/checkout@v4" in text)
        check = self.steps[checkout + 1]
        self.assertIn("BENCH_ROWS: ${{ inputs.bench_rows }}", [line.strip() for line in check])
        script = step_script(check)
        self.assertIn("^[a-z0-9.*,-]*$", script)
        self.assertIn("exit 1", script)
        for value, ok in (("", True), ("data.*", True), ("png.decode,data.postgres.*", True), ("data.*;rm -rf /", False),
                          ("$(id)", False), ("Data.*", False), ("a b", False)):
            with self.subTest(value):
                proc = subprocess.run(["bash", "-c", script], env={"BENCH_ROWS": value, "PATH": os.environ["PATH"]},
                                      capture_output=True, text=True, timeout=30)
                self.assertEqual(proc.returncode == 0, ok, proc.stdout + proc.stderr)

    def test_bench_servers_steps(self):
        plan = self.step_with("python3 tools/benchmarks/run.py --plan")
        self.assertIn("id: plan", [line.strip() for line in plan])
        up = self.step_with("python3 tools/data/servers.py up")
        up_text = "\n".join(up)
        self.assertIn('--out "$RUNNER_TEMP/servers.json"', up_text)
        self.assertNotIn("--project", up_text)
        self.assertIn("if: steps.plan.outputs.services != ''", [line.strip() for line in up])
        down = self.step_with("python3 tools/data/servers.py down")
        self.assertIn("if: always() && steps.plan.outputs.services != ''", [line.strip() for line in down])
        self.assertIn('--out "$RUNNER_TEMP/servers.json"', "\n".join(down))
        bench = "\n".join(self.step_with("python3 tools/benchmarks/run.py --managed"))
        self.assertIn('--rows "$BENCH_ROWS"', bench)
        self.assertIn('--servers "$RUNNER_TEMP/servers.json"', bench)
        self.assertNotIn("--compose-project", "\n".join(self.texts))


class FuzzJobTests(unittest.TestCase):
    def test_fuzz_job(self):
        body = jobs(read("ci.yml"))["fuzz"]
        self.assertEqual(job_value(body, "if"), FUZZ_IF)
        self.assertEqual(job_value(body, "runs-on"), LINUX_RUNNER)
        self.assertEqual(job_value(body, "timeout-minutes"), "360")

        job_steps = steps(body)
        texts = ["\n".join(step) for step in job_steps]
        first = step_script(job_steps[0])
        self.assertIsNotNone(first, job_steps[0])
        for name in ("inputs.windows", "inputs.macos", "inputs.corpus", "inputs.references", "inputs.bench"):
            self.assertIn(name, texts[0])
        self.assertIn("^[a-z0-9-]+$", first)
        self.assertIn('"$FUZZ"', first)
        self.assertIn('"$FUZZ_MINUTES"', first)
        for bound in ("1", "300"):
            self.assertRegex(first, rf"\$FUZZ_MINUTES\"? -[lg]t {bound}\b")
        self.assertIn("exit 1", [line.strip() for line in first.splitlines()])
        for step in job_steps:
            script = step_script(step)
            if script is not None:
                self.assertNotIn("${{ inputs.", script, step[0])

        # FUZZ_RESOURCE_DIR appears only inside scripts, so no env block of the job or a step sets or clears it.
        script_lines = {line.strip() for step in job_steps for line in (step_script(step) or "").splitlines()}
        for line in body:
            if "FUZZ_RESOURCE_DIR" in line:
                self.assertIn(line.strip(), script_lines, line)

        markers = [
            "tools/ci-tool-check.sh $(python3 tools/fuzz/run.py --tools)",
            'echo "FUZZ_RESOURCE_DIR=$res" >> "$GITHUB_ENV"',
            "python3 tools/lfs-include.py --asset conformance.png",
            "dotnet tool install SharpFuzz.CommandLine --version 2.3.0",
            "dotnet publish tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj -c Release -r linux-x64 --self-contained",
            "python3 tools/fuzz/run.py --target",
            "actions/upload-artifact@v4",
            "pgrep -f",
        ]
        positions = []
        for marker in markers:
            found = [i for i, text in enumerate(texts) if marker in text]
            self.assertTrue(found, marker)
            positions.append(found[0])
        self.assertEqual(positions, sorted(positions), positions)
        self.assertEqual(len(set(positions)), len(positions), positions)
        link = step_script(job_steps[positions[1]])
        self.assertIn("-resource-dir", link)

        fetch = texts[positions[2]]
        self.assertIn(
            'if [ "$FUZZ" = png-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.png)"; fi', fetch
        )
        self.assertIn(
            'if [ "$FUZZ" = jpeg-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.jpeg)"; fi', fetch
        )
        self.assertIn(
            'if [ "$FUZZ" = gif-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.gif)"; fi', fetch
        )
        self.assertNotIn('\n          include="$(python3 tools/lfs-include.py', fetch)
        campaign = texts[positions[5]]
        seeds = [
            'if [ "$FUZZ" = png-decode ]; then seeds=(--seeds tests/assets/verification/conformance/png/cases --seeds tests/assets/verification/fuzz/png-decode/seeds); fi',
            'if [ "$FUZZ" = jpeg-decode ]; then seeds=(--seeds tests/assets/verification/conformance/jpeg/cases); fi',
            'if [ "$FUZZ" = gif-decode ]; then seeds=(--seeds tests/assets/verification/conformance/gif/cases --seeds tests/assets/verification/fuzz/gif-decode/seeds); fi',
        ]
        for line in seeds:
            self.assertIn(line, campaign)
        self.assertIn('"${seeds[@]}"', campaign)
        # Every other target's campaign runs without conformance seeds.
        self.assertEqual(seeds, [line.strip() for line in campaign.splitlines() if "--seeds" in line])
        self.assertIn('--summary "$GITHUB_STEP_SUMMARY"', campaign)
        upload = [line.strip() for line in job_steps[positions[6]]]
        for line in ("if: always()", "name: fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}", "retention-days: 90"):
            self.assertIn(line, upload)
        check = job_steps[positions[7]]
        self.assertIn("if: always()", [line.strip() for line in check])
        check_script = step_script(check)
        self.assertIn("darkraise-fuzz", check_script)
        self.assertIn("exit 1", [line.strip() for line in check_script.splitlines()])
        self.assertFalse(any("spike.sh" in text for text in texts))

class DataFilterTests(unittest.TestCase):
    def test_no_workflow_sets_the_test_filter(self):
        """DARKRAISE_DATA_TESTS narrows a local behaviour run; CI always runs every behaviour test."""
        names = sorted(os.listdir(WORKFLOWS))
        self.assertTrue(names)
        for name in names:
            with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as handle:
                self.assertNotIn("DARKRAISE_DATA_TESTS", handle.read(), name)


class DatabaseServersTests(unittest.TestCase):
    START_IF = "${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}"
    STOP_IF = "${{ always() && inputs.database }}"
    SERVERS_FILE = '--out "$RUNNER_TEMP/data-servers.json"'

    @staticmethod
    def named_steps(body):
        """Map of step name to its position in the job and its lines."""
        prefix = "      - name: "
        return {step[0][len(prefix) :]: (i, step) for i, step in enumerate(steps(body)) if step[0].startswith(prefix)}

    def test_servers_start_after_the_suites_and_always_stop(self):
        portable = read("portable-tests.yml")
        declared = "\n".join(top_level_block(portable, "on"))
        self.assertRegex(
            declared,
            r"\n  workflow_call:\n    inputs:\n(.*\n)*?      database:\s*\n(\s+\w.*\n)*?\s+type: boolean\s*\n\s+default: false",
        )
        self.assertIn("      database: true", jobs(read("ci.yml"))["portable"])
        self.assertIn("      database: true", jobs(read("publish.yml"))["portable"])

        linux = self.named_steps(jobs(portable)["linux"])
        self.assertIn("Start database servers", linux)
        self.assertIn("Stop database servers", linux)
        start_at, start = linux["Start database servers"]
        self.assertIn("        id: data-servers", start)
        self.assertIn(f"        if: {self.START_IF}", start)
        self.assertEqual(
            [line for line in step_script(start).splitlines() if line],
            ["tools/ci-tool-check.sh openssl", f"python3 tools/data/servers.py up {self.SERVERS_FILE}"],
        )
        self.assertGreater(start_at, linux["Test"][0])
        self.assertGreater(start_at, linux["Corpus tests"][0])

        stop_at, stop = linux["Stop database servers"]
        self.assertIn(f"        if: {self.STOP_IF}", stop)
        self.assertIn(f"        run: python3 tools/data/servers.py down {self.SERVERS_FILE}", stop)
        self.assertGreater(stop_at, start_at)

        macos = self.named_steps(jobs(portable)["macos"])
        self.assertNotIn("Start database servers", macos)
        self.assertNotIn("Stop database servers", macos)

    def test_data_tests_run_only_against_started_servers(self):
        portable = read("portable-tests.yml")
        linux = self.named_steps(jobs(portable)["linux"])
        test = "\n".join(linux["Test"][1])
        self.assertIn("""${{ inputs.database && '--filter-not-trait "Category=Database"' || '' }}""", test)
        self.assertIn('--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"', test)
        self.assertIn("--minimum-expected-tests 4000", test)

        self.assertIn("Data tests", linux)
        data_at, data_lines = linux["Data tests"]
        data = "\n".join(data_lines) + "\n"
        self.assertIn("        if: ${{ !cancelled() && steps.data-servers.outcome == 'success' }}", data_lines)
        self.assertGreater(data_at, linux["Start database servers"][0])
        self.assertLess(data_at, linux["Stop database servers"][0])
        self.assertIn('--filter-trait "Category=Database"', data)
        self.assertRegex(data, r"--minimum-expected-tests 238\s")
        self.assertIn("--timeout 600s", data)
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/data"', data)
        self.assertIn("          DARKRAISE_DATA_SERVERS: ${{ runner.temp }}/data-servers.json", data_lines)
        required = [m.group(1) for line in data_lines if (m := re.match(r"^          DARKRAISE_DATA_REQUIRE: (\S+)$", line))]
        self.assertEqual(len(required), 1)
        with open(os.path.join(ROOT, "tools", "data", "compose.yml"), encoding="utf-8") as f:
            services = json.load(f)["services"]
        self.assertEqual(sorted(required[0].split(",")), sorted(services))

        holders = (data_lines, linux["Data tests (NativeAOT)"][1], *windows_server_steps())
        for name in ("portable-tests.yml", "ci.yml"):
            for body in jobs(read(name)).values():
                for step in steps(body):
                    if step not in holders:
                        self.assertNotIn("DARKRAISE_DATA_", "\n".join(step))

        self.assertIn("--suite data=test-results/data", "\n".join(linux["Summary"][1]))
        macos = self.named_steps(jobs(portable)["macos"])
        self.assertNotIn("Category=Database", "\n".join(macos["Test"][1]))


class DataAotStepsTests(unittest.TestCase):
    AOT_IF = "${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-aot.outcome == 'success' }}"
    PUBLISH = (
        "dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
        ' -c Release -r linux-x64 -o "$RUNNER_TEMP/data-aot" -m:2'
    )
    PUBLISH_NONE = (
        "dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
        ' -c Release -r linux-x64 -p:DataDrivers=none -o "$RUNNER_TEMP/data-aot-none" -m:2'
    )
    MAP = "tests/Darkraise.Data.AotTests/obj/Release/net10.0/linux-x64/native/darkraise-data-tests.map.xml"
    NAMES = (
        "Publish the data test app",
        "Publish the data test app without a driver",
        "Data driver selection",
        "Data tests (NativeAOT)",
        "Data runs agree",
    )

    def linux(self):
        return DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["linux"])

    @staticmethod
    def data_variable_lines(step):
        return [line for line in step if "DARKRAISE_DATA_" in line]

    def test_linux_publishes_before_the_servers_start(self):
        linux = self.linux()
        self.assertIn("Publish the data test app", linux)
        at, step = linux["Publish the data test app"]
        self.assertIn("        id: data-aot", step)
        self.assertIn("        if: ${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}", step)
        self.assertGreater(at, linux["Corpus tests"][0])
        self.assertLess(at, linux["Start database servers"][0])
        self.assertEqual(
            step_script(step).splitlines()[:2],
            ["tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", self.PUBLISH],
        )

    def test_linux_publishes_without_a_driver_and_checks_the_maps_before_the_servers_start(self):
        linux = self.linux()
        self.assertIn("Publish the data test app without a driver", linux)
        self.assertIn("Data driver selection", linux)
        default_at, default = linux["Publish the data test app"]
        none_at, none = linux["Publish the data test app without a driver"]
        check_at, check = linux["Data driver selection"]
        self.assertEqual(
            [line for line in step_script(default).splitlines() if line][2:],
            [f'cp {self.MAP} "$RUNNER_TEMP/data-aot.map.xml"'],
        )
        self.assertIn("        id: data-aot-none", none)
        self.assertIn("        if: ${{ !cancelled() && steps.data-aot.outcome == 'success' }}", none)
        self.assertEqual(
            [line for line in step_script(none).splitlines() if line],
            [self.PUBLISH_NONE, f'cp {self.MAP} "$RUNNER_TEMP/data-aot-none.map.xml"'],
        )
        self.assertIn("        if: ${{ !cancelled() && steps.data-aot-none.outcome == 'success' }}", check)
        self.assertEqual(
            " ".join(" ".join(check[check.index("        run: >-") + 1 :]).split()),
            'python3 tools/data/map_check.py --default "$RUNNER_TEMP/data-aot.map.xml"'
            ' --none "$RUNNER_TEMP/data-aot-none.map.xml"'
            ' --default-binary "$RUNNER_TEMP/data-aot/darkraise-data-tests"'
            ' --none-binary "$RUNNER_TEMP/data-aot-none/darkraise-data-tests"',
        )
        self.assertEqual([default_at + 1, default_at + 2], [none_at, check_at])
        self.assertLess(check_at, linux["Start database servers"][0])

    def test_openssl_is_checked_before_every_server_start(self):
        found = 0
        for name in ("portable-tests.yml", "ci.yml", "publish.yml"):
            for body in jobs(read(name)).values():
                for step in steps(body):
                    lines = [line.strip() for line in step_script(step).splitlines()] if step_script(step) else []
                    ups = [i for i, line in enumerate(lines) if "tools/data/servers.py up" in line]
                    for up in ups:
                        found += 1
                        self.assertIn("tools/ci-tool-check.sh openssl", lines[:up], f"{name}: {step[0]}")
        self.assertEqual(2, found)

    def test_linux_runs_the_app_against_the_same_servers(self):
        linux = self.linux()
        self.assertIn("Data tests (NativeAOT)", linux)
        at, step = linux["Data tests (NativeAOT)"]
        text = "\n".join(step)
        self.assertGreater(at, linux["Data tests"][0])
        self.assertLess(at, linux["Stop database servers"][0])
        self.assertIn(f"        if: {self.AOT_IF}", step)
        self.assertIn("        timeout-minutes: 10", step)
        self.assertRegex(text, r"--minimum-expected-tests 238(\s|$)")
        self.assertIn('--results "$GITHUB_WORKSPACE/test-results/data-aot/data-aot.trx"', text)
        for body in jobs(read("portable-tests.yml")).values():
            for other in steps(body):
                if other != step:
                    self.assertNotRegex("\n".join(other), r"test-results/data-aot/[\w.]")

        data = linux["Data tests"][1]
        self.assertEqual(self.data_variable_lines(data), self.data_variable_lines(step))
        required = [m.group(1) for line in step if (m := re.match(r"^          DARKRAISE_DATA_REQUIRE: (\S+)$", line))]
        with open(os.path.join(ROOT, "tools", "data", "compose.yml"), encoding="utf-8") as f:
            services = json.load(f)["services"]
        self.assertEqual(len(required), 1)
        self.assertEqual(sorted(required[0].split(",")), sorted(services))

        for name in ("portable-tests.yml", "ci.yml", "publish.yml"):
            for body in jobs(read(name)).values():
                for other in steps(body):
                    if other not in (data, step, *windows_server_steps()):
                        self.assertNotIn("DARKRAISE_DATA_", "\n".join(other), name)

    def test_the_runs_are_compared_and_the_summary_follows_the_publish_step(self):
        linux = self.linux()
        self.assertIn("Data runs agree", linux)
        at, step = linux["Data runs agree"]
        self.assertEqual(at, linux["Data tests (NativeAOT)"][0] + 1)
        self.assertIn(f"        if: {self.AOT_IF}", step)
        self.assertIn(
            "        run: python3 tools/ci-summary.py --same-counts data=test-results/data data-aot=test-results/data-aot",
            step,
        )
        summary = [line.strip() for line in linux["Summary"][1]]
        self.assertIn(
            'if [ "${{ steps.data-aot.outcome }}" = "success" ]; then suites+=(--suite data-aot=test-results/data-aot); fi',
            summary,
        )
        self.assertFalse([line for line in summary if "-d test-results/data-aot" in line], summary)
        macos = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["macos"])
        for name in self.NAMES:
            self.assertNotIn(name, macos)

    def test_windows_publishes_and_starts_the_app_with_no_server(self):
        body = jobs(read("ci.yml"))["windows"]
        windows = DatabaseServersTests.named_steps(body)
        self.assertIn("Publish the data test app", windows)
        self.assertIn("Data test app (no server)", windows)
        publish_at, publish = windows["Publish the data test app"]
        run_at, run = windows["Data test app (no server)"]
        self.assertGreater(publish_at, windows["Imaging editor tests"][0])
        self.assertLess(publish_at, run_at)
        self.assertLess(run_at, windows["Summary"][0])
        self.assertIn("        id: data-aot", publish)
        self.assertIn("        if: ${{ !cancelled() && steps.build.outcome == 'success' }}", publish)
        self.assertTrue([line for line in publish if line.startswith("        run:") and "-r win-x64" in line], publish)
        self.assertIn("        if: ${{ !cancelled() && steps.data-aot.outcome == 'success' }}", run)
        self.assertIn("        timeout-minutes: 10", run)
        run_lines = [line for line in run if line.startswith("        run:")]
        self.assertEqual(len(run_lines), 1)
        self.assertIn("darkraise-data-tests.exe", run_lines[0])
        self.assertIn("--results", run_lines[0])
        self.assertRegex(run_lines[0], r"--minimum-expected-tests 11(\s|'|$)")
        for step in steps(body):
            self.assertNotIn("DARKRAISE_DATA_", "\n".join(step))
            if step[0] == "      - name: Data test app (no server)":
                break
        self.assertIn("--suite data-aot-no-server=", "\n".join(windows["Summary"][1]))


class FrameworkTestsStepsTests(unittest.TestCase):
    DLL = "tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll"
    MINIMUM = re.compile(r"--minimum-expected-tests (\d+)")
    # Skipped tests do not count toward the minimum, so it leaves out every test that can skip.
    FILTER = "--not-trait Category=Timing --not-trait Category=RemoteServer --minimum-expected-tests 4227"
    JIT = "dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build"

    @staticmethod
    def named(job, name="portable-tests.yml"):
        return DatabaseServersTests.named_steps(jobs(read(name))[job])

    def text(self, steps_by_name, name):
        self.assertIn(name, steps_by_name)
        return "\n".join(steps_by_name[name][1])

    def minimum(self, text):
        found = self.MINIMUM.findall(text)
        self.assertEqual(len(found), 1, text)
        return found[0]

    @staticmethod
    def flat(text):
        return " ".join(line.strip().rstrip("\\").strip() for line in text.splitlines())

    def jit_line(self, text, results):
        self.assertIn(self.JIT, text)
        # The platform app exits 5 on an MSBuild switch after dotnet test's own options.
        self.assertNotRegex(text[text.index("dotnet test") :], r"\s-(m|p):")
        command = self.flat(text)
        self.assertIn(f'--results-directory "$GITHUB_WORKSPACE/test-results/{results}"', command)
        return command

    def test_pool_builds_runs_publishes_and_compares_the_framework_tests(self):
        linux = self.named("linux")
        order = [
            "Build the framework tests",
            "Framework tests (JIT)",
            "Publish the framework tests",
            "Framework tests (linux-x64)",
            "Framework runs agree",
        ]
        positions = [linux[name][0] for name in order if name in linux]
        self.assertEqual(len(positions), len(order), sorted(linux))
        self.assertEqual(positions, sorted(positions))
        self.assertGreater(positions[0], linux["AOT tests (linux-x64)"][0])
        self.assertLess(positions[-1], linux["Publish the data test app"][0])

        build = self.text(linux, "Build the framework tests")
        self.assertIn("        id: core-tests", build)
        self.assertIn("if: ${{ !cancelled() && steps.build.outcome == 'success' }}", build)
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2", build)

        jit = self.text(linux, "Framework tests (JIT)")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests.outcome == 'success' }}", jit)
        command = self.jit_line(jit, "core-tests")
        self.assertIn(self.FILTER, command)
        self.assertIn("--report-trx --report-trx-filename core-tests.trx", command)
        self.assertIn('--journal "$RUNNER_TEMP/core-tests.journal"', command)
        self.assertIn(f'dotnet {self.DLL} --list-tests json > "$RUNNER_TEMP/core-tests.list.json"', jit)

        publish = self.text(linux, "Publish the framework tests")
        self.assertIn("        id: core-tests-aot", publish)
        self.assertIn("        timeout-minutes: 15", publish)
        self.assertIn("if: ${{ !cancelled() && steps.core-tests.outcome == 'success' }}", publish)
        self.assertIn(
            'dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64'
            ' -o "$RUNNER_TEMP/core-tests-aot" -m:2',
            publish,
        )

        native = self.text(linux, "Framework tests (linux-x64)")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests-aot.outcome == 'success' }}", native)
        self.assertIn("        timeout-minutes: 10", native)
        self.assertIn('"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests"', native)
        native_command = self.flat(native)
        self.assertIn(
            f'"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests" {self.FILTER}'
            ' --results-directory "$GITHUB_WORKSPACE/test-results/core-tests-aot"'
            ' --report-trx --report-trx-filename core-tests-aot.trx --journal "$RUNNER_TEMP/core-tests-aot.journal"',
            native_command,
        )
        self.assertIn(
            '"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests" --list-tests json > "$RUNNER_TEMP/core-tests-aot.list.json"',
            native,
        )
        self.assertEqual(self.minimum(jit), self.minimum(native))

        agree = self.text(linux, "Framework runs agree")
        self.assertIn("!cancelled()", agree)
        self.assertIn("steps.core-tests.outcome == 'success'", agree)
        self.assertIn("steps.core-tests-aot.outcome == 'success'", agree)
        self.assertIn(
            "python3 tools/ci-summary.py --same-counts core-tests=test-results/core-tests"
            " core-tests-aot=test-results/core-tests-aot",
            agree,
        )
        self.assertIn(
            'python3 tools/ci-list-uids.py "$RUNNER_TEMP/core-tests.list.json" "$RUNNER_TEMP/core-tests-aot.list.json"',
            agree,
        )
        self.assertNotIn("cmp ", agree)

    def test_the_pool_measures_coverage_outside_the_compared_runs(self):
        linux = self.named("linux")
        self.assertIn("Framework coverage", linux)
        at = linux["Framework coverage"][0]
        self.assertGreater(at, linux["Framework runs agree"][0])
        self.assertLess(at, linux["Rebuild reports from journals"][0])
        coverage = self.text(linux, "Framework coverage")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests.outcome == 'success' }}", coverage)
        command = self.jit_line(coverage, "core-tests-coverage")
        self.assertIn("--coverage --coverage-output-format cobertura --coverage-output core-tests.cobertura.xml", command)
        self.assertNotIn("--report-trx", command)
        self.assertIn(self.FILTER, command)
        self.assertEqual(self.minimum(coverage), self.minimum(self.text(linux, "Framework tests (JIT)")))
        self.assertIn(
            "grep -q 'src/Darkraise/' \"$GITHUB_WORKSPACE/test-results/core-tests-coverage/core-tests.cobertura.xml\"",
            coverage,
        )
        for name in ("portable-tests.yml", "ci.yml"):
            for job, body in jobs(read(name)).items():
                for step_name, (_, step) in DatabaseServersTests.named_steps(body).items():
                    if (name, job, step_name) != ("portable-tests.yml", "linux", "Framework coverage"):
                        self.assertNotIn("--coverage", "\n".join(step), f"{name} {job} {step_name}")

    EMPTY_TRX = "<TestRun><Results /></TestRun>"
    PASSED_TRX = '<TestRun><Results><UnitTestResult testName="t" outcome="Passed" /></Results></TestRun>'

    def rebuilt(self, script, reports, stubs=()):
        """Run a rebuild step over (journal, report, content) triples, with no report written where content is
        None, and return the arguments of every stubbed host it started: dotnet, and each stub under RUNNER_TEMP."""
        self.assertNotIn("${{", script)
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root)
        bin_dir, temp = os.path.join(root, "bin"), os.path.join(root, "runner")
        os.makedirs(bin_dir)
        os.makedirs(temp)
        calls = os.path.join(root, "calls")
        for stub in [os.path.join(bin_dir, "dotnet")] + [os.path.join(temp, stub) for stub in stubs]:
            os.makedirs(os.path.dirname(stub), exist_ok=True)
            with open(stub, "w", encoding="utf-8") as handle:
                handle.write(f'#!/bin/sh\nprintf "%s\\n" "$*" >> "{calls}"\n')
            os.chmod(stub, 0o755)
        for journal, report, content in reports:
            journal = os.path.join(root, journal.replace("$RUNNER_TEMP", "runner"))
            os.makedirs(os.path.dirname(journal), exist_ok=True)
            open(journal, "w", encoding="utf-8").close()
            if content is not None:
                os.makedirs(os.path.join(root, os.path.dirname(report)), exist_ok=True)
                with open(os.path.join(root, report), "w", encoding="utf-8") as handle:
                    handle.write(content)
        env = dict(os.environ, PATH=bin_dir + os.pathsep + os.environ["PATH"], RUNNER_TEMP=temp)
        result = subprocess.run(["bash", "-c", script], cwd=root, env=env, capture_output=True, text=True, timeout=60)
        self.assertEqual(0, result.returncode, result.stderr)
        if not os.path.exists(calls):
            return ""
        with open(calls, encoding="utf-8") as handle:
            return handle.read()

    def test_the_rebuild_treats_a_report_with_no_result_as_missing(self):
        # Under the platform a crashed test host leaves an empty TRX at the report path, so a guard on the file's
        # existence alone would never rebuild it.
        rebuilt = self.rebuilt(
            step_script(self.named("linux")["Rebuild reports from journals"][1]),
            [
                ("$RUNNER_TEMP/core-tests.journal", "test-results/core-tests/core-tests.trx", self.EMPTY_TRX),
                ("$RUNNER_TEMP/core-tests-aot.journal", "test-results/core-tests-aot/core-tests-aot.trx", self.PASSED_TRX),
                ("test-results/aot/aot.trx.journal", "test-results/aot/aot.trx", None),
            ],
        )
        self.assertIn("--results test-results/core-tests/core-tests.trx", rebuilt)
        self.assertIn("--results test-results/aot/aot.trx", rebuilt)
        self.assertNotIn("core-tests-aot.trx", rebuilt)

    def test_the_macos_rebuild_treats_a_report_with_no_result_as_missing(self):
        script = step_script(self.named("macos")["Rebuild reports from journals"][1])
        empty = self.rebuilt(
            script, [("$RUNNER_TEMP/core-tests.journal", "test-results/core-tests/core-tests.trx", self.EMPTY_TRX)]
        )
        passed = self.rebuilt(
            script, [("$RUNNER_TEMP/core-tests.journal", "test-results/core-tests/core-tests.trx", self.PASSED_TRX)]
        )
        self.assertIn("--report-from", empty)
        self.assertIn("--results test-results/core-tests/core-tests.trx", empty)
        self.assertEqual("", passed)

    def test_the_aot_leg_rebuild_treats_a_report_with_no_result_as_missing(self):
        script = step_script(self.named("aot", "ci.yml")["Rebuild reports from journals"][1])
        for expression, value in (
            ("${{ steps.core-tests-publish.outcome }}", "success"),
            ("${{ matrix.rid }}", "linux-arm64"),
            ("${{ matrix.tests_exe }}", "darkraise-core-tests"),
        ):
            script = script.replace(expression, value)
        rebuilt = self.rebuilt(
            script,
            [
                (
                    "$RUNNER_TEMP/core-tests-aot-linux-arm64.journal",
                    "test-results/core-tests-aot/linux-arm64/core-tests-aot.trx",
                    self.EMPTY_TRX,
                ),
                ("test-results/aot/linux-arm64/aot.trx.journal", "test-results/aot/linux-arm64/aot.trx", self.PASSED_TRX),
            ],
            stubs=["core-tests-linux-arm64/darkraise-core-tests"],
        )
        # One call, through the published binary rather than `dotnet run`, for the report with no result only.
        self.assertEqual(1, len(rebuilt.splitlines()), rebuilt)
        self.assertTrue(rebuilt.startswith("--report-from "), rebuilt)
        self.assertIn("--results test-results/core-tests-aot/linux-arm64/core-tests-aot.trx", rebuilt)

    def test_a_crashed_run_gets_its_report_from_the_journal(self):
        linux = self.named("linux")
        self.assertIn("Rebuild reports from journals", linux)
        at, step = linux["Rebuild reports from journals"]
        self.assertGreater(at, linux["Framework runs agree"][0])
        self.assertIn("        if: ${{ !cancelled() && steps.core-tests.outcome == 'success' }}", step)
        self.assertNotIn("continue-on-error", "\n".join(step))
        script = step_script(step)
        for journal, report in (
            ("test-results/aot/aot.trx.journal", "test-results/aot/aot.trx"),
            ("test-results/aot-v3/aot.trx.journal", "test-results/aot-v3/aot.trx"),
            ("$RUNNER_TEMP/core-tests.journal", "test-results/core-tests/core-tests.trx"),
            ("$RUNNER_TEMP/core-tests-aot.journal", "test-results/core-tests-aot/core-tests-aot.trx"),
        ):
            self.assertIn(f'"{journal}"', script)
            self.assertIn(f'"{report}"', script)
        self.assertIn(self.DLL, script)
        self.assertIn('--report-from "$journal" --results "$report" || true', script)
        self.assertIn('[ -f "$journal" ] && ! grep -qs \'<UnitTestResult \' "$report"', script)
        for line in script.splitlines():
            if "--report-from" in line:
                self.assertTrue(line.rstrip().endswith("|| true"), line)

        self.assertGreater(linux["Summary"][0], at)
        summary = step_script(linux["Summary"][1])
        # A suite whose host was built is listed even with no report, so the table shows it as `no results`.
        for suite in ("core-tests", "core-tests-aot"):
            self.assertIn(
                f'if [ "${{{{ steps.{suite}.outcome }}}}" = success ]; then'
                f" suites+=(--suite {suite}=test-results/{suite}); fi",
                summary,
            )

    def test_macos_runs_the_framework_tests_under_the_jit(self):
        macos = self.named("macos")
        build = self.text(macos, "Build the framework tests")
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2", build)
        self.assertIn("!cancelled()", build)
        jit = self.text(macos, "Framework tests (JIT)")
        self.assertIn("steps.core-tests.outcome == 'success'", jit)
        command = self.jit_line(jit, "core-tests")
        self.assertIn(self.FILTER, command)
        self.assertIn("--report-trx --report-trx-filename core-tests.trx", command)
        self.assertIn('--journal "$RUNNER_TEMP/core-tests.journal"', command)
        self.assertEqual(self.minimum(jit), self.minimum(self.text(self.named("linux"), "Framework tests (JIT)")))
        rebuild = self.text(macos, "Rebuild reports from journals")
        self.assertIn("steps.core-tests.outcome == 'success'", rebuild)
        self.assertIn('journal="$RUNNER_TEMP/core-tests.journal" report="test-results/core-tests/core-tests.trx"', rebuild)
        self.assertIn(f'{self.DLL} --report-from "$journal" --results "$report" || true', rebuild)
        self.assertLess(macos["Framework tests (JIT)"][0], macos["Rebuild reports from journals"][0])
        self.assertLess(macos["Rebuild reports from journals"][0], macos["Summary"][0])
        self.assertIn(
            'if [ "${{ steps.core-tests.outcome }}" = success ]; then suites+=(--suite core-tests=test-results/core-tests); fi',
            self.text(macos, "Summary"),
        )

    def test_aot_dispatch_legs_publish_and_run_the_framework_tests(self):
        body = jobs(read("ci.yml"))["aot"]
        legs = re.findall(r"- rid: (\S+)\n(?:\s+\w+: \S+\n)*?\s+tests_exe: (\S+)", "\n".join(body) + "\n")
        self.assertEqual(
            legs,
            [
                ("win-x64", "darkraise-core-tests.exe"),
                ("linux-arm64", "darkraise-core-tests"),
                ("osx-arm64", "darkraise-core-tests"),
            ],
        )
        named = DatabaseServersTests.named_steps(body)
        upload = next(i for i, step in enumerate(steps(body)) if "uses: actions/upload-artifact@v4" in "\n".join(step))
        order = ["Publish the framework tests", "Framework tests (${{ matrix.rid }})", "Rebuild reports from journals"]
        positions = [named[name][0] for name in order if name in named]
        self.assertEqual(len(positions), len(order), sorted(named))
        self.assertEqual(positions, sorted(positions))
        self.assertGreater(positions[0], named["AOT tests (win-x64, x86-64-v3)"][0])
        self.assertLess(positions[-1], upload)
        for name in order:
            self.assertIn("        shell: bash", named[name][1], name)

        publish = self.text(named, "Publish the framework tests")
        self.assertIn("        id: core-tests-publish", publish)
        self.assertIn("        timeout-minutes: 15", publish)
        self.assertIn("!cancelled()", publish)
        self.assertIn(
            "dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r ${{ matrix.rid }}"
            ' -o "$RUNNER_TEMP/core-tests-${{ matrix.rid }}" -m:2',
            publish,
        )

        run = self.text(named, "Framework tests (${{ matrix.rid }})")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests-publish.outcome == 'success' }}", run)
        self.assertIn("        timeout-minutes: 10", run)
        self.assertIn('"$RUNNER_TEMP/core-tests-${{ matrix.rid }}/${{ matrix.tests_exe }}"', run)
        self.assertIn(
            f'"$RUNNER_TEMP/core-tests-${{{{ matrix.rid }}}}/${{{{ matrix.tests_exe }}}}" {self.FILTER}'
            ' --results-directory "$GITHUB_WORKSPACE/test-results/core-tests-aot/${{ matrix.rid }}"'
            " --report-trx --report-trx-filename core-tests-aot.trx"
            ' --journal "$RUNNER_TEMP/core-tests-aot-${{ matrix.rid }}.journal"',
            self.flat(run),
        )
        self.assertEqual(self.minimum(run), self.minimum(self.text(self.named("linux"), "Framework tests (JIT)")))

        # The check app's journals are rebuilt even when the framework publish failed, by the JIT host.
        rebuild = self.text(named, "Rebuild reports from journals")
        self.assertIn("        if: ${{ !cancelled() }}\n", rebuild)
        self.assertIn('if [ "${{ steps.core-tests-publish.outcome }}" = success ]; then', rebuild)
        self.assertIn('"$RUNNER_TEMP/core-tests-${{ matrix.rid }}/${{ matrix.tests_exe }}" "$@"', rebuild)
        self.assertIn('dotnet run --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -- "$@"', rebuild)
        self.assertIn('rebuild --report-from "$journal" --results "$report" || true', rebuild)

        framework_upload = self.text(named, "Upload framework test results")
        self.assertIn("        if: always()", framework_upload)
        self.assertIn("name: core-tests-aot-${{ matrix.rid }}", framework_upload)
        self.assertIn("path: test-results/core-tests-aot", framework_upload)
        self.assertIn(
            'if [ "${{ steps.core-tests-publish.outcome }}" = success ]; then suites+=(--suite core-tests-aot-',
            self.text(named, "Summary"),
        )

    def test_the_windows_job_runs_both_core_hosts(self):
        windows = self.named("windows", "ci.yml")
        core = self.text(windows, "Core tests")
        self.assertIn("tools/test.sh --project core", core)
        self.assertIn('--trx "$GITHUB_WORKSPACE/test-results/core"', core)
        self.assertIn('--suite core="$GITHUB_WORKSPACE/test-results/core"', self.text(windows, "Summary"))


class RemoteServersTests(unittest.TestCase):
    STEP_IF = "${{ !cancelled() && inputs.remote && steps.build.outcome == 'success' }}"
    SERVERS_FILE = '--out "$RUNNER_TEMP/remote-servers.json"'
    # Each server-holding step with its cache: the step's id and script, then the restore step's name and id, the save
    # step's name, the cached path and the hashFiles expression of the key.
    CACHED = (
        (
            "Remote tools",
            "remote-tools",
            'python3 tools/remote/audit.py tools --dir "$RUNNER_TEMP/remote-tools"',
            ("Restore remote tools", "remote-tools-cache", "Save remote tools"),
            "${{ runner.temp }}/remote-tools",
            "hashFiles('tools/remote/tools.json')",
        ),
        (
            "Start remote servers",
            "remote-servers",
            f'python3 tools/remote/servers.py up {SERVERS_FILE} --image-cache "$RUNNER_TEMP/remote-images"',
            ("Restore remote images", "remote-images-cache", "Save remote images"),
            "${{ runner.temp }}/remote-images",
            "hashFiles('tools/remote/images/**', 'tools/remote/compose.yml')",
        ),
    )

    @staticmethod
    def run_lines(step):
        """The non-empty lines of a step's script, whether it is a `run: |` block or a one-line `run:`."""
        script = step_script(step)
        if script is not None:
            return [line for line in script.splitlines() if line]
        return [m.group(1) for line in step if (m := re.match(r"^        run: (.+)$", line))]

    @staticmethod
    def value(step, key):
        """The value of a key of the step itself, or None."""
        for line in step:
            m = re.match(rf"^      (?:- |  ){re.escape(key)}:\s*(.*)$", line)
            if m:
                return m.group(1).strip()
        return None

    @staticmethod
    def with_value(step, key):
        """The value of a key of the step's `with:` block, or None."""
        for line in step:
            m = re.match(rf"^          {re.escape(key)}:\s*(.*)$", line)
            if m:
                return m.group(1).strip()
        return None

    def test_remote_runs_only_on_remote_refs(self):
        declared = "\n".join(top_level_block(read("portable-tests.yml"), "on"))
        self.assertRegex(
            declared,
            r"\n  workflow_call:\n    inputs:\n(.*\n)*?      remote:\s*\n(\s+\w.*\n)*?\s+type: boolean\s*\n\s+default: false",
        )
        self.assertIn("      remote: ${{ startsWith(github.ref_name, 'feat/remote') }}", jobs(read("ci.yml"))["portable"])
        self.assertEqual([line for line in read("publish.yml") if re.match(r"^\s+remote:", line)], [])

    def test_first_remote_steps(self):
        portable = read("portable-tests.yml")
        linux = DatabaseServersTests.named_steps(jobs(portable)["linux"])
        build_at, test_at = linux["Build"][0], linux["Test"][0]

        last_save_at = None
        for name, step_id, script, (restore_name, restore_id, save_name), path, key_hash in self.CACHED:
            self.assertIn(name, linux)
            at, step = linux[name]
            self.assertIn(f"        id: {step_id}", step)
            self.assertIn(f"        if: {self.STEP_IF}", step)
            self.assertEqual(self.run_lines(step), [script])

            restore_at, restore = linux[restore_name]
            save_at, save = linux[save_name]
            self.assertEqual((restore_at, save_at), (at - 1, at + 1))
            self.assertGreater(restore_at, build_at)
            self.assertLess(save_at, test_at)

            self.assertEqual(self.value(restore, "uses"), "actions/cache/restore@v4")
            self.assertIn(f"        id: {restore_id}", restore)
            self.assertIn(f"        if: {self.STEP_IF}", restore)
            self.assertEqual(self.value(save, "uses"), "actions/cache/save@v4")
            self.assertIn(
                f"        if: ${{{{ !cancelled() && steps.{step_id}.outcome == 'success'"
                f" && steps.{restore_id}.outputs.cache-hit != 'true' }}}}",
                save,
            )
            for cache in (restore, save):
                self.assertEqual(self.with_value(cache, "path"), path)
                self.assertIn(key_hash, self.with_value(cache, "key"))
            self.assertEqual(self.with_value(restore, "key"), self.with_value(save, "key"))
            last_save_at = save_at

        offers_at, offers = linux["Remote offers"]
        self.assertGreater(offers_at, last_save_at)
        self.assertIn(
            "        if: ${{ !cancelled() && steps.remote-servers.outcome == 'success'"
            " && steps.remote-tools.outcome == 'success' }}",
            offers,
        )
        self.assertEqual(
            self.run_lines(offers),
            [
                'python3 tools/remote/audit.py offers --servers "$RUNNER_TEMP/remote-servers.json"'
                ' --tools "$RUNNER_TEMP/remote-tools" --scanned "$RUNNER_TEMP/remote-offers.json"'
            ],
        )

        upload_at, upload = linux["Upload remote offers"]
        self.assertGreater(upload_at, offers_at)
        self.assertEqual(self.value(upload, "uses"), "actions/upload-artifact@v4")
        self.assertIn("        if: ${{ !cancelled() && steps.remote-servers.outcome == 'success' }}", upload)
        self.assertEqual(self.with_value(upload, "name"), "remote-offers")
        self.assertEqual(self.with_value(upload, "path"), "${{ runner.temp }}/remote-offers.json*")
        self.assertEqual(self.with_value(upload, "retention-days"), "7")

        stop_at, stop = linux["Stop remote servers"]
        self.assertIn("        if: ${{ always() && inputs.remote }}", stop)
        self.assertEqual(self.run_lines(stop), [f"python3 tools/remote/servers.py down {self.SERVERS_FILE}"])
        self.assertGreater(stop_at, upload_at)
        self.assertGreater(stop_at, linux["Framework runs agree"][0])
        self.assertLess(stop_at, linux["Summary"][0])

        macos = "\n".join(jobs(portable)["macos"])
        self.assertNotIn("tools/remote/", macos)

    REMOTE_IDS = "openssh-10.6,openssh-8.9,dropbear-2026.94"
    REMOTE_FILTER = "--trait Category=RemoteServer --minimum-expected-tests 4"
    CORE_HOST = re.compile(r"darkraise-core-tests|Darkraise\.Core\.Tests|core-tests-\$\{\{ matrix\.rid \}\}")

    def test_remote_tests_run_on_both_hosts(self):
        linux = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["linux"])
        agree_at = linux["Framework runs agree"][0]
        with open(os.path.join(ROOT, "tools", "remote", "compose.yml"), encoding="utf-8") as f:
            compose = json.load(f)
        self.assertEqual(sorted(self.REMOTE_IDS.split(",")), sorted(compose["services"]))

        jit_at, jit = linux["Remote tests (JIT)"]
        self.assertGreater(jit_at, agree_at)
        self.assertIn(
            "        if: ${{ !cancelled() && steps.remote-servers.outcome == 'success'"
            " && steps.core-tests.outcome == 'success' }}",
            jit,
        )
        jit_command = FrameworkTestsStepsTests.flat("\n".join(self.run_lines(jit)))
        self.assertIn(
            "dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build "
            + self.REMOTE_FILTER,
            jit_command,
        )
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/remote"', jit_command)
        self.assertIn('--journal "$RUNNER_TEMP/remote.journal"', jit_command)

        native_at, native = linux["Remote tests (linux-x64)"]
        self.assertGreater(native_at, jit_at)
        self.assertIn(
            "        if: ${{ !cancelled() && steps.remote-servers.outcome == 'success'"
            " && steps.core-tests-aot.outcome == 'success' }}",
            native,
        )
        native_command = FrameworkTestsStepsTests.flat("\n".join(self.run_lines(native)))
        self.assertIn('"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests" ' + self.REMOTE_FILTER, native_command)
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/remote-aot"', native_command)
        self.assertIn('--journal "$RUNNER_TEMP/remote-aot.journal"', native_command)
        self.assertLess(native_at, linux["Stop remote servers"][0])

        for step in (jit, native):
            self.assertIn("          DARKRAISE_REMOTE_SERVERS: ${{ runner.temp }}/remote-servers.json", step)
            self.assertIn(f"          DARKRAISE_REMOTE_REQUIRE: {self.REMOTE_IDS}", step)
            # TestingPlatformToolingAcceptance reads one floor from every line naming the core tests and a minimum.
            for line in step:
                self.assertFalse(
                    self.CORE_HOST.search(line) and "--minimum-expected-tests" in line, f"one line holds both: {line}"
                )
        setters = []
        for name in ("portable-tests.yml", "ci.yml", "publish.yml"):
            for job, body in jobs(read(name)).items():
                for step_name, (_, step) in DatabaseServersTests.named_steps(body).items():
                    if any(re.search(r"\bDARKRAISE_REMOTE_(SERVERS|REQUIRE)\b", line) for line in step):
                        setters.append((name, job, step_name))
        self.assertEqual(
            setters,
            [("portable-tests.yml", "linux", "Remote tests (JIT)"), ("portable-tests.yml", "linux", "Remote tests (linux-x64)")],
        )

    def test_remote_runs_agree_and_summary(self):
        linux = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["linux"])
        agree_at, agree = linux["Remote runs agree"]
        self.assertGreater(agree_at, linux["Remote tests (linux-x64)"][0])
        self.assertIn(
            "        if: ${{ !cancelled() && steps.remote-servers.outcome == 'success'"
            " && steps.core-tests.outcome == 'success' && steps.core-tests-aot.outcome == 'success' }}",
            agree,
        )
        self.assertEqual(
            self.run_lines(agree),
            ["python3 tools/ci-summary.py --same-counts remote=test-results/remote remote-aot=test-results/remote-aot"],
        )
        summary = "\n".join(linux["Summary"][1])
        for suite in ("remote", "remote-aot"):
            self.assertIn(
                f"if [ -d test-results/{suite} ]; then suites+=(--suite {suite}=test-results/{suite}); fi", summary
            )

    def test_framework_steps_leave_the_trait_out(self):
        portable = jobs(read("portable-tests.yml"))
        linux = DatabaseServersTests.named_steps(portable["linux"])
        macos = DatabaseServersTests.named_steps(portable["macos"])
        legs = DatabaseServersTests.named_steps(jobs(read("ci.yml"))["aot"])
        framework = {
            ("linux", "Framework tests (JIT)"): (linux["Framework tests (JIT)"][1], "$RUNNER_TEMP/core-tests.journal"),
            ("linux", "Framework tests (linux-x64)"): (
                linux["Framework tests (linux-x64)"][1],
                "$RUNNER_TEMP/core-tests-aot.journal",
            ),
            ("linux", "Framework coverage"): (linux["Framework coverage"][1], None),
            ("macos", "Framework tests (JIT)"): (macos["Framework tests (JIT)"][1], "$RUNNER_TEMP/core-tests.journal"),
            ("aot", "Framework tests (${{ matrix.rid }})"): (
                legs["Framework tests (${{ matrix.rid }})"][1],
                "$RUNNER_TEMP/core-tests-aot-${{ matrix.rid }}.journal",
            ),
        }
        minimums = set()
        for key, (step, journal) in framework.items():
            command = FrameworkTestsStepsTests.flat("\n".join(self.run_lines(step)))
            self.assertIn("--not-trait Category=RemoteServer", command, key)
            minimums.update(FrameworkTestsStepsTests.MINIMUM.findall(command))
            if journal is None:
                continue
            self.assertIn(f'--journal "{journal}" || status=$?', command, key)
            # The line is printed whether or not the tests passed; the step still ends with the tests' status.
            self.assertEqual(
                [line.strip() for line in self.run_lines(step)[-2:]],
                [f"grep -h 'platform: MLKem.IsSupported=' \"{journal}\"", 'exit "${status:-0}"'],
                key,
            )
        self.assertEqual(len(minimums), 1, minimums)
        self.assertGreater(int(minimums.pop()), 4152)

        allowed = {("linux", "Remote tests (JIT)"), ("linux", "Remote tests (linux-x64)")} | set(framework)
        for name in ("portable-tests.yml", "ci.yml"):
            for job, body in jobs(read(name)).items():
                for step_name, (_, step) in DatabaseServersTests.named_steps(body).items():
                    text = "\n".join(step)
                    if self.CORE_HOST.search(text) and "--minimum-expected-tests" in text:
                        self.assertIn((job, step_name), allowed, f"{name} {job} {step_name}")

    def test_client_audit_step(self):
        linux = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["linux"])
        audit_at, audit = linux["Remote client audit"]
        self.assertGreater(audit_at, linux["Remote tools"][0])
        self.assertIn("        if: ${{ !cancelled() && steps.remote-tools.outcome == 'success' }}", audit)
        self.assertEqual(
            self.run_lines(audit),
            [
                'python3 tools/remote/audit.py client --tools "$RUNNER_TEMP/remote-tools"'
                ' --report "$RUNNER_TEMP/remote-client-audit.txt"'
                " -- ssh -F none -p {port} -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null"
                " 127.0.0.1"
            ],
        )
        upload_at, upload = linux["Upload remote client audit"]
        self.assertGreater(upload_at, audit_at)
        self.assertEqual(self.value(upload, "uses"), "actions/upload-artifact@v4")
        self.assertIn("        if: ${{ !cancelled() && steps.remote-tools.outcome == 'success' }}", upload)
        self.assertEqual(self.with_value(upload, "name"), "remote-client-audit")
        self.assertEqual(self.with_value(upload, "path"), "${{ runner.temp }}/remote-client-audit.txt")
        self.assertEqual(self.with_value(upload, "retention-days"), "7")


    def test_the_core_suite_runs_after_a_red_remote_step(self):
        linux = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["linux"])
        self.assertIn("        if: ${{ !cancelled() && steps.build.outcome == 'success' }}", linux["Test"][1])


if __name__ == "__main__":
    unittest.main()
