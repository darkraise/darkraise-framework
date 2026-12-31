import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import textwrap
import unittest

# CapturesJobTests imports its neighbours by bare name, also when this file is run as tools/tests/test_workflows.py.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
LINUX_RUNNER = "ubuntu-24.04"
CONCURRENCY_GROUP = (
    "ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}"
    "-${{ inputs.bench_rows }}-${{ inputs.bench_mode }}-${{ inputs.fuzz }}-${{ inputs.windows }}-${{ inputs.macos }}-${{ inputs.aot }}"
    "-${{ inputs.scenes }}-${{ inputs.scenes_args }}"
    "-${{ inputs.captures }}-${{ inputs.captures_args }}-${{ inputs.webview }}-${{ inputs.rest }}-${{ (inputs.fuzz != '' || inputs.bench) && github.run_id || '' }}"
)
REFERENCES_IF = "github.event_name != 'push' && inputs.references != ''"
PORTABLE_SKIP = (
    "github.event_name == 'push' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '' && !inputs.scenes"
    " && (inputs.rest || inputs.corpus || inputs.aot || inputs.macos || inputs.captures == '' && !inputs.webview && !inputs.windows))"
)
BENCH_IF = "github.event_name != 'push' && inputs.bench"
BENCH_REFUSAL_IF = (
    "${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.fuzz != '' || inputs.aot"
    " || inputs.scenes || inputs.captures != '' }}"
)
ICC_SEEDS = (
    'if [ "$FUZZ" = icc-profile ]; then seeds=(--seeds tests/assets/verification/conformance/icc/cases/profiles'
    " --seeds tests/assets/verification/conformance/icc/cases/malformed"
    ' --seeds tests/assets/verification/fuzz/icc-profile/seeds); fi'
)
# Each font target starts from the corpus's small fonts of its formats, and from its own store.
FONT_CASES = "tests/assets/verification/conformance/fonts/cases/"
FONT_SEEDS = {
    "font-sfnt": ["small", "synthetic", "malformed", "w3c/woff1"],
    "font-woff2": ["small", "malformed", "w3c/woff2"],
    "font-charstrings": ["small", "synthetic", "malformed"],
}
# text-shaping starts from the commit-gate shaping fonts, text-paragraph from its own store only.
SHAPING_CASES = "tests/assets/verification/conformance/shaping/cases/"
SHAPING_FOLDERS = ["aots", "in-house", "text-rendering-tests"]
TEXT_SEEDS = [
    'if [ "$FUZZ" = text-shaping ]; then seeds=('
    + " ".join(f"--seeds {SHAPING_CASES}{folder}" for folder in SHAPING_FOLDERS)
    + " --seeds tests/assets/verification/fuzz/text-shaping/seeds); fi",
    'if [ "$FUZZ" = text-paragraph ]; then seeds=(--seeds tests/assets/verification/fuzz/text-paragraph/seeds); fi',
]
# The legs of data-jit and data-aot: each leg's provider, its servers and the Category=Database total of the full build
# on them, which the build with that provider alone must reach too. SQLite needs no server: its leg runs the server-less
# checks that remain in a build with that driver alone.
LINUX_DATA_LEGS = {
    "postgres": ("postgres", "postgres-14,postgres-18", "698"),
    "mysql": ("mysql", "mysql-8.4,mysql-9.7", "640"),
    "sqlserver-2022": ("sqlserver", "sqlserver-2022", "315"),
    "sqlserver-2025": ("sqlserver", "sqlserver-2025", "315"),
    "sqlite": ("sqlite", "", "13"),
}
LEG = re.compile(r"^          - \{ leg: ([\w-]+), provider: (\w+), servers: '([^']*)', minimum: (\d+) \}$")
FUZZ_IF = "github.event_name != 'push' && inputs.fuzz != ''"
REFERENCES_PATTERN = "^[a-z0-9-]+(:verify)?$"
POOL_GATES = "${{ inputs.corpus && 'commit,nightly,milestone' || 'commit' }}"
CORPUS_WIRING = "${{ github.event_name != 'push' && inputs.corpus && inputs.references == '' }}"
CORPUS_JOB_IF = "${{ inputs.corpus }}"
CORPUS_STEP_IF = "${{ !cancelled() && steps.build.outcome == 'success' }}"
LFS_INCLUDE ="$(python3 tools/lfs-include.py ${{ inputs.corpus && '--all' || '--gate commit' }})"
COMMIT_LFS_INCLUDE = '$(python3 tools/lfs-include.py --gate commit)'
FRAMEWORK_LFS_ASSETS = ("conformance.vorbis", "conformance.fonts", "conformance.djvu")
FRAMEWORK_LFS_INCLUDE = f"$(python3 tools/lfs-include.py {' '.join(f'--asset {name}' for name in FRAMEWORK_LFS_ASSETS)})"
SHARD_TEST = "Test (${{ matrix.shard }}/6)"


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


def job_with_step(name, workflow="portable-tests.yml"):
    """The lines of the one job of the workflow that has a step named `name`."""
    holders = [body for body in jobs(read(workflow)).values() if f"      - name: {name}" in body]
    if len(holders) != 1:
        raise AssertionError(f"{len(holders)} jobs of {workflow} have a step named {name!r}")
    return holders[0]


def windows_server_steps():
    """The two suites of windows-data run against its throwaway PostgreSQL cluster, so they alone there name its servers file."""
    named = {step[0]: step for step in steps(jobs(read("ci.yml"))["windows-data"])}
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
    def test_ci_triggers_are_push_dispatch_and_call_only(self):
        block = top_level_block(read("ci.yml"), "on")
        self.assertIsNotNone(block, "ci.yml has no top-level on:")
        self.assertEqual(sorted(child_keys(block)), ["push", "workflow_call", "workflow_dispatch"])

    def test_every_job_runs_on_a_github_hosted_runner(self):
        for name in ("ci.yml", "portable-tests.yml", "publish.yml"):
            text = read(name)
            for label in ("self-hosted", "homelab", "darkraise-linux"):
                self.assertNotIn(label, text, name)
        for job, body in jobs(read("portable-tests.yml")).items():
            if job != "macos":
                self.assertEqual(job_value(body, "runs-on"), "windows-latest" if job in ("remote-windows", "remote-sample-windows") else LINUX_RUNNER, job)

    def test_windows_and_macos_run_only_from_their_dispatch_inputs(self):
        ci = jobs(read("ci.yml"))
        guard = "github.event_name != 'push' && inputs."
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
        # avif-encode builds libavif, libaom and dav1d from source before it generates.
        self.assertEqual(job_value(body, "timeout-minutes"), "60")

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
        job_steps = steps(job_with_step("Tool tests"))
        names = [re.sub(r"^\s*- (name|uses): ", "", step[0]) for step in job_steps]
        index = names.index("Bench tools")
        self.assertRegex(
            "\n".join(job_steps[index]),
            r"(?m)^\s+run: tools/ci-tool-check\.sh cc=gcc pkg-config pkg:libpng=libpng-dev pkg:zlib=zlib1g-dev cmake nasm$",
            names[index],
        )
        self.assertLess(index, names.index("Tool tests"))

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

    def test_webp_suite_fetch_is_cached(self):
        # gitiles builds the suite's archive anew on each request; a corpus run restores the pinned files instead.
        # conformance/webp-suite/source.json's suite name and commit; a re-pin changes both.
        name = "libwebp-test-data-06ddd96e276c2c638a72d39d3c0f340afd61978c"
        body = job_with_step("Generate the nightly corpora")
        job_steps = steps(body)
        materialize = next(i for i, step in enumerate(job_steps) if "Generate the nightly corpora" in step[0])
        caches = [step for step in job_steps[:materialize] if any("uses: actions/cache@" in line for line in step)]
        self.assertEqual(len(caches), 2, "the libwebp and BMP suite cache steps precede the materialize step")
        text = "\n".join(caches[0])
        self.assertRegex(text, rf"(?m)^\s+key: {re.escape(name)}$")
        self.assertRegex(text, rf"(?m)^\s+path: ~/\.cache/darkraise-conformance/{re.escape(name)}$")
        self.assertEqual(job_value(body, "if"), CORPUS_JOB_IF)
        # conformance/bmp-suite/source.json's archive hash; generate.py finds a cached archive by that name.
        self.assertIn("          path: ~/.cache/darkraise-conformance/f1b1f18c4f310b76bf317378e64f25b84f875a3d0976fab33ff10befdb35d13f.zip", caches[1])

    def test_encode_artifacts_uploaded(self):
        job_steps = steps(job_with_step(SHARD_TEST))
        test = next(i for i, step in enumerate(job_steps) if step[0] == f"      - name: {SHARD_TEST}")
        exported = [m.group(1) for line in job_steps[test] if (m := re.match(r"^\s+DARKRAISE_ENCODE_ARTIFACTS: (.+)$", line))]
        self.assertEqual(len(exported), 1, "the Test step does not export DARKRAISE_ENCODE_ARTIFACTS")
        uploads = [
            "\n".join(step) for step in job_steps[test + 1 :]
            if any("uses: actions/upload-artifact@" in line for line in step)
            and any(re.match(r"^\s+(- )?if: failure\(\)$", line) for line in step)
        ]
        self.assertTrue(
            any(re.search(rf"(?m)^\s+path: {re.escape(exported[0])}$", text) for text in uploads),
            f"no later if: failure() step uploads {exported[0]}",
        )
        self.assertTrue(any("name: encode-artifacts-${{ matrix.shard }}" in text for text in uploads), uploads)

    def test_references_job_accepts_encode_json(self):
        # An encode corpus's manifest is encode.json, never manifest.json; each step that looks for a committed corpus
        # must find either.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        for name in ("Committed corpus", "Generate twice", "Verify against the committed corpus"):
            script = step_script(next(step for step in job_steps if name in step[0]))
            for manifest in ("manifest.json", "encode.json"):
                self.assertIn(f'-f "$dir/{manifest}"', script, name)

    def test_references_job_fetches_what_the_generator_reads(self):
        # A generator may read committed cases of another corpus (bmp's nested PNG and JPEG payloads); the job fetches
        # them with the format's own corpus, and fetches them alone on a first generation.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        script = step_script(next(step for step in job_steps if "Committed corpus" in step[0]))
        own = "tests/assets/verification/conformance/bmp/**"
        for committed, inputs, include in [
            (True, "a/b.png,c/d.pam", f"{own},a/b.png,c/d.pam"),
            (True, "", own),
            (False, "a/b.png,c/d.pam", "a/b.png,c/d.pam"),
            (False, "", None),
        ]:
            with self.subTest(committed=committed, inputs=inputs):
                result, calls = self.run_committed_corpus_step(script, committed, inputs)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn("generate.py bmp --inputs", calls)
                pulls = [line for line in calls if line.startswith("git lfs pull")]
                self.assertEqual(pulls, [] if include is None else [f"git lfs pull --include {include}"])
                self.assertEqual("no committed corpus: first generation" in result.stdout, not committed)

    def run_committed_corpus_step(self, script, committed, inputs):
        work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, work)
        stubs, log = os.path.join(work, "stubs"), os.path.join(work, "calls.log")
        os.makedirs(stubs)
        os.makedirs(os.path.join(work, "tools"))
        for path, body in [
            (os.path.join(stubs, "python3"), f'echo "$(basename "$1") $2 $3" >> "{log}"; echo "{inputs}"\n'),
            (os.path.join(stubs, "git"), f'echo "git $*" >> "{log}"\n'),
            (os.path.join(work, "tools", "ci-tool-check.sh"), "exit 0\n"),
        ]:
            with open(path, "w", encoding="utf-8") as f:
                f.write("#!/bin/sh\n" + body)
            os.chmod(path, 0o755)
        corpus = os.path.join(work, "tests", "assets", "verification", "conformance", "bmp")
        os.makedirs(corpus)
        if committed:
            with open(os.path.join(corpus, "manifest.json"), "w", encoding="utf-8") as f:
                f.write("{}\n")
        env = dict(os.environ, PATH=f"{stubs}:/usr/bin:/bin", REFERENCES="bmp:verify", HOME=work)
        env.pop("DARKRAISE_LFS_CACHE", None)
        result = subprocess.run(["bash", "-e", "-c", script], cwd=work, env=env, capture_output=True, text=True, timeout=60)
        calls = []
        if os.path.exists(log):
            with open(log, encoding="utf-8") as f:
                calls = f.read().splitlines()
        return result, calls

    def test_references_sets_up_dotnet_for_the_encode_hosts(self):
        # png-encode, gif-encode, webp-encode and avif-encode build a .NET host in their generators.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        dotnet = next(step for step in job_steps if any("uses: ./.github/actions/setup-dotnet" in line for line in step))
        condition = next(line.strip() for line in dotnet if line.strip().startswith(("- if:", "if:")))
        self.assertEqual(
            condition,
            "- if: steps.value.outputs.format == 'png-encode' || steps.value.outputs.format == 'gif-encode'"
            " || steps.value.outputs.format == 'webp-encode' || steps.value.outputs.format == 'avif-encode'",
        )

    def test_simple_encode_formats_get_a_dotnet_host(self):
        # The five simple encode corpora and tiff-encode write their outputs through tools/conformance/simple-encode-host.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        dotnet = [step for step in job_steps if any("uses: ./.github/actions/setup-dotnet" in line for line in step)]
        conditions = [line.strip() for step in dotnet for line in step if line.strip().startswith(("- if:", "if:"))]
        self.assertEqual(
            conditions[1:],
            ["- if: contains(fromJSON('[\"bmp-encode\", \"ico-encode\", \"tga-encode\", \"pnm-encode\","
             " \"qoi-encode\", \"tiff-encode\"]'), steps.value.outputs.format)",
             # The metadata rewrite cases run through tools/conformance/metadata-rewrite-host.
             "- if: steps.value.outputs.format == 'metadata-rewrite' || steps.value.outputs.format == 'metadata-raw'"],
        )

    def test_references_never_uploads_the_t803_codestreams(self):
        texts = ["\n".join(step) for step in steps(jobs(read("ci.yml"))["references"])]
        validate = next(text for text in texts if "name: Validate the references value" in text)
        self.assertRegex(validate, r'\[ "\$format" != jpeg2000-t803 \] \|\| \{ [^}]*exit 1; \}')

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
        includes = {
            "macos": LFS_INCLUDE,
            "corpus": "$(python3 tools/lfs-include.py --all)",
            "framework-jit": FRAMEWORK_LFS_INCLUDE,
            "framework-aot": FRAMEWORK_LFS_INCLUDE,
        }
        for job, body in jobs(lines).items():
            with self.subTest(job=job):
                job_steps = steps(body)
                texts = ["\n".join(step) for step in job_steps]
                checkout = next(text for text in texts if "actions/checkout" in text)
                self.assertNotRegex(checkout, r"lfs:\s*true")
                if job in ("webview", "remote", "remote-sample", "remote-windows", "remote-sample-windows"):
                    # The renderer's and the Remote tests read only assets committed to git, the Remote samples none.
                    text = "\n".join(texts)
                    for absent in ("git lfs", "lfs-include"):
                        self.assertNotIn(absent, text)
                    continue
                if job in ("data-agree", "framework-agree"):
                    # They only compare two jobs' downloaded result folders: no LFS, no .NET, no build.
                    text = "\n".join(texts)
                    for absent in ("git lfs", "setup-dotnet", "dotnet "):
                        self.assertNotIn(absent, text)
                    continue
                lfs = next(text for text in texts if "git lfs pull" in text)
                for fragment in (
                    "tools/ci-tool-check.sh git-lfs",
                    "git lfs install --local --skip-smudge",
                    'cache="${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"',
                    'git config lfs.storage "$cache"',
                    includes.get(job, COMMIT_LFS_INCLUDE),
                    'echo "lfs: $downloaded objects downloaded into $cache on $(hostname)"',
                ):
                    self.assertIn(fragment, lfs)
                if includes.get(job) == FRAMEWORK_LFS_INCLUDE:
                    # Without the corpus its tests would read pointers, so a name that finds nothing fails the step.
                    self.assertIn('[ -n "$include" ] || { echo "::error::the assets of the framework tests name no LFS files"; exit 1; }', lfs)
                if job != "macos":
                    names = [re.sub(r"^\s*- (name|uses): ", "", step[0]) for step in job_steps]
                    lfs_index = texts.index(lfs)
                    self.assertEqual(names[lfs_index - 1], "Host check")
        names = [re.sub(r"^\s*- (name|uses): ", "", step[0]) for step in steps(job_with_step("Tool tests"))]
        lfs_index = names.index("LFS objects")
        self.assertEqual(names[lfs_index + 1 : lfs_index + 4], ["Bench tools", "./.github/actions/setup-dotnet", "Tool tests"])
        for name, gates, minimums in (
            ("Test", POOL_GATES, ("3200", "700")),
            (SHARD_TEST, "commit", ("${{ matrix.core-minimum }}", "${{ matrix.acceptance-minimum }}")),
        ):
            with self.subTest(step=name):
                test = "\n".join(DatabaseServersTests.named_steps(job_with_step(name))[name][1])
                self.assertIn(f"DARKRAISE_CONFORMANCE_GATES: {gates}\n", test)
                self.assertIn('--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"', test)
                self.assertIn("Darkraise.Tests.dll \\\n", test)
                self.assertIn("Darkraise.Acceptance.Tests.dll \\\n", test)
                for minimum in minimums:
                    self.assertIn(f"--minimum-expected-tests {minimum} ", test)

    def test_corpus_dispatch_runs_every_corpus_test(self):
        ci = read("ci.yml")
        dispatch = "\n".join(top_level_block(ci, "on"))
        self.assertRegex(dispatch, r"\n      corpus:\s*\n(\s+\w.*\n)*?\s+type: boolean\s*\n\s+default: false")
        self.assertIn(f"      corpus: {CORPUS_WIRING}", jobs(ci)["portable"])

        body = job_with_step("Corpus tests")
        self.assertEqual(job_value(body, "if"), CORPUS_JOB_IF)
        job_steps = steps(body)
        texts = ["\n".join(step) for step in job_steps]
        build = next(text for text in texts if text.startswith("      - name: Build\n"))
        self.assertRegex(build, r"\n        id: build\n")
        corpus = [text for text in texts if f"if: {CORPUS_STEP_IF}" in text and '--filter-trait "Category=Corpus"' in text]
        self.assertEqual(len(corpus), 1, "no single step runs the corpus tests under the build's success")
        self.assertIn("dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll", corpus[0])
        self.assertIn(
            '--filter-trait "Category=Corpus" --filter-not-trait "Category=Timing" --minimum-expected-tests 1', corpus[0]
        )
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/corpus"', corpus[0])
        conformance = "\n".join(DatabaseServersTests.named_steps(body)["Conformance tests (every gate)"][1])
        self.assertIn(f"if: {CORPUS_STEP_IF}", conformance)
        self.assertIn("DARKRAISE_CONFORMANCE_GATES: commit,nightly,milestone\n", conformance)
        # Both assemblies, every test that reads the gates variable: no Conformance filter, the Corpus tests ran above.
        self.assertNotIn("--filter-trait", conformance)
        for assembly in ("Darkraise.Tests", "Darkraise.Acceptance.Tests"):
            self.assertIn(f"dotnet tests/{assembly}/bin/Release/net10.0/{assembly}.dll", conformance)
        # The serving memory measures run in their own job; inside this step they pushed Darkraise.Tests past its hour.
        for category in ("Timing", "Corpus", "Database", "ServingMemory", "SqliteFaults"):
            self.assertEqual(2, conformance.count(f'--filter-not-trait "Category={category}"'), category)
        summary = next(text for text in texts if text.startswith("      - name: Summary\n"))
        self.assertIn("--suite corpus=test-results/corpus", summary)
        shard_summary = "\n".join(DatabaseServersTests.named_steps(job_with_step(SHARD_TEST))["Summary"][1])
        self.assertIn("--suite core=test-results/core", shard_summary)
        self.assertNotIn("corpus", shard_summary)

    def test_corpus_generation_step(self):
        body = job_with_step("Generate the nightly corpora")
        texts = ["\n".join(step) for step in steps(body)]
        names = [re.match(r"      - (?:name: )?(.*)", text).group(1) for text in texts]
        self.assertIn("Generate the nightly corpora", names)
        self.assertLess(names.index("Generate the nightly corpora"), names.index("Corpus tests"))
        self.assertLess(names.index("Generate the nightly corpora"), names.index("Conformance tests (every gate)"))
        self.assertEqual(job_value(body, "if"), CORPUS_JOB_IF)

        # The script, with generate.py stubbed, names every generated conformance asset of the register and no other:
        # a generated benchmark corpus is the bench job's to write.
        work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, work)
        register = os.path.join(work, "tests", "assets", "verification", "register.json")
        os.makedirs(os.path.dirname(register))
        with open(register, "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "assets": [
                {"id": "conformance.jpeg", "storage": "lfs", "pathGlob": "conformance/jpeg/**"},
                {"id": "conformance.jpeg-full", "storage": "generated", "pathGlob": "conformance/jpeg-full/**"},
                {"id": "benchmark.resample", "storage": "generated", "pathGlob": "benchmark/resample/**"},
            ]}, f)
        log = os.path.join(work, "calls")
        stub = os.path.join(work, "python3")
        real = shutil.which("python3")
        with open(stub, "w", encoding="utf-8") as f:
            f.write(f'#!/bin/sh\nif [ "$1" = tools/conformance/generate.py ]; then shift; echo "$*" >> "{log}"; exit 0; fi\n'
                    f'exec "{real}" "$@"\n')
        os.chmod(stub, 0o755)
        env = dict(os.environ, PATH=f"{work}:/usr/bin:/bin")
        result = subprocess.run(["bash", "-e", "-c", step_script(steps(body)[names.index(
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
        self.assertEqual(job_value(body, "timeout-minutes"), "300")
        first = steps(body)[0]
        self.assertIn(f"if: {BENCH_REFUSAL_IF}", [line.strip() for line in first])
        script = step_script(first)
        self.assertIsNotNone(script, first)
        self.assertIn("::error::bench runs alone: unset windows, macos, corpus, references, aot, fuzz, scenes and captures", script)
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
        body = job_with_step("AOT tests (linux-x64)")
        linux = DatabaseServersTests.named_steps(body)
        self.assertIn("Publish the AOT test app", linux)
        self.assertIn("AOT tests (linux-x64)", linux)
        publish_at, publish = linux["Publish the AOT test app"]
        self.assertIn("        id: aot", publish)
        self.assertFalse([line for line in publish if line.startswith("        if:")], publish)
        self.assertIn("        timeout-minutes: 11", publish)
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

        setup = next(i for i, step in enumerate(steps(body)) if step[0] == "      - uses: ./.github/actions/setup-dotnet")
        self.assertGreater(publish_at, setup)
        self.assertGreater(run_at, publish_at)
        self.assertFalse([name for name in linux if name.startswith("Publish the data") or "database servers" in name])
        summary = "\n".join(linux["Summary"][1])
        self.assertIn('[ "${{ steps.aot.outcome }}" = success ]', summary)
        self.assertIn("--suite aot=test-results/aot", summary)

        self.assertIn("Publish the AOT test app (x86-64-v3)", linux)
        self.assertIn("AOT tests (linux-x64, x86-64-v3)", linux)
        v3_publish_at, v3_publish = linux["Publish the AOT test app (x86-64-v3)"]
        self.assertIn("        id: aot-v3", v3_publish)
        self.assertIn("        if: ${{ !cancelled() }}", v3_publish)
        self.assertIn("        timeout-minutes: 11", v3_publish)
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
        self.assertIn(
            'if [ "${{ steps.aot-v3.outcome }}" = success ]; then suites+=(--suite aot-v3=test-results/aot-v3); fi', summary
        )
        # The rebuild step names the default run's own report, which it writes only when that run left a journal alone.
        writers = [
            name
            for job_body in jobs(read("portable-tests.yml")).values()
            for name, (_, step) in DatabaseServersTests.named_steps(job_body).items()
            if any("test-results/aot/" in line for line in step)
        ]
        self.assertEqual(["AOT tests (linux-x64)", "Rebuild the AOT app report from its journal"], writers)
        rebuild = "\n".join(linux["Rebuild the AOT app report from its journal"][1])
        self.assertEqual(["test-results/aot/aot.trx"], re.findall(r'test-results/aot/[^"\s]*', rebuild))
        self.assertIn('journal="$report.journal"', rebuild)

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
            "github.event_name != 'push' && inputs.aot && inputs.references == '' && !inputs.bench"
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
        self.assertTrue(tools[0].rstrip().endswith("tools/ci-tool-check.sh clang git-lfs"), tools[0])
        self.assertIn("if: matrix.rid == 'linux-arm64'", tools[0])
        lfs = next(i for i, t in enumerate(texts) if "git lfs pull" in t)
        self.assertNotIn("\n        if:", texts[lfs])
        self.assertIn("git lfs install --local --skip-smudge", texts[lfs])
        with open(os.path.join(ROOT, "tests", "Darkraise.AotTests", "Darkraise.AotTests.csproj"), encoding="utf-8") as f:
            parts = re.search(r'<RawPart Include="([^"]+)"', f.read())[1].replace(";", " ")
        self.assertIn(f"for part in {parts}; do assets+=(--asset \"conformance.raw-vendor-$part\"); done", texts[lfs])
        self.assertIn("tools/lfs-include.py \"${assets[@]}\" | tr -d '\\r'", texts[lfs])
        self.assertLess(lfs, next(i for i, t in enumerate(texts) if "id: publish\n" in t + "\n"))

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


class ReferencesJobTests(unittest.TestCase):
    def test_cases_json_counts_as_a_corpus(self):
        # A values corpus (icc, resample) has a cases.json and neither a manifest.json nor an encode.json; each step
        # that looks for a committed corpus must find it.
        job_steps = steps(jobs(read("ci.yml"))["references"])
        for name in ("Committed corpus", "Generate twice", "Verify against the committed corpus"):
            script = step_script(next(step for step in job_steps if name in step[0]))
            for manifest in ("manifest.json", "encode.json", "cases.json"):
                self.assertIn(f'-f "$dir/{manifest}"', script, name)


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

    def test_bench_build_input(self):
        text = "\n".join(read("ci.yml"))
        for event in ("dispatch", "call"):
            block = re.search(rf"\n  workflow_{event}:\n(?:    .*\n|\n)*?      bench_build:\n((?:        .*\n)+)", text)
            self.assertIsNotNone(block, event)
            self.assertIn("type: string", block.group(1))
            self.assertIn("default: v3", block.group(1))
        # The value reaches the shell through the environment alone, and only as one of the two names.
        lines = [line.strip() for step in self.steps for line in step if "inputs.bench_build" in line]
        self.assertEqual(lines, ["BENCH_BUILD: ${{ inputs.bench_build }}"] * 3)
        check = self.step_with("- name: Validate the bench build value")
        self.assertLess(self.steps.index(check), self.steps.index(self.step_with("- name: Publish")))
        for value, ok in (("v3", True), ("default", True), ("", False), ("v4", False), ("default;id", False), ("$(id)", False)):
            with self.subTest(value):
                self.assertEqual(self.run_script(check, value).returncode == 0, ok)

    def test_the_bench_build_is_published_and_named(self):
        # What the publish gets, by a dotnet that prints it: the default build is the project's without its instruction set.
        publish = self.step_with("- name: Publish")
        common = "publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o /runner/bench"
        for value, extra in (("v3", ""), ("default", " -p:IlcInstructionSet=")):
            with self.subTest(value):
                proc = self.run_script(publish, value, "dotnet() { echo \"$*\"; }\n")
                self.assertEqual((proc.returncode, proc.stdout), (0, f"{common}{extra}\n"), proc.stderr)
        bench = step_script(self.step_with("python3 tools/benchmarks/run.py --managed"))
        self.assertIn('--build "$BENCH_BUILD"', bench)

    @staticmethod
    def run_script(step, build, before=""):
        # GitHub runs a step's script with -e.
        return subprocess.run([shutil.which("bash"), "-e", "-c", before + step_script(step)], capture_output=True, text=True, timeout=30,
                              env={"BENCH_BUILD": build, "RUNNER_TEMP": "/runner", "PATH": os.environ["PATH"]})

    def test_two_bench_runs_of_the_same_rows_do_not_cancel_each_other(self):
        group = next(line for line in top_level_block(read("ci.yml"), "concurrency") if line.strip().startswith("group:"))
        self.assertIn("(inputs.fuzz != '' || inputs.bench) && github.run_id", group)

    def test_bench_mode_input(self):
        blocks = re.findall(r"\n      bench_mode:\n((?:        .*\n)+)", "\n".join(top_level_block(read("ci.yml"), "on")) + "\n")
        self.assertEqual(len(blocks), 2, "workflow_dispatch and workflow_call each declare it")
        for block in blocks:
            self.assertIn("type: string", block)
            self.assertIn("default: ''", block)
        readers = [line.strip() for step in self.steps for line in step if "inputs.bench_mode" in line]
        self.assertEqual(readers, ["BENCH_MODE: ${{ inputs.bench_mode }}"] * 3)
        check = self.step_with("- name: Validate the bench mode value")
        self.assertLess(self.steps.index(check), self.texts.index("\n".join(self.step_with("run.py --tools"))))
        for value, ok in (("", True), ("settle", True), ("Settle", False), ("settle --out x", False), ("$(id)", False),
                          ("settle\nclaims", False), ("--old", False), ("settle2", False)):
            with self.subTest(value):
                proc = subprocess.run(["bash", "-c", step_script(check)], env={"BENCH_MODE": value, "PATH": os.environ["PATH"]},
                                      capture_output=True, text=True, timeout=30)
                self.assertEqual(proc.returncode == 0, ok, proc.stdout + proc.stderr)
        # The plan refuses a wrong word before the publish and the servers.
        for command in ("--plan", "--managed"):
            step = "\n".join(self.step_with(f"python3 tools/benchmarks/run.py {command}"))
            self.assertIn("BENCH_MODE: ${{ inputs.bench_mode }}", step)
            self.assertIn('--mode "$BENCH_MODE"', step)

    def test_bench_time_limit_ends_before_the_job(self):
        limit = int(job_value(jobs(read("ci.yml"))["bench"], "timeout-minutes"))
        for command in ("--plan", "--managed"):
            step = "\n".join(self.step_with(f"python3 tools/benchmarks/run.py {command}"))
            self.assertEqual(re.findall(r"--minutes (\d+)", step), ["240"], step)
        self.assertLess(240, limit)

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

    def test_generated_corpora_step(self):
        """benchmark.resample and benchmark.colour are generated after the LFS pull and before the publish, only when
        the plan names one of them; the plan's one LFS step pulls conformance.icc, the colour corpus's input."""
        generate = self.step_with("python3 tools/benchmarks/resample_colour_corpus.py --out tests/assets/verification")
        lines = [line.strip() for line in generate]
        self.assertIn("- name: Generate the benchmark corpora", lines)
        self.assertIn("if: contains(steps.plan.outputs.corpora, 'benchmark.resample') || "
                      "contains(steps.plan.outputs.corpora, 'benchmark.colour')", lines)
        self.assertIn("timeout-minutes: 10", lines)
        self.assertNotIn("git lfs", step_script(generate))
        lfs_script = step_script(self.step_with("- name: LFS objects"))
        mapping = lfs_script.index('if [ "$asset" = benchmark.colour ]; then asset=conformance.icc; fi')
        self.assertLess(mapping, lfs_script.index('include="$(python3 tools/lfs-include.py --asset "$asset")"'))
        position = self.steps.index(generate)
        lfs = next(i for i, text in enumerate(self.texts) if "- name: LFS objects" in text)
        publish = next(i for i, text in enumerate(self.texts) if "- name: Publish" in text)
        self.assertLess(lfs, position)
        self.assertLess(position, publish)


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
            'if [ "$FUZZ" = avif-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.avif-decode)"; fi',
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = heic-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.heic)"; fi',
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = tiff-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.tiff)"; fi',
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = jbig2-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.jbig2)"; fi',
            fetch,
        )
        self.assertIn(
            'if [[ "$FUZZ" =~ ^(raw-canon|raw-crx|raw-nikon-sony|raw-fujifilm|raw-compact|raw-medium|raw-vc5|raw-legacy|raw-x3f)$ ]]; then include="$(python3 tools/lfs-include.py $(python3 '
            "tools/fuzz/raw_vendor_seeds.py --target \"$FUZZ\" --assets | sed 's/^/--asset /'))\"; fi",
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = raw-dng ]; then include="$(python3 tools/lfs-include.py --asset conformance.raw-dng)"; fi',
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = jpeg2000-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.jpeg2000)"; fi',
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = png-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.png)"; fi', fetch
        )
        self.assertIn(
            'if [ "$FUZZ" = jpeg-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.jpeg)"; fi', fetch
        )
        self.assertIn(
            'if [ "$FUZZ" = gif-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.gif)"; fi', fetch
        )
        self.assertIn(
            'if [ "$FUZZ" = dds-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.dds)"; fi', fetch
        )
        self.assertIn(
            'if [ "$FUZZ" = vorbis-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.vorbis)"; fi',
            fetch,
        )
        self.assertIn(
            'if [ "$FUZZ" = webp-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.webp)"; fi', fetch
        )
        for simple in ("bmp", "ico", "tga", "pnm", "qoi"):
            self.assertIn(
                f'if [ "$FUZZ" = {simple}-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.{simple})"; fi',
                fetch,
            )
        self.assertNotIn('\n          include="$(python3 tools/lfs-include.py', fetch)
        campaign = texts[positions[5]]
        seeds = [
            'if [ "$FUZZ" = avif-decode ]; then seeds=(--seeds tests/assets/verification/conformance/avif-decode/cases --seeds tests/assets/verification/fuzz/avif-decode/seeds); fi',
            'if [ "$FUZZ" = avif-encode ]; then seeds=(--seeds tests/assets/verification/fuzz/avif-encode/seeds); fi',
            'if [ "$FUZZ" = av1-frame ]; then seeds=(--seeds tests/assets/verification/fuzz/av1-frame/seeds); fi',
            'if [ "$FUZZ" = heic-decode ]; then seeds=(--seeds tests/assets/verification/conformance/heic/cases --seeds tests/assets/verification/fuzz/heic-decode/seeds); fi',
            'if [ "$FUZZ" = heic-encode ]; then seeds=(--seeds tests/assets/verification/fuzz/heic-encode/seeds); fi',
            'if [ "$FUZZ" = hevc-stream ]; then seeds=(--seeds tests/assets/verification/fuzz/hevc-stream/seeds); fi',
            'if [ "$FUZZ" = tiff-decode ]; then seeds=(--seeds tests/assets/verification/conformance/tiff/cases --seeds tests/assets/verification/fuzz/tiff-decode/seeds); fi',
            'if [ "$FUZZ" = jbig2-decode ]; then seeds=(--seeds tests/assets/verification/conformance/jbig2/cases --seeds tests/assets/verification/fuzz/jbig2-decode/seeds); fi',
            'if [ "$FUZZ" = jpeg2000-decode ]; then seeds=(--seeds tests/assets/verification/conformance/jpeg2000/cases); fi',
            'if [ "$FUZZ" = ccitt-fax ]; then seeds=(--seeds tests/assets/verification/fuzz/ccitt-fax/seeds); fi',
            'if [ "$FUZZ" = raw-dng ]; then seeds=(--seeds tests/assets/verification/conformance/raw-dng/cases --seeds tests/assets/verification/fuzz/raw-dng/seeds); fi',
            'if [[ "$FUZZ" =~ ^(raw-canon|raw-crx|raw-nikon-sony|raw-fujifilm|raw-compact|raw-medium|raw-vc5|raw-legacy|raw-x3f)$ ]]; then python3 tools/fuzz/raw_vendor_seeds.py --target "$FUZZ" --out "$RUNNER_TEMP/raw-seeds"; seeds=(--seeds "$RUNNER_TEMP/raw-seeds"); fi',
            'if [ "$FUZZ" = raw-lossless-jpeg ]; then seeds=(--seeds tests/assets/verification/fuzz/raw-lossless-jpeg/seeds); fi',
            'if [ "$FUZZ" = png-decode ]; then seeds=(--seeds tests/assets/verification/conformance/png/cases --seeds tests/assets/verification/fuzz/png-decode/seeds); fi',
            'if [ "$FUZZ" = jpeg-decode ]; then seeds=(--seeds tests/assets/verification/conformance/jpeg/cases); fi',
            'if [ "$FUZZ" = jxl-decode ]; then seeds=(--seeds tests/assets/verification/fuzz/jxl-decode/seeds); fi',
            'if [ "$FUZZ" = jxl-jbrd ]; then seeds=(--seeds tests/assets/verification/fuzz/jxl-jbrd/seeds); fi',
            'if [ "$FUZZ" = jxl-encode ]; then seeds=(--seeds tests/assets/verification/fuzz/jxl-encode/seeds); fi',
            'if [ "$FUZZ" = gif-decode ]; then seeds=(--seeds tests/assets/verification/conformance/gif/cases --seeds tests/assets/verification/fuzz/gif-decode/seeds); fi',
            'if [ "$FUZZ" = dds-decode ]; then seeds=(--seeds tests/assets/verification/conformance/dds/cases --seeds tests/assets/verification/fuzz/dds-decode/seeds); fi',
            'if [ "$FUZZ" = gltf-read ]; then seeds=(--seeds tests/assets/verification/fuzz/gltf-read/seeds); fi',
            'if [ "$FUZZ" = obj-read ]; then seeds=(--seeds tests/assets/verification/fuzz/obj-read/seeds); fi',
            'if [ "$FUZZ" = wav-decode ]; then seeds=(--seeds tests/assets/verification/fuzz/wav-decode/seeds); fi',
            'if [ "$FUZZ" = fbx-read ]; then seeds=(--seeds tests/assets/verification/fuzz/fbx-read/seeds); fi',
            'if [ "$FUZZ" = figure-read ]; then seeds=(--seeds tests/assets/verification/fuzz/figure-read/seeds); fi',
            'if [ "$FUZZ" = polygon-mesh-read ]; then seeds=(--seeds tests/assets/verification/fuzz/polygon-mesh-read/seeds); fi',
            'if [ "$FUZZ" = svg-read ]; then seeds=(--seeds tests/assets/verification/fuzz/svg-read/seeds); fi',
            'if [ "$FUZZ" = unity-meta ]; then seeds=(--seeds tests/assets/verification/fuzz/unity-meta/seeds); fi',
            'if [ "$FUZZ" = psd-read ]; then seeds=(--seeds tests/assets/verification/fuzz/psd-read/seeds); fi',
            'if [ "$FUZZ" = dfp-read ]; then seeds=(--seeds tests/assets/verification/fuzz/dfp-read/seeds); fi',
            'if [ "$FUZZ" = dcp-read ]; then seeds=(--seeds tests/assets/verification/fuzz/dcp-read/seeds); fi',
            'if [ "$FUZZ" = vorbis-decode ]; then seeds=(--seeds tests/assets/verification/conformance/vorbis/cases --seeds tests/assets/verification/fuzz/vorbis-decode/seeds); fi',
            'if [ "$FUZZ" = webp-decode ]; then seeds=(--seeds tests/assets/verification/conformance/webp/cases --seeds tests/assets/verification/fuzz/webp-decode/seeds); fi',
        ] + [
            f'if [ "$FUZZ" = {simple}-decode ]; then seeds=(--seeds tests/assets/verification/conformance/{simple}/cases --seeds tests/assets/verification/fuzz/{simple}-decode/seeds); fi'
            for simple in ("bmp", "ico", "tga", "pnm", "qoi")
        ] + [ICC_SEEDS] + [
            f'if [ "$FUZZ" = {target} ]; then seeds=({" ".join(f"--seeds {FONT_CASES}{folder}" for folder in folders)} --seeds tests/assets/verification/fuzz/{target}/seeds); fi'
            for target, folders in FONT_SEEDS.items()
        ] + TEXT_SEEDS + [
            'if [ "$FUZZ" = serving ]; then seeds=(--seeds tests/assets/verification/fuzz/serving/seeds); fi',
            'if [[ ${#seeds[@]} -eq 0 && -d "tests/assets/verification/fuzz/$FUZZ/seeds" ]]; then seeds=(--seeds "tests/assets/verification/fuzz/$FUZZ/seeds"); fi',
        ]
        for line in seeds:
            self.assertIn(line, campaign)
        self.assertIn('"${seeds[@]}"', campaign)
        # A target without a line of its own starts from its store's seeds, if it has any.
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

    def test_icc_profile_seeds_and_their_lfs_objects(self):
        """icc-profile starts from the colour corpus's profiles and malformed list, and the job fetches exactly those."""
        texts = ["\n".join(step) for step in steps(jobs(read("ci.yml"))["fuzz"])]
        campaign = next(text for text in texts if "python3 tools/fuzz/run.py --target" in text)
        self.assertIn(ICC_SEEDS, campaign)
        named = re.findall(r"--seeds ([^ )]+)", ICC_SEEDS)

        fetch = next(text for text in texts if "git lfs pull --include" in text)
        line = next(l.strip() for l in fetch.splitlines() if '"$FUZZ" = icc-profile' in l)
        include = re.fullmatch(r'if \[ "\$FUZZ" = icc-profile \]; then include="([^"$]+)"; fi', line)
        self.assertIsNotNone(include, line)
        patterns = include.group(1).split(",")
        for directory in named[:2]:
            self.assertIn(f"{directory}/**", patterns)
        self.assertTrue(all(p.startswith("tests/assets/verification/conformance/icc/cases/") for p in patterns), patterns)

    def test_font_seeds_and_their_lfs_objects(self):
        """Each font target's job fetches exactly the corpus folders it starts from."""
        texts = ["\n".join(step) for step in steps(jobs(read("ci.yml"))["fuzz"])]
        fetch = next(text for text in texts if "git lfs pull --include" in text)
        for target, folders in FONT_SEEDS.items():
            include = ",".join(f"{FONT_CASES}{folder}/**" for folder in folders)
            self.assertIn(f'if [ "$FUZZ" = {target} ]; then include="{include}"; fi', fetch)

    def test_text_shaping_seeds_and_their_lfs_objects(self):
        """text-shaping's job fetches exactly the shaping corpus folders it starts from; text-paragraph fetches none."""
        texts = ["\n".join(step) for step in steps(jobs(read("ci.yml"))["fuzz"])]
        fetch = next(text for text in texts if "git lfs pull --include" in text)
        include = ",".join(f"{SHAPING_CASES}{folder}/**" for folder in SHAPING_FOLDERS)
        self.assertIn(f'if [ "$FUZZ" = text-shaping ]; then include="{include}"; fi', fetch)
        self.assertNotIn('"$FUZZ" = text-paragraph ]; then include=', fetch)


class DataFilterTests(unittest.TestCase):
    def test_no_workflow_sets_the_test_filter(self):
        """DARKRAISE_DATA_TESTS narrows a local behaviour run; CI always runs every behaviour test."""
        names = sorted(os.listdir(WORKFLOWS))
        self.assertTrue(names)
        for name in names:
            with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as handle:
                self.assertNotIn("DARKRAISE_DATA_TESTS", handle.read(), name)


class DatabaseServersTests(unittest.TestCase):
    JOB_IF = "${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') }}"
    START_IF = "${{ !cancelled() }}"
    STOP_IF = "always()"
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

        starting = {job: body for job, body in jobs(portable).items() if "      - name: Start database servers" in body}
        self.assertEqual(sorted(starting), ["data-aot", "data-jit", "data-sample"])
        for job, body in starting.items():
            with self.subTest(job=job):
                self.assertEqual(job_value(body, "if"), self.JOB_IF)
                linux = self.named_steps(body)
                self.assertIn("Stop database servers", linux)
                start_at, start = linux["Start database servers"]
                self.assertIn("        id: data-servers", start)
                self.assertIn(f"        if: {self.START_IF}", start)
                # A data job's leg starts its provider's servers alone, the sqlite leg none; the sample job runs the sample
                # on every server.
                selected = "" if job == "data-sample" else " ${SERVERS//,/ }"
                expected = ["tools/ci-tool-check.sh openssl", f"python3 tools/data/servers.py up {self.SERVERS_FILE}{selected}"]
                if selected:
                    expected.insert(0, 'if [ -z "$SERVERS" ]; then echo "this leg needs no server"; exit 0; fi')
                self.assertEqual([line for line in step_script(start).splitlines() if line], expected)
                if selected:
                    self.assertIn("          SERVERS: ${{ matrix.servers }}", start)
                builds = [at for name, (at, _) in linux.items() if name == "Build" or name.startswith("Publish ")]
                self.assertTrue(builds, sorted(linux))
                self.assertGreater(start_at, max(builds))
                own_build = {"data-jit": "Build", "data-aot": "Publish the data test app"}.get(job)
                if own_build is not None:
                    self.assertGreater(start_at, linux[own_build][0])

                stop_at, stop = linux["Stop database servers"]
                self.assertIn(f"        if: {self.STOP_IF}", stop)
                self.assertIn(f"        run: python3 tools/data/servers.py down {self.SERVERS_FILE}", stop)
                self.assertGreater(stop_at, start_at)

        macos = self.named_steps(jobs(portable)["macos"])
        self.assertNotIn("Start database servers", macos)
        self.assertNotIn("Stop database servers", macos)

    def test_data_tests_run_only_against_started_servers(self):
        portable = read("portable-tests.yml")
        test = "\n".join(self.named_steps(job_with_step(SHARD_TEST))[SHARD_TEST][1])
        self.assertEqual(2, test.count("""${{ inputs.database && '--filter-not-trait "Category=Database"' || '' }}"""))
        self.assertEqual(2, test.count('--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"'))
        self.assertIn("--minimum-expected-tests ${{ matrix.core-minimum }}", test)
        self.assertIn("--minimum-expected-tests ${{ matrix.acceptance-minimum }}", test)

        linux = self.named_steps(job_with_step("Data tests"))

        self.assertIn("Data tests", linux)
        data_at, data_lines = linux["Data tests"]
        data = "\n".join(data_lines) + "\n"
        self.assertIn("        if: ${{ !cancelled() && steps.data-servers.outcome == 'success' }}", data_lines)
        self.assertGreater(data_at, linux["Start database servers"][0])
        self.assertLess(data_at, linux["Stop database servers"][0])
        self.assertIn('--filter-trait "Category=Database"', data)
        self.assertIn("--minimum-expected-tests ${{ matrix.minimum }}", data)
        self.assertIn("--timeout 600s", data)
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/data"', data)
        self.assertIn(
            "          DARKRAISE_DATA_SERVERS: ${{ matrix.servers != '' && format('{0}/data-servers.json', runner.temp) || '' }}",
            data_lines,
        )
        self.assertIn("          DARKRAISE_DATA_REQUIRE: ${{ matrix.servers }}", data_lines)
        self.assertIn("          DARKRAISE_DATA_DRIVERS: ${{ matrix.provider }}", data_lines)

        native = self.named_steps(job_with_step("Data tests (NativeAOT)"))["Data tests (NativeAOT)"][1]
        holders = (data_lines, native, *windows_server_steps())
        for name in ("portable-tests.yml", "ci.yml"):
            for body in jobs(read(name)).values():
                for step in steps(body):
                    if step not in holders:
                        self.assertNotIn("DARKRAISE_DATA_", "\n".join(step))

        self.assertIn("--suite data=test-results/data", "\n".join(linux["Summary"][1]))
        macos = self.named_steps(jobs(portable)["macos"])
        self.assertNotIn("Category=Database", "\n".join(macos["Test"][1]))


class LinuxDataTests(unittest.TestCase):
    def test_sqlserver_steps(self):
        selection = DatabaseServersTests.named_steps(job_with_step("Publish the data test app with SQL Server only"))
        publish_at, publish = selection["Publish the data test app with SQL Server only"]
        self.assertIn("-p:DataDrivers=sqlserver", step_script(publish))
        self.assertNotIn("Start database servers", selection)
        self.assertLess(publish_at, selection["Data driver selection"][0])

        check_step = selection["Data driver selection"][1]
        check = " ".join(" ".join(check_step[check_step.index("        run: >-") + 1 :]).split())
        for build in ("default", "postgres", "mysql", "sqlserver", "sqlite"):
            self.assertIn(f'--{build} "$RUNNER_TEMP/', check)
            self.assertIn(f"--{build}-binary ", check)

        # Between them the legs start every Compose service, each of its own provider.
        with open(os.path.join(ROOT, "tools", "data", "compose.yml"), encoding="utf-8") as f:
            services = json.load(f)["services"]
        started = [service for _, servers, _ in LINUX_DATA_LEGS.values() for service in servers.split(",") if service]
        self.assertEqual(sorted(services), sorted(started))
        self.assertEqual(["sqlite"], [leg for leg, (_, servers, _) in LINUX_DATA_LEGS.items() if not servers])
        for provider, servers, _ in LINUX_DATA_LEGS.values():
            for service in filter(None, servers.split(",")):
                self.assertEqual(provider, services[service]["labels"]["darkraise.provider"])
        for job in ("data-jit", "data-aot"):
            body = jobs(read("portable-tests.yml"))[job]
            legs = {m.group(1): m.groups()[1:] for line in body if (m := LEG.match(line))}
            self.assertEqual(LINUX_DATA_LEGS, legs, job)
            self.assertIn("      fail-fast: false", body)
            self.assertEqual(job_value(body, "name"), f"{job} (${{{{ matrix.leg }}}})")

        # publish.yml runs this job itself, so its data steps are these.
        publish_jobs = jobs(read("publish.yml"))
        self.assertIn("    uses: ./.github/workflows/portable-tests.yml", publish_jobs["portable"])
        self.assertIn("      database: true", publish_jobs["portable"])


class SqliteReferenceJobTests(unittest.TestCase):
    NAME = "SQLite reference and fault tests"

    def test_the_job_runs_the_reference_tests_and_the_fault_matrix_against_the_pinned_tool(self):
        body = jobs(read("portable-tests.yml"))["sqlite-reference"]
        self.assertEqual(body, job_with_step(self.NAME))
        self.assertEqual(job_value(body, "if"), "${{ inputs.only == '' || inputs.only == 'rest' }}")
        self.assertEqual(job_value(body, "timeout-minutes"), "12")
        named = DatabaseServersTests.named_steps(body)
        run_at, run = named[self.NAME]
        self.assertEqual(named["Build"][0] + 1, run_at)
        script = step_script(run)
        lines = [line.strip() for line in script.splitlines()]
        # An export of a command substitution would hide a failed fetch, and the tests would skip.
        self.assertEqual(
            ['DARKRAISE_SQLITE3="$(python3 tools/data/sqlite_reference.py fetch)"', "export DARKRAISE_SQLITE3"], lines[:2]
        )
        self.assertIn('--filter "(Category=SqliteReference|Category=SqliteFaults)&Category!=Timing"', script)
        self.assertRegex(script, r"--minimum-expected-tests 25\d ")
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/sqlite-reference"', script)
        self.assertGreater(named["Summary"][0], run_at)
        self.assertIn("--suite sqlite-reference=test-results/sqlite-reference", "\n".join(named["Summary"][1]))

    def test_no_other_step_runs_the_fault_matrix(self):
        portable = read("portable-tests.yml")
        shard = "\n".join(DatabaseServersTests.named_steps(job_with_step(SHARD_TEST))[SHARD_TEST][1])
        macos = "\n".join(DatabaseServersTests.named_steps(jobs(portable)["macos"])["Test"][1])
        for name, text in (("shards", shard), ("macos", macos)):
            self.assertEqual(2, text.count('--filter-not-trait "Category=SqliteFaults"'), name)
        windows = DatabaseServersTests.named_steps(jobs(read("ci.yml"))["windows"])
        for name in ("SQLite engine tests", "Core tests"):
            self.assertIn("--exclude-trait Category=SqliteFaults", "\n".join(windows[name][1]), name)


class DataSampleStepTests(unittest.TestCase):
    def test_the_sample_runs_on_every_server_and_leaves_no_database(self):
        linux = DatabaseServersTests.named_steps(job_with_step("Data sample (linux-x64)"))
        script = step_script(linux["Data sample (linux-x64)"][1])

        loops = re.findall(r"(?m)^for id in (.+); do$", script)
        self.assertEqual(loops, ["postgres-14 postgres-18 mysql-8.4 mysql-9.7 sqlserver-2022 sqlserver-2025"])
        self.assertIn('provider="${id%%-*}"', script)
        self.assertIn('DARKRAISE_SAMPLE_PROVIDER="$provider"', script)
        self.assertIn('servers.py connection --out "$servers" "${login[@]}" --database darkraise_sample "$id"', script)
        self.assertIn('login=(); if [ "$provider" = sqlserver ]; then login=(--role admin); fi', script)
        self.assertIn('"11 scenarios passed"', script)
        servers = script[script.index("for id in ") :]
        self.assertNotIn("--connection", servers)
        self.assertNotIn("--provider", servers)

        checks = script[: script.index("for id in ")]
        self.assertIn("strace -f -qq -e trace=connect", checks)
        self.assertIn('[ "$code" -ne 2 ]', checks)
        self.assertIn("grep -q AF_INET", checks)
        self.assertIn("for how in argument environment; do", checks)
        self.assertIn('[ "$code" -ne 1 ]', checks)
        self.assertIn("^FAIL schema:", checks)

        others = script[script.index('if [ "$provider" != postgres ]; then') :]
        self.assertIn('python3 tools/data/servers.py database-absent --out "$servers" --database darkraise_sample "$id"', others)
        self.assertLess(others.index("database-absent"), others.index("pg_database"))


class DataAotStepsTests(unittest.TestCase):
    AOT_IF = "${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-aot.outcome == 'success' }}"
    PUBLISH = (
        "dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
        ' -c Release -r linux-x64 -o "$RUNNER_TEMP/data-aot" -m:2'
    )
    PUBLISH_LEG = PUBLISH.replace(" -o ", " -p:DataDrivers=${{ matrix.provider }} -o ")
    PUBLISH_ONE = (
        "dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
        ' -c Release -r linux-x64 -p:DataDrivers={0} -o "$RUNNER_TEMP/data-aot-{0}" -m:2'
    )
    MAP = "tests/Darkraise.Data.AotTests/obj/Release/net10.0/linux-x64/native/darkraise-data-tests.map.xml"
    NAMES = (
        "Publish the data test app",
        "Publish the data test app for the map",
        "Publish the data test app with PostgreSQL only",
        "Publish the data test app with MySQL only",
        "Publish the data test app with SQL Server only",
        "Publish the data test app with SQLite only",
        "Data driver selection",
        "Data tests (NativeAOT)",
        "Data runs agree",
    )

    def linux(self, step="Data tests (NativeAOT)"):
        return DatabaseServersTests.named_steps(job_with_step(step))

    @staticmethod
    def data_variable_lines(step):
        return [line for line in step if "DARKRAISE_DATA_" in line]

    def test_linux_publishes_before_the_servers_start(self):
        for name, after, command in (
            ("Publish the data test app", "./.github/actions/setup-dotnet", self.PUBLISH_LEG),
            ("Publish the data test app for the map", None, self.PUBLISH),
        ):
            with self.subTest(step=name):
                linux = self.linux(name)
                at, step = linux[name]
                self.assertIn("        id: data-aot", step)
                self.assertFalse([line for line in step if line.startswith("        if:")], step)
                if after is not None:
                    order = [re.sub(r"^\s*- (name|uses): ", "", other[0]).strip() for other in steps(job_with_step(name))]
                    self.assertEqual(order[order.index(name) - 1], after)
                # The selection job starts no server at all.
                if "Start database servers" in linux:
                    self.assertLess(at, linux["Start database servers"][0])
                self.assertEqual(
                    step_script(step).splitlines()[:2],
                    ["tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", command],
                )

    def test_linux_publishes_each_provider_alone_and_checks_the_maps(self):
        linux = self.linux("Data driver selection")
        self.assertNotIn("Publish the data test app without a driver", linux)
        for name in self.NAMES[1:6]:
            self.assertIn(name, linux)
        default_at, default = linux["Publish the data test app for the map"]
        postgres_at, postgres = linux["Publish the data test app with PostgreSQL only"]
        mysql_at, mysql = linux["Publish the data test app with MySQL only"]
        sqlserver_at, sqlserver = linux["Publish the data test app with SQL Server only"]
        sqlite_at, sqlite = linux["Publish the data test app with SQLite only"]
        check_at, check = linux["Data driver selection"]
        self.assertEqual(
            [line for line in step_script(default).splitlines() if line][2:],
            [f'cp {self.MAP} "$RUNNER_TEMP/data-aot.map.xml"'],
        )
        for build, step, after in (
            ("postgres", postgres, "data-aot"),
            ("mysql", mysql, "data-aot-postgres"),
            ("sqlserver", sqlserver, "data-aot-mysql"),
            ("sqlite", sqlite, "data-aot-sqlserver"),
        ):
            with self.subTest(build=build):
                self.assertIn(f"        id: data-aot-{build}", step)
                self.assertIn(f"        if: ${{{{ !cancelled() && steps.{after}.outcome == 'success' }}}}", step)
                self.assertEqual(
                    [line for line in step_script(step).splitlines() if line],
                    [self.PUBLISH_ONE.format(build), f'cp {self.MAP} "$RUNNER_TEMP/data-aot-{build}.map.xml"'],
                )
        self.assertIn("        if: ${{ !cancelled() && steps.data-aot-sqlite.outcome == 'success' }}", check)
        self.assertEqual(
            " ".join(" ".join(check[check.index("        run: >-") + 1 :]).split()),
            "python3 tools/data/map_check.py"
            ' --default "$RUNNER_TEMP/data-aot.map.xml" --default-binary "$RUNNER_TEMP/data-aot/darkraise-data-tests"'
            ' --postgres "$RUNNER_TEMP/data-aot-postgres.map.xml"'
            ' --postgres-binary "$RUNNER_TEMP/data-aot-postgres/darkraise-data-tests"'
            ' --mysql "$RUNNER_TEMP/data-aot-mysql.map.xml" --mysql-binary "$RUNNER_TEMP/data-aot-mysql/darkraise-data-tests"'
            ' --sqlserver "$RUNNER_TEMP/data-aot-sqlserver.map.xml"'
            ' --sqlserver-binary "$RUNNER_TEMP/data-aot-sqlserver/darkraise-data-tests"'
            ' --sqlite "$RUNNER_TEMP/data-aot-sqlite.map.xml"'
            ' --sqlite-binary "$RUNNER_TEMP/data-aot-sqlite/darkraise-data-tests"',
        )
        self.assertEqual(
            [default_at + 1, default_at + 2, default_at + 3, default_at + 4, default_at + 5],
            [postgres_at, mysql_at, sqlserver_at, sqlite_at, check_at],
        )
        self.assertNotIn("Start database servers", linux)
        for body in jobs(read("portable-tests.yml")).values():
            self.assertNotIn("DataDrivers=none", "\n".join("\n".join(step) for step in steps(body)))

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
        self.assertEqual(4, found)

    def test_linux_runs_the_app_against_the_same_servers(self):
        linux = self.linux()
        self.assertIn("Data tests (NativeAOT)", linux)
        at, step = linux["Data tests (NativeAOT)"]
        text = "\n".join(step)
        self.assertGreater(at, linux["Start database servers"][0])
        self.assertLess(at, linux["Stop database servers"][0])
        self.assertIn(f"        if: {self.AOT_IF}", step)
        self.assertIn("        timeout-minutes: 11", step)
        self.assertLess(11, int(job_value(job_with_step("Data tests (NativeAOT)"), "timeout-minutes")))
        self.assertIn("--minimum-expected-tests ${{ matrix.minimum }}", text)
        self.assertIn('--results "$GITHUB_WORKSPACE/test-results/data-aot/data-aot.trx"', text)
        for other in steps(job_with_step("Data tests (NativeAOT)")):
            if other != step:
                self.assertNotRegex("\n".join(other), r"test-results/data-aot/[\w.]")

        data = self.linux("Data tests")["Data tests"][1]
        self.assertEqual(self.data_variable_lines(data), self.data_variable_lines(step))

        for name in ("portable-tests.yml", "ci.yml", "publish.yml"):
            for body in jobs(read(name)).values():
                for other in steps(body):
                    if other not in (data, step, *windows_server_steps()):
                        self.assertNotIn("DARKRAISE_DATA_", "\n".join(other), name)

    def test_the_runs_are_compared_and_the_summary_follows_the_publish_step(self):
        linux = self.linux()
        portable = jobs(read("portable-tests.yml"))
        agree_body = job_with_step("Data runs agree")
        self.assertEqual(agree_body, portable["data-agree"])
        self.assertEqual(job_value(agree_body, "needs"), "[data-jit, data-aot]")
        self.assertEqual(job_value(agree_body, "if"), "${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') && !cancelled() }}")
        agree = DatabaseServersTests.named_steps(agree_body)
        at, step = agree["Data runs agree"]
        self.assertEqual(at, agree["Download data-aot-results"][0] + 1)
        self.assertIn(
            "        if: ${{ steps.jit-results.outcome == 'success' && steps.aot-results.outcome == 'success' }}", step
        )
        script = step_script(step)
        self.assertIn(f"for leg in {' '.join(LINUX_DATA_LEGS)}; do", script)
        self.assertIn('"data=test-results/data/data-results-$leg-$DATA_CALL"', script)
        self.assertIn('"data-aot=test-results/data-aot/data-aot-results-$leg-$DATA_CALL"', script)
        # Both data jobs passed but a download failed: the job fails instead of going green uncompared.
        self.assertEqual(len(steps(agree_body)) - 1, agree["Data results compared"][0])
        compared = "\n".join(agree["Data results compared"][1])
        self.assertIn(
            "        if: ${{ needs.data-jit.result == 'success' && needs.data-aot.result == 'success' && "
            "(steps.jit-results.outcome != 'success' || steps.aot-results.outcome != 'success') }}",
            compared,
        )
        self.assertIn("exit 1", compared)
        for producer, suite, step_id in (("data-jit", "data", "jit-results"), ("data-aot", "data-aot", "aot-results")):
            with self.subTest(suite=suite):
                upload = DatabaseServersTests.named_steps(portable[producer])[f"Upload {suite}-results"][1]
                self.assertIn("        if: always()", upload)
                self.assertIn("        uses: actions/upload-artifact@v4", upload)
                self.assertIn(f"          name: {suite}-results-${{{{ matrix.leg }}}}-${{{{ env.DATA_CALL }}}}", upload)
                self.assertIn(f"          path: test-results/{suite}", upload)
                download = agree[f"Download {suite}-results"][1]
                self.assertIn(f"        id: {step_id}", download)
                self.assertIn("        uses: actions/download-artifact@v4", download)
                self.assertIn(f"          pattern: {suite}-results-*-${{{{ env.DATA_CALL }}}}", download)
                self.assertIn(f"          path: test-results/{suite}", download)
        # Artifact names are per run: each input a caller sets is part of the name, so two calls never collide.
        call = re.search(r"(?m)^  DATA_CALL: (.+)$", "\n".join(top_level_block(read("portable-tests.yml"), "env")))
        self.assertIsNotNone(call, "portable-tests.yml sets no DATA_CALL")
        for name in ("inputs.only", "inputs.corpus", "inputs.macos"):
            self.assertIn(name, call.group(1))
        summary = [line.strip() for line in linux["Summary"][1]]
        self.assertIn(
            'if [ "${{ steps.data-aot.outcome }}" = "success" ]; then suites+=(--suite data-aot=test-results/data-aot); fi',
            summary,
        )
        self.assertFalse([line for line in summary if "-d test-results/data-aot" in line], summary)
        macos = DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["macos"])
        for name in self.NAMES:
            self.assertNotIn(name, macos)

    def test_the_comparison_fails_on_any_leg_whose_runs_differ_or_are_missing(self):
        script = step_script(DatabaseServersTests.named_steps(job_with_step("Data runs agree"))["Data runs agree"][1])
        fixture = os.path.join(ROOT, "tools", "tests", "fixtures", "trx", "data-aot.trx")
        other = os.path.join(ROOT, "tools", "tests", "fixtures", "trx", "outcomes.trx")
        with open(fixture, encoding="utf-8") as a, open(other, encoding="utf-8") as b:
            self.assertNotEqual(a.read(), b.read())
        for broken, expected in ((None, 0), ("missing", 1), ("shorter", 1)):
            with self.subTest(broken=broken), tempfile.TemporaryDirectory() as work:
                os.symlink(os.path.join(ROOT, "tools"), os.path.join(work, "tools"))
                for leg in LINUX_DATA_LEGS:
                    for suite in ("data", "data-aot"):
                        directory = os.path.join(work, "test-results", suite, f"{suite}-results-{leg}-all")
                        os.makedirs(directory)
                        if leg == "mysql" and suite == "data-aot" and broken == "missing":
                            continue
                        with open(fixture, encoding="utf-8") as f:
                            text = f.read()
                        if leg == "mysql" and suite == "data-aot" and broken == "shorter":
                            text = re.sub(r"<UnitTestResult .*?(/>|</UnitTestResult>)", "", text, count=1, flags=re.S)
                        with open(os.path.join(directory, "results.trx"), "w", encoding="utf-8") as f:
                            f.write(text)
                result = subprocess.run(
                    ["bash", "-e", "-c", script], cwd=work, env=dict(os.environ, DATA_CALL="all"),
                    capture_output=True, text=True, timeout=60,
                )
                self.assertEqual(expected, result.returncode, result.stdout + result.stderr)
                self.assertEqual(len(LINUX_DATA_LEGS), result.stdout.count("== "), result.stdout)

    def test_windows_publishes_and_starts_the_app_with_no_server(self):
        body = jobs(read("ci.yml"))["windows-data"]
        windows = DatabaseServersTests.named_steps(body)
        self.assertIn("Publish the data test app", windows)
        self.assertIn("Data test app (no server)", windows)
        publish_at, publish = windows["Publish the data test app"]
        run_at, run = windows["Data test app (no server)"]
        self.assertLess(publish_at, run_at)
        self.assertLess(run_at, windows["Summary"][0])
        self.assertIn("        id: data-aot", publish)
        self.assertIn("        if: ${{ matrix.part == 'aot' }}", publish)
        self.assertTrue([line for line in publish if line.startswith("        run:") and "-r win-x64" in line], publish)
        self.assertIn("        if: ${{ !cancelled() && steps.data-aot.outcome == 'success' }}", run)
        self.assertIn("        timeout-minutes: 10", run)
        run_lines = [line for line in run if line.startswith("        run:")]
        self.assertEqual(len(run_lines), 1)
        self.assertIn("darkraise-data-tests.exe", run_lines[0])
        self.assertIn("--results", run_lines[0])
        self.assertRegex(run_lines[0], r"--minimum-expected-tests 19(\s|'|$)")
        for step in steps(body):
            self.assertNotIn("DARKRAISE_DATA_", "\n".join(step))
            if step[0] == "      - name: Data test app (no server)":
                break
        self.assertIn("--suite data-aot-no-server=", "\n".join(windows["Summary"][1]))


    def test_windows_gives_both_data_runs_the_same_time(self):
        windows = DatabaseServersTests.named_steps(jobs(read("ci.yml"))["windows-data"])
        jit = "\n".join(windows["Data tests"][1])
        native = "\n".join(windows["Data tests (NativeAOT)"][1])
        minutes = [re.search(r"(?m)^        timeout-minutes: (\d+)$", text).group(1) for text in (jit, native)]
        self.assertEqual(minutes[0], minutes[1])
        session = int(re.search(r"--timeout (\d+)s", jit).group(1))
        self.assertGreater(int(minutes[0]) * 60, session)
        self.assertGreaterEqual(session, int(minutes[0]) * 60 * 0.9)
        counts = [re.search(r"--minimum-expected-tests (\d+)", text).group(1) for text in (jit, native)]
        self.assertEqual(counts[0], counts[1])


class FrameworkTestsStepsTests(unittest.TestCase):
    DLL = "tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll"
    MINIMUM = re.compile(r"--minimum-expected-tests (\d+)")
    # Skipped tests do not count toward the minimum, so it leaves out every test that can skip.
    FILTER = "--not-trait Category=Timing --not-trait Category=RemoteServer --minimum-expected-tests 12209"
    # The push run's pool leaves the renderer's tests to the webview job; macOS and the aot legs run them.
    POOL_FILTER = (
        "--not-trait Category=Timing --not-trait Category=Webview --not-trait Category=RemoteServer"
        " --minimum-expected-tests 12209"
    )
    # The native build is two, one for each part of the suite, and each part has a floor of its own.
    PART_FILTER = POOL_FILTER.replace("12209", "${{ matrix.minimum }}")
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

    def test_the_framework_jobs_build_publish_and_run_the_framework_tests(self):
        linux, published = self.named("framework-jit"), self.named("framework-aot")
        portable = jobs(read("portable-tests.yml"))
        self.assertNotIn("aot-framework", portable)
        for job, named, minutes, order in (
            ("framework-jit", linux, "15", ["Build the framework tests", "Framework tests (JIT)"]),
            ("framework-aot", published, "15", ["Publish the framework tests", "Framework tests (linux-x64)"]),
        ):
            with self.subTest(job=job):
                positions = [named[name][0] for name in order if name in named]
                self.assertEqual(len(positions), len(order), sorted(named))
                self.assertEqual(positions, sorted(positions))
                body = portable[job]
                setup = next(i for i, step in enumerate(steps(body)) if step[0] == "      - uses: ./.github/actions/setup-dotnet")
                self.assertGreater(positions[0], setup)
                self.assertFalse([name for name in named if name.startswith("Publish the data") or "database servers" in name])
                self.assertEqual(job_value(body, "if"), "${{ inputs.only == '' || inputs.only == 'remote' }}")
                self.assertEqual(job_value(body, "timeout-minutes"), minutes)
                # Neither host waits for the other or hides it.
                self.assertIsNone(job_value(body, "needs"))

        build = self.text(linux, "Build the framework tests")
        self.assertIn("        id: core-tests", build)
        self.assertNotIn("        if:", build)
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2", build)

        jit = self.text(linux, "Framework tests (JIT)")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests.outcome == 'success' }}", jit)
        self.assertIn("        timeout-minutes: 6", jit)
        command = self.jit_line(jit, "core-tests")
        self.assertIn(self.POOL_FILTER, command)
        self.assertIn("--report-trx --report-trx-filename core-tests.trx", command)
        self.assertIn('--journal "$RUNNER_TEMP/core-tests.journal"', command)
        self.assertIn(f'dotnet {self.DLL} --list-tests json > "$RUNNER_TEMP/core-tests.list.json"', jit)

        # The publish has no build before it, so its bound holds both.
        publish = self.text(published, "Publish the framework tests")
        self.assertIn("        id: core-tests-aot", publish)
        self.assertIn("        timeout-minutes: 8", publish)
        self.assertNotIn("        if:", publish)
        self.assertIn(
            'dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64'
            ' -o "$RUNNER_TEMP/core-tests-aot" -m:2 -p:FrameworkTestsPart=${{ matrix.part }}',
            publish,
        )

        native = self.text(published, "Framework tests (linux-x64)")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests-aot.outcome == 'success' }}", native)
        self.assertIn("        timeout-minutes: 4", native)
        self.assertIn('"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests"', native)
        native_command = self.flat(native)
        self.assertIn(
            f'"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests" {self.PART_FILTER}'
            ' --results-directory "$GITHUB_WORKSPACE/test-results/core-tests-aot"'
            ' --report-trx --report-trx-filename core-tests-aot.trx --journal "$RUNNER_TEMP/core-tests-aot.journal"',
            native_command,
        )
        self.assertIn(
            '"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests" --list-tests json > "$RUNNER_TEMP/core-tests-aot.list.json"',
            native,
        )

    def test_the_native_parts_have_floors_that_hold_the_whole(self):
        body = jobs(read("portable-tests.yml"))["framework-aot"]
        text = "\n".join(body)
        self.assertIn("    name: framework-aot (${{ matrix.part }})", body)
        # One part that fails does not hide what the other says.
        self.assertIn("      fail-fast: false", body)
        parts = dict(re.findall(r"(?m)^          - part: (\w+)\n            minimum: (\d+)$", text))
        self.assertEqual(["ssh", "remote", "others"], list(parts))
        self.assertEqual(3, text.count("- part:"))
        whole = int(self.minimum(self.text(self.named("framework-jit"), "Framework tests (JIT)")))
        self.assertGreaterEqual(sum(map(int, parts.values())), whole)
        for part, minimum in parts.items():
            self.assertGreaterEqual(int(minimum), 1000, part)
        # The project knows the parts, and refuses any other.
        with open(os.path.join(ROOT, "tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj"), encoding="utf-8") as handle:
            project = handle.read()
        self.assertEqual(set(parts), set(re.findall(r"'\$\(FrameworkTestsPart\)' == '(\w+)'", project)))
        self.assertIn('<Error Text="FrameworkTestsPart is ', project)

    def test_the_pool_measures_coverage_outside_the_compared_runs(self):
        for job in ("framework-jit", "framework-aot", "framework-agree"):
            self.assertNotIn("Framework coverage", self.named(job))
        pool = self.named("framework-coverage")
        self.assertLess(pool["Build"][0], pool["Framework coverage"][0])
        self.assertIn("        id: core-tests", self.text(pool, "Build"))
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2", self.text(pool, "Build"))
        coverage = self.text(pool, "Framework coverage")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests.outcome == 'success' }}", coverage)
        command = self.jit_line(coverage, "core-tests-coverage")
        self.assertIn("--coverage --coverage-output-format cobertura --coverage-output core-tests.cobertura.xml", command)
        self.assertNotIn("--report-trx", command)
        self.assertIn(self.POOL_FILTER, command)
        self.assertEqual(self.minimum(coverage), self.minimum(self.text(self.named("framework-jit"), "Framework tests (JIT)")))
        self.assertIn(
            "grep -q 'src/Darkraise/' \"$GITHUB_WORKSPACE/test-results/core-tests-coverage/core-tests.cobertura.xml\"",
            coverage,
        )
        for name in ("portable-tests.yml", "ci.yml"):
            for job, body in jobs(read(name)).items():
                for step_name, (_, step) in DatabaseServersTests.named_steps(body).items():
                    if (name, job, step_name) != ("portable-tests.yml", "framework-coverage", "Framework coverage"):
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
            step_script(self.named("framework-jit")["Rebuild reports from journals"][1]),
            [("$RUNNER_TEMP/core-tests.journal", "test-results/core-tests/core-tests.trx", self.EMPTY_TRX)],
        )
        self.assertIn("--results test-results/core-tests/core-tests.trx", rebuilt)
        for content, calls in ((self.EMPTY_TRX, 1), (None, 1), (self.PASSED_TRX, 0)):
            with self.subTest(native=content):
                # The published host rebuilds its own report.
                rebuilt = self.rebuilt(
                    step_script(self.named("framework-aot")["Rebuild the native report from its journal"][1]),
                    [("$RUNNER_TEMP/core-tests-aot.journal", "test-results/core-tests-aot/core-tests-aot.trx", content)],
                    stubs=["core-tests-aot/darkraise-core-tests"],
                )
                self.assertEqual(calls, len(rebuilt.splitlines()), rebuilt)
                self.assertEqual(calls, rebuilt.count("--results test-results/core-tests-aot/core-tests-aot.trx"), rebuilt)
        rebuilt = self.rebuilt(
            step_script(self.named("aot-app")["Rebuild the AOT app report from its journal"][1]),
            [
                ("test-results/aot/aot.trx.journal", "test-results/aot/aot.trx", None),
                ("test-results/aot-v3/aot.trx.journal", "test-results/aot-v3/aot.trx", self.PASSED_TRX),
            ],
        )
        self.assertIn("--results test-results/aot/aot.trx", rebuilt)
        self.assertNotIn("aot-v3", rebuilt)
        rebuilt = self.rebuilt(
            step_script(self.named("remote")["Rebuild the Remote reports from their journals"][1]),
            [
                ("$RUNNER_TEMP/remote.journal", "test-results/remote/remote.trx", self.PASSED_TRX),
                ("$RUNNER_TEMP/remote-aot.journal", "test-results/remote-aot/remote-aot.trx", self.EMPTY_TRX),
            ],
        )
        self.assertIn("--results test-results/remote-aot/remote-aot.trx", rebuilt)
        self.assertNotIn("remote.trx", rebuilt)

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
        script = step_script(self.named("aot-tests", "ci.yml")["Rebuild the report from its journal"][1])
        for expression, value in (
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
        app = self.named("aot-app")
        app_at, app_step = app["Rebuild the AOT app report from its journal"]
        self.assertGreater(app_at, app["AOT tests (linux-x64, x86-64-v3)"][0])
        self.assertIn("        if: ${{ !cancelled() }}", app_step)
        self.assertGreater(app["Summary"][0], app_at)
        app_script = step_script(app_step)
        self.assertIn("for report in test-results/aot/aot.trx test-results/aot-v3/aot.trx; do", app_script)
        self.assertIn('journal="$report.journal"', app_script)

        rebuilds = [(app_step, app_script, self.DLL)]
        for job, run, rebuild, suite, host, listed in (
            ("framework-jit", "Framework tests (JIT)", "Rebuild reports from journals", "core-tests", self.DLL, "core-tests"),
            (
                "framework-aot",
                "Framework tests (linux-x64)",
                "Rebuild the native report from its journal",
                "core-tests-aot",
                '"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests"',
                "core-tests-aot-${{ matrix.part }}",
            ),
        ):
            with self.subTest(job=job):
                named = self.named(job)
                self.assertIn(rebuild, named)
                at, step = named[rebuild]
                self.assertGreater(at, named[run][0])
                self.assertIn(f"        if: ${{{{ !cancelled() && steps.{suite}.outcome == 'success' }}}}", step)
                script = step_script(step)
                self.assertIn(f'journal="$RUNNER_TEMP/{suite}.journal" report="test-results/{suite}/{suite}.trx"', script)
                rebuilds.append((step, script, host))
                self.assertGreater(named["Summary"][0], at)
                # A suite whose host was built is listed even with no report, so the table shows it as `no results`.
                self.assertIn(
                    f'if [ "${{{{ steps.{suite}.outcome }}}}" = success ]; then'
                    f" suites+=(--suite {listed}=test-results/{suite}); fi",
                    step_script(named["Summary"][1]),
                )
        for rebuild, text, host in rebuilds:
            self.assertNotIn("continue-on-error", "\n".join(rebuild))
            self.assertIn(host, text)
            self.assertIn('--report-from "$journal" --results "$report" || true', text)
            self.assertIn('[ -f "$journal" ] && ! grep -qs \'<UnitTestResult \' "$report"', text)
            for line in text.splitlines():
                if "--report-from" in line:
                    self.assertTrue(line.rstrip().endswith("|| true"), line)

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
        self.assertEqual(self.minimum(jit), self.minimum(self.text(self.named("framework-jit"), "Framework tests (JIT)")))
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

    def test_the_framework_jobs_fetch_every_corpus_the_framework_tests_read(self):
        with open(os.path.join(ROOT, "tests", "assets", "verification", "register.json"), encoding="utf-8") as f:
            stored = {asset["id"] for asset in json.load(f)["assets"] if asset["storage"] == "lfs"}
        read_by_tests = set()
        for folder, _, files in os.walk(os.path.join(ROOT, "tests", "Darkraise.Core.Tests")):
            if {"bin", "obj"} & set(os.path.relpath(folder, ROOT).split(os.sep)):
                continue
            for name in files:
                if name.endswith(".cs"):
                    with open(os.path.join(folder, name), encoding="utf-8") as f:
                        found = re.findall(r'verification(?:/|", ")conformance(?:/|", ")([\w-]+)', f.read())
                    read_by_tests |= {f"conformance.{corpus}" for corpus in found}
        self.assertEqual(set(FRAMEWORK_LFS_ASSETS), read_by_tests & stored)

    def test_aot_dispatch_legs_publish_and_run_the_framework_tests(self):
        """One native build of them all took over 15 minutes on each of the three systems: nine jobs hold a part of one each."""
        all_jobs = jobs(read("ci.yml"))
        self.assertNotIn("Darkraise.Core.Tests.csproj -c Release -r", "\n".join(all_jobs["aot"]))
        body = all_jobs["aot-tests"]
        text = "\n".join(body) + "\n"
        self.assertEqual(job_value(body, "if"), job_value(all_jobs["aot"], "if"))
        self.assertIn("        rid: [win-x64, linux-arm64, osx-arm64]\n        part: [ssh, remote, others]\n", text)
        legs = re.findall(r"- rid: (\S+)\n\s+os: (\S+)\n\s+python: (\S+)\n\s+tests_exe: (\S+)", text)
        self.assertEqual(
            legs,
            [
                ("win-x64", "windows-latest", "python", "darkraise-core-tests.exe"),
                ("linux-arm64", "ubuntu-24.04-arm", "python3", "darkraise-core-tests"),
                ("osx-arm64", "macos-latest", "python3", "darkraise-core-tests"),
            ],
        )
        # The same parts with the same floors as in the push run, which together are the floor of a whole run.
        floors = re.compile(r"(?m)^          - part: (\w+)\n            minimum: (\d+)$")
        parts = floors.findall(text)
        self.assertEqual(parts, floors.findall("\n".join(jobs(read("portable-tests.yml"))["framework-aot"])))
        whole = self.minimum(self.text(self.named("framework-jit"), "Framework tests (JIT)"))
        self.assertEqual(sum(int(floor) for _, floor in parts), int(whole))

        named = DatabaseServersTests.named_steps(body)
        self.assertIn("tools/ci-tool-check.sh clang git-lfs", self.text(named, "Tool check"))
        self.assertIn("if: matrix.rid == 'linux-arm64'", self.text(named, "Tool check"))
        lfs = self.text(named, "LFS objects")
        self.assertNotIn("\n        if:", lfs)
        self.assertIn("git lfs install --local --skip-smudge", lfs)
        self.assertIn(FRAMEWORK_LFS_INCLUDE.removeprefix("$(python3 ").removesuffix(")") + " | tr -d '\\r'", lfs)
        order = [
            "LFS objects",
            "Publish the framework tests",
            "Framework tests (${{ matrix.rid }})",
            "Rebuild the report from its journal",
            "Upload framework test results",
        ]
        positions = [named[name][0] for name in order if name in named]
        self.assertEqual(len(positions), len(order), sorted(named))
        self.assertEqual(positions, sorted(positions))
        for name in order[:4]:
            self.assertIn("        shell: bash", named[name][1], name)

        publish = self.text(named, "Publish the framework tests")
        self.assertIn("        id: core-tests-publish", publish)
        self.assertIn("        timeout-minutes: 20", publish)
        self.assertIn("          RunAnalyzers: false", publish)
        self.assertIn(
            "dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r ${{ matrix.rid }}"
            ' -o "$RUNNER_TEMP/core-tests-${{ matrix.rid }}" -m:2 -p:FrameworkTestsPart=${{ matrix.part }}',
            publish,
        )

        run = self.text(named, "Framework tests (${{ matrix.rid }})")
        self.assertIn("if: ${{ !cancelled() && steps.core-tests-publish.outcome == 'success' }}", run)
        self.assertIn("        timeout-minutes: 15", run)
        self.assertIn(
            '"$RUNNER_TEMP/core-tests-${{ matrix.rid }}/${{ matrix.tests_exe }}" '
            + self.FILTER.replace(whole, "${{ matrix.minimum }}")
            + ' --results-directory "$GITHUB_WORKSPACE/test-results/core-tests-aot/${{ matrix.rid }}"'
            " --report-trx --report-trx-filename core-tests-aot.trx"
            ' --journal "$RUNNER_TEMP/core-tests-aot-${{ matrix.rid }}.journal"',
            self.flat(run),
        )

        # The check app's job publishes no test host any more: the JIT host rebuilds its reports.
        rebuild = self.text(DatabaseServersTests.named_steps(all_jobs["aot"]), "Rebuild reports from journals")
        self.assertIn("        if: ${{ !cancelled() }}\n", rebuild)
        self.assertIn(
            "dotnet run --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --"
            ' --report-from "$journal" --results "$report" || true',
            rebuild,
        )

        framework_upload = self.text(named, "Upload framework test results")
        self.assertIn("        if: always()", framework_upload)
        self.assertIn("name: core-tests-aot-${{ matrix.rid }}-${{ matrix.part }}", framework_upload)
        self.assertIn("path: test-results/core-tests-aot", framework_upload)
        self.assertIn(
            'if [ "${{ steps.core-tests-publish.outcome }}" = success ]; then suites+=(--suite core-tests-aot-',
            self.text(named, "Summary"),
        )

    def test_the_windows_job_runs_the_sqlite_engine_tests_against_the_reference_tool(self):
        windows = self.named("windows", "ci.yml")
        self.assertEqual(windows["Build"][0] + 1, windows["SQLite engine tests"][0])
        step = self.text(windows, "SQLite engine tests")
        self.assertIn('DARKRAISE_SQLITE3="$(python tools/data/sqlite_reference.py fetch)"', step)
        self.assertIn('"FullyQualifiedName~Darkraise.Tests.Data.Drivers.Sqlite"', step)
        self.assertIn("--exclude-trait Category=SqliteFaults", step)
        self.assertIn('--suite sqlite="$GITHUB_WORKSPACE/test-results/sqlite"', self.text(windows, "Summary"))

    def test_the_windows_job_runs_both_core_hosts(self):
        windows = self.named("windows", "ci.yml")
        core = self.text(windows, "Core tests")
        self.assertIn("tools/test.sh --project core --program ${{ matrix.program }}", core)
        programs = re.findall(r"program: (\w+) \}", "\n".join(jobs(read("ci.yml"))["windows"]))
        self.assertEqual(["tests", "framework", "acceptance"], programs)
        self.assertIn('--trx "$GITHUB_WORKSPACE/test-results/core"', core)
        self.assertIn('--suite core="$GITHUB_WORKSPACE/test-results/core"', self.text(windows, "Summary"))

    def test_the_windows_job_keeps_its_results_after_a_green_run(self):
        # An epic's Verify reads named Windows tests from the uploaded TRX, so a green run keeps it too.
        upload = self.text(self.named("windows", "ci.yml"), "Upload test results")
        self.assertIn("if: always()", upload)
        self.assertIn("path: test-results", upload)
        self.assertIn("retention-days: 7", upload)


class FrameworkAgreeTests(unittest.TestCase):
    """The framework-agree job of portable-tests.yml, and what the framework jobs upload for it: the run under the JIT, and
    the three parts of the native run."""

    PARTS = ("ssh", "remote", "others")
    # Per job: its suite, what its artifact's name has after `<suite>-results`, how its steps name the host, and the download
    # of each artifact: the step, its id, what stands for the part in the name, and the folder.
    SUITES = (
        ("framework-jit", "core-tests", "", "JIT", [("Download core-tests-results", "jit-results", "", "core-tests")]),
        (
            "framework-aot",
            "core-tests-aot",
            "-${{ matrix.part }}",
            "native",
            [
                (f"Download core-tests-aot-results ({part})", f"aot-{part}-results", f"-{part}", f"core-tests-aot/{part}")
                for part in PARTS
            ],
        ),
    )
    COMPARED_IF = (
        "        if: ${{ !cancelled() && steps.jit-results.outcome == 'success' && steps.aot-ssh-results.outcome == 'success'"
        " && steps.aot-remote-results.outcome == 'success' && steps.aot-others-results.outcome == 'success' }}"
    )
    ORDER = [
        "Download core-tests-results",
        "Download core-tests-aot-results (ssh)",
        "Download core-tests-aot-results (remote)",
        "Download core-tests-aot-results (others)",
        "Framework runs agree",
        "Framework outcomes agree by test ID",
    ]

    def setUp(self):
        self.portable = jobs(read("portable-tests.yml"))
        self.agree = DatabaseServersTests.named_steps(self.portable["framework-agree"])

    def test_the_job_waits_for_both_hosts_and_runs_whatever_their_tests_did(self):
        body = self.portable["framework-agree"]
        self.assertEqual(job_value(body, "needs"), "[framework-jit, framework-aot]")
        self.assertEqual(job_value(body, "if"), "${{ (inputs.only == '' || inputs.only == 'remote') && !cancelled() }}")
        self.assertEqual(job_value(body, "timeout-minutes"), "5")
        self.assertEqual(list(self.agree), self.ORDER)

    def test_each_host_uploads_its_report_its_listing_and_its_journal(self):
        for job, suite, part, host, downloads in self.SUITES:
            with self.subTest(job=job):
                named = DatabaseServersTests.named_steps(self.portable[job])
                gather_at, gather = named[f"Gather the {host} run"]
                upload_at, upload = named[f"Upload {suite}-results"]
                run = "Framework tests (JIT)" if suite == "core-tests" else "Framework tests (linux-x64)"
                rebuild = next(at for name, (at, _) in named.items() if name.startswith("Rebuild "))
                # A rebuilt report would hide from the comparison that the host wrote none.
                self.assertEqual([named[run][0] + 1, named[run][0] + 2, named[run][0] + 3], [gather_at, upload_at, rebuild])
                self.assertEqual(
                    step_script(gather).strip().splitlines(),
                    [
                        f"mkdir -p test-results/{suite}",
                        f'cp "$RUNNER_TEMP/{suite}.journal" "$RUNNER_TEMP/{suite}.list.json" test-results/{suite}/',
                    ],
                )
                for step in (gather, upload):
                    self.assertIn(f"        if: ${{{{ !cancelled() && steps.{suite}.outcome == 'success' }}}}", step)
                    self.assertNotIn("continue-on-error", "\n".join(step))
                self.assertIn("        uses: actions/upload-artifact@v4", upload)
                self.assertIn(f"          name: {suite}-results{part}-${{{{ env.DATA_CALL }}}}", upload)
                self.assertIn(f"          path: test-results/{suite}", upload)
                self.assertIn("          if-no-files-found: error", upload)

                for name, step_id, which, folder in downloads:
                    download = self.agree[name][1]
                    self.assertIn(f"        id: {step_id}", download)
                    self.assertIn("        uses: actions/download-artifact@v4", download)
                    # A download by name fails when the artifact is missing; one by pattern would find nothing and pass.
                    self.assertIn(f"          name: {suite}-results{which}-${{{{ env.DATA_CALL }}}}", download)
                    self.assertNotIn("pattern:", "\n".join(download))
                    self.assertIn(f"          path: test-results/{folder}", download)
        self.assertNotIn("continue-on-error", "\n".join(self.portable["framework-agree"]))
        for name in self.ORDER[1:4]:
            self.assertIn("        if: ${{ !cancelled() }}", self.agree[name][1])

    def test_the_runs_are_compared_by_counts_uids_and_outcomes(self):
        runs, outcomes = (self.agree[name][1] for name in self.ORDER[4:])
        for step in (runs, outcomes):
            self.assertIn(self.COMPARED_IF, step)
        self.assertEqual(
            step_script(runs).strip().splitlines(),
            [
                "python3 tools/ci-summary.py --same-counts core-tests=test-results/core-tests"
                " core-tests-aot=test-results/core-tests-aot",
                "python3 tools/ci-list-uids.py test-results/core-tests/core-tests.list.json \\",
                "  test-results/core-tests-aot/ssh/core-tests-aot.list.json"
                " test-results/core-tests-aot/remote/core-tests-aot.list.json \\",
                "  test-results/core-tests-aot/others/core-tests-aot.list.json",
            ],
        )
        self.assertEqual(
            step_script(outcomes).strip().splitlines(),
            [
                "python3 tools/ci-journal-outcomes.py test-results/core-tests/core-tests.journal \\",
                "  test-results/core-tests-aot/ssh/core-tests-aot.journal"
                " test-results/core-tests-aot/remote/core-tests-aot.journal \\",
                "  test-results/core-tests-aot/others/core-tests-aot.journal",
            ],
        )

    def test_a_missing_or_different_file_fails_the_comparison(self):
        # The JIT host ran the tests a, b and c; natively each is in a part of its own.
        scripts = [step_script(self.agree[name][1]) for name in self.ORDER[4:]]
        trx = '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{}</Results></TestRun>'

        def files(uids, outcome="Passed"):
            journal = [f"darkraise-journal\t1\t{len(uids)}", *(f"case\t{uid}\t{uid.upper()}" for uid in uids)]
            journal += [f"start\t{uid}\nend\t{uid}\t{outcome}\t1\t\t" for uid in uids]
            return {
                "trx": trx.format("".join(f'<UnitTestResult testName="{uid}" outcome="Passed" />' for uid in uids)),
                "list.json": json.dumps({"tests": [{"uid": uid} for uid in uids]}),
                "journal": "\n".join(journal) + "\n",
            }

        with tempfile.TemporaryDirectory() as work:
            shutil.copytree(os.path.join(ROOT, "tools"), os.path.join(work, "tools"), ignore=lambda *_: ["tests", "remote", "data"])
            for part, broken, content, expected in (
                ("remote", None, None, [0, 0]),
                ("ssh", "trx", None, [1, 0]),
                ("ssh", "list.json", None, [1, 0]),
                ("ssh", "journal", None, [0, 1]),
                ("remote", "trx", None, [1, 0]),
                ("others", "trx", None, [1, 0]),
                ("others", "trx", trx.format(""), [1, 0]),
                ("remote", "list.json", None, [1, 0]),
                ("others", "list.json", None, [1, 0]),
                ("others", "list.json", files("d")["list.json"], [1, 0]),
                ("remote", "journal", None, [0, 1]),
                ("others", "journal", None, [0, 1]),
                ("others", "journal", files("c", "Failed")["journal"], [0, 1]),
                # A test that is in no part, one that is in no list, and one that is in two parts.
                ("others", "all", files(""), [1, 1]),
                ("others", "all", files("d"), [1, 1]),
                ("others", "all", files("ac"), [1, 1]),
                ("others", "all", dict.fromkeys(files("c")), [1, 1]),
            ):
                with self.subTest(part=part, broken=broken, content=content):
                    shutil.rmtree(os.path.join(work, "test-results"), ignore_errors=True)
                    for folder, uids in (
                        ("core-tests", "abc"),
                        ("core-tests-aot/ssh", "a"),
                        ("core-tests-aot/remote", "b"),
                        ("core-tests-aot/others", "c"),
                    ):
                        written = files(uids)
                        if broken is not None and folder.endswith(part):
                            written.update(content if broken == "all" else {broken: content})
                        os.makedirs(os.path.join(work, "test-results", folder))
                        for extension, text in written.items():
                            if text is not None:
                                path = os.path.join(work, "test-results", folder, f"{folder.split('/')[0]}.{extension}")
                                with open(path, "w", encoding="utf-8", newline="\n") as handle:
                                    handle.write(text)
                    codes = [
                        subprocess.run(["bash", "-e", "-c", script], cwd=work, capture_output=True, text=True, timeout=60).returncode
                        for script in scripts
                    ]
                    self.assertEqual(expected, codes)


class WindowsMySqlTests(unittest.TestCase):
    """A35: the Windows dispatch starts MySQL 8.4 from the pinned zip beside the PostgreSQL cluster."""

    SERVERS = "${{ runner.temp }}/data-servers.json"
    ZIP = "${{ runner.temp }}/mysql-zip/mysql-8.4.zip"

    def windows(self):
        return DatabaseServersTests.named_steps(jobs(read("ci.yml"))["windows-data"])

    def text(self, windows, name):
        self.assertIn(name, windows)
        return "\n".join(windows[name][1])

    def test_the_pinned_zip_is_cached_downloaded_checked_and_started(self):
        windows = self.windows()
        cache = self.text(windows, "Restore the MySQL zip")
        self.assertIn("uses: actions/cache@v4", cache)
        self.assertIn("        id: mysql-zip", cache)
        self.assertIn("hashFiles('tools/data/mysql/windows-8.4.json')", cache)
        self.assertIn("path: ${{ runner.temp }}/mysql-zip", cache)
        download = self.text(windows, "Download the MySQL zip")
        self.assertIn("steps.mysql-zip.outputs.cache-hit != 'true'", download)
        for text in ("tools/data/mysql/windows-8.4.json", ".url", ".archive_url", self.ZIP):
            self.assertIn(text, download)
        # MySQL's download servers answer PowerShell's default User-Agent with 403 (hosted runner, 2026-12-11).
        self.assertIn("curl.exe --fail", download)
        self.assertEqual(download.count("curl.exe"), download.count("--retry-all-errors"))
        self.assertNotIn("Invoke-WebRequest -Uri", download)
        start = self.text(windows, "Start MySQL server")
        self.assertIn("        id: data-mysql", start)
        self.assertIn("steps.data-server.outcome == 'success'", start)
        self.assertIn(f'servers.py native-up --provider mysql --version 8.4 --zip "{self.ZIP}" --out "{self.SERVERS}"', start)
        self.assertNotIn("DARKRAISE_DATA_", start)
        order = ["Installed server state", "Start database server", "Restore the MySQL zip", "Download the MySQL zip",
                 "Start MySQL server", "Data tests", "Data tests (NativeAOT)", "Data sample (win-x64)",
                 "Stop database server", "Installed server unchanged"]
        positions = [windows[name][0] for name in order]
        self.assertEqual(positions, sorted(positions))

    def test_the_suites_require_mysql_and_the_sample_runs_on_it(self):
        windows = self.windows()
        for name in ("Data tests", "Data tests (NativeAOT)"):
            self.assertIn("          DARKRAISE_DATA_REQUIRE: postgres-17,mysql-8.4,sqlserver-express", windows[name][1], name)
            self.assertIn("steps.data-mysql.outcome == 'success'", self.text(windows, name), name)
        sample = self.text(windows, "Data sample (win-x64)")
        for text in ("mysql-8.4", "DARKRAISE_SAMPLE_PROVIDER", "database-absent", "--database darkraise_sample", "postgres-17"):
            self.assertIn(text, sample)
        stop = self.text(windows, "Stop database server")
        self.assertIn(f'native-down --out "{self.SERVERS}"', stop)

    def test_the_installed_mysql_service_and_its_configuration_are_compared(self):
        windows = self.windows()
        for name in ("Installed server state", "Installed server unchanged"):
            text = self.text(windows, name)
            self.assertIn("Get-CimInstance -ClassName Win32_Service", text, name)
            self.assertIn("mysqld", text, name)
            self.assertIn("--defaults-file", text, name)
            self.assertIn("Get-FileHash", text, name)
        self.assertIn("the installed PostgreSQL, MySQL or SQL Server server changed", self.text(windows, "Installed server unchanged"))


class WindowsDispatchTests(unittest.TestCase):
    """A8, A33: the Windows dispatch installs SQL Server 2022 Express from the pinned offline media beside MySQL."""

    SERVERS = "${{ runner.temp }}/data-servers.json"
    INSTALLER = "${{ runner.temp }}/sqlserver-media/SQLEXPR_x64_ENU.exe"

    def windows(self):
        return DatabaseServersTests.named_steps(jobs(read("ci.yml"))["windows-data"])

    def text(self, windows, name):
        self.assertIn(name, windows)
        return "\n".join(windows[name][1])

    def test_express_step(self):
        windows = self.windows()
        cache = self.text(windows, "Restore the SQL Server Express media")
        self.assertIn("uses: actions/cache@v4", cache)
        self.assertIn("        id: sqlserver-media", cache)
        self.assertIn("hashFiles('tools/data/sqlserver/windows-2022-express.json')", cache)
        self.assertIn("path: ${{ runner.temp }}/sqlserver-media", cache)
        download = self.text(windows, "Download the SQL Server Express media")
        self.assertIn("steps.sqlserver-media.outputs.cache-hit != 'true'", download)
        for text in ("tools/data/sqlserver/windows-2022-express.json", "$pin.url", self.INSTALLER, "curl.exe --fail", "--retry-all-errors"):
            self.assertIn(text, download)
        start = self.text(windows, "Start SQL Server Express")
        self.assertIn("        id: data-sqlserver", start)
        self.assertIn("steps.data-server.outcome == 'success'", start)
        self.assertIn(
            f'servers.py native-up --provider sqlserver --installer "{self.INSTALLER}" --out "{self.SERVERS}"', start)
        self.assertNotIn("DARKRAISE_DATA_", start)
        for name in ("Data tests", "Data tests (NativeAOT)"):
            self.assertIn("          DARKRAISE_DATA_REQUIRE: postgres-17,mysql-8.4,sqlserver-express", windows[name][1], name)
            self.assertIn("steps.data-sqlserver.outcome == 'success'", self.text(windows, name), name)
        order = ["Installed server state", "Start database server", "Start MySQL server",
                 "Restore the SQL Server Express media", "Download the SQL Server Express media", "Start SQL Server Express",
                 "Data tests", "Data tests (NativeAOT)", "Stop database server", "Installed server unchanged"]
        positions = [windows[name][0] for name in order]
        self.assertEqual(positions, sorted(positions))
        for name in ("Installed server state", "Installed server unchanged"):
            self.assertIn("sqlservr", self.text(windows, name), name)
        self.assertIn("the installed PostgreSQL, MySQL or SQL Server server changed",
                      self.text(windows, "Installed server unchanged"))


CAPTURES_STEPS = (
    "Refuse combined inputs",
    "actions/checkout@v4",
    "Validate the capture inputs",
    "actions/setup-dotnet@v4",
    "Captures",
    "actions/upload-artifact@v4",
    "Shut down the build server",
)
CAPTURES_REFUSAL_IF = (
    "${{ inputs.references != '' || inputs.corpus || inputs.bench || inputs.fuzz != '' || inputs.scenes }}"
)
CAPTURES_REFUSAL = (
    "::error::captures runs only beside windows, macos and aot: unset references, corpus, bench, fuzz and scenes"
)
# Every input a changed condition reads, at its dispatch default; GitHub's empty default is '', never None.
DISPATCH_DEFAULTS = dict(
    windows=False, macos=False, references="", corpus=False, bench=False, bench_rows="", fuzz="", aot=False,
    scenes=False, scenes_args="", captures="", captures_args="",
)


def ci_yaml():
    import yaml

    with open(os.path.join(WORKFLOWS, "ci.yml"), encoding="utf-8") as f:
        return yaml.safe_load(f)


def step_label(step):
    return step.get("name") or step.get("uses")


class CapturesJobTests(unittest.TestCase):
    def setUp(self):
        self.ci = ci_yaml()
        self.job = self.ci["jobs"].get("captures")
        self.assertIsNotNone(self.job, "ci.yml has no captures job")
        self.steps = self.job["steps"]

    def step(self, name):
        found = [s for s in self.steps if step_label(s) == name]
        self.assertEqual(1, len(found), name)
        return found[0]

    @staticmethod
    def evaluate(expression, event="workflow_dispatch", **inputs):
        from test_aot_matrix_acceptance import eval_condition

        return eval_condition(str(expression), event, **dict(DISPATCH_DEFAULTS, **inputs))

    def test_inputs_and_job(self):
        inputs = (self.ci.get("on") or self.ci[True])["workflow_dispatch"]["inputs"]
        names = list(inputs)
        self.assertEqual(names.index("scenes_args") + 1, names.index("captures"))
        self.assertEqual(names.index("captures") + 1, names.index("captures_args"))
        self.assertEqual(
            "Capture these demo pages (labels or indexes, comma-separated; or --showcase) in dark and light on windows-latest.",
            inputs["captures"]["description"],
        )
        self.assertEqual(
            "Capture options (--preset, --density, --state, --size); empty for the defaults.",
            inputs["captures_args"]["description"],
        )
        for name in ("captures", "captures_args"):
            self.assertEqual("string", inputs[name]["type"])
            self.assertEqual("", inputs[name]["default"])
        self.assertEqual("github.event_name != 'push' && inputs.captures != ''", self.job["if"])
        self.assertEqual("windows-latest", self.job["runs-on"])
        self.assertEqual(60, self.job["timeout-minutes"])
        self.assertEqual(list(CAPTURES_STEPS), [step_label(s) for s in self.steps])
        for index in (0, 2, 4, 6):
            self.assertEqual("bash", self.steps[index].get("shell"), step_label(self.steps[index]))
        refusal = self.steps[0]
        self.assertEqual(CAPTURES_REFUSAL_IF, refusal["if"])
        self.assertIn(CAPTURES_REFUSAL, refusal["run"])
        self.assertIn("exit 1", refusal["run"].splitlines())
        self.assertFalse(self.steps[1]["with"]["lfs"])
        self.assertEqual("10.0.x", self.steps[3]["with"]["dotnet-version"])
        upload = self.steps[5]
        self.assertEqual("always()", upload["if"])
        self.assertEqual(
            {
                "name": "captures",
                "path": "${{ runner.temp }}/captures",
                "retention-days": 30,
                "if-no-files-found": "warn",
                "overwrite": True,
            },
            upload["with"],
        )
        self.assertEqual("always()", self.steps[6]["if"])
        self.assertEqual("dotnet build-server shutdown || true", self.steps[6]["run"].strip())

    def test_values_only_through_env(self):
        for step in self.steps:
            run = step.get("run", "")
            self.assertNotIn("inputs.", run, step_label(step))
            self.assertNotIn("${{", run, step_label(step))
        for name in ("Validate the capture inputs", "Captures"):
            self.assertEqual(
                {
                    "CAPTURES": "${{ inputs.captures }}",
                    "CAPTURES_ARGS": "${{ inputs.captures_args }}",
                    "LC_ALL": "C",
                },
                self.step(name)["env"],
            )

    def run_step(self, script, cwd, captures, captures_args, extra=None):
        env = dict(os.environ, CAPTURES=captures, CAPTURES_ARGS=captures_args, LC_ALL="C", **(extra or {}))
        return subprocess.run(
            ["bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script],
            cwd=cwd, env=env, capture_output=True, text=True, timeout=60,
        )

    def test_validation_step_runs(self):
        from capture_values import ACCEPTED, REJECTED, WORKFLOW_REJECTED

        script = self.step("Validate the capture inputs")["run"]
        work = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, work)
        for captures, captures_args in ACCEPTED:
            with self.subTest(captures=captures, captures_args=captures_args):
                result = self.run_step(script, work, captures, captures_args)
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        for captures, captures_args in REJECTED + WORKFLOW_REJECTED:
            with self.subTest(captures=captures, captures_args=captures_args):
                result = self.run_step(script, work, captures, captures_args)
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                commands = [line for line in result.stdout.splitlines() if line.startswith("::")]
                self.assertEqual(1, len(commands), result.stdout)
                self.assertTrue(commands[0].startswith("::error::captures"), result.stdout)

    def captures_checkout(self, manifest, exit_code, logs=True):
        """A checkout copy whose tools/capture.sh records its argv, writes `manifest` and a PNG, and exits `exit_code`."""
        work = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, work)
        os.makedirs(os.path.join(work, "tools"))
        stub = os.path.join(work, "tools", "capture.sh")
        with open(stub, "w", encoding="utf-8", newline="\n") as f:
            f.write(
                "#!/usr/bin/env bash\n"
                'printf \'%s\\n\' "$@" > "$STUB_ARGV"\n'
                'out=""; while [ $# -gt 0 ]; do [ "$1" = --out ] && out=$2; shift; done\n'
                'mkdir -p "$out"\n'
                'if [ -f "$STUB_MANIFEST" ]; then cp "$STUB_MANIFEST" "$out/manifest.tsv"; printf png > "$out/x.png"; fi\n'
                'exit "$STUB_EXIT"\n'
            )
        os.chmod(stub, 0o755)
        if logs:
            run_dir = os.path.join(work, ".superpowers", "run")
            os.makedirs(run_dir)
            for name in ("capture-build.log", "capture-run.log"):
                with open(os.path.join(run_dir, name), "w", encoding="utf-8") as f:
                    f.write(name + "\n")
        temp = os.path.join(work, "runner-temp")
        os.makedirs(temp)
        manifest_file = os.path.join(work, "stub-manifest.tsv")
        if manifest is not None:
            with open(manifest_file, "w", encoding="utf-8", newline="") as f:
                f.write("".join(row + "\r\n" for row in manifest))
        env = {
            "RUNNER_TEMP": temp,
            "GITHUB_STEP_SUMMARY": os.path.join(work, "summary.md"),
            "STUB_ARGV": os.path.join(work, "argv.txt"),
            "STUB_MANIFEST": manifest_file,
            "STUB_EXIT": str(exit_code),
        }
        return work, env

    def run_captures(self, captures, captures_args="", manifest=None, exit_code=0, logs=True):
        work, env = self.captures_checkout(manifest, exit_code, logs)
        result = self.run_step(self.step("Captures")["run"], work, captures, captures_args, env)
        with open(env["STUB_ARGV"], encoding="utf-8") as f:
            argv = f.read().splitlines()
        summary = ""
        if os.path.exists(env["GITHUB_STEP_SUMMARY"]):
            with open(env["GITHUB_STEP_SUMMARY"], encoding="utf-8") as f:
                summary = f.read()
        return result, argv, summary, os.path.join(env["RUNNER_TEMP"], "captures")

    def test_captures_step_checks_the_manifest(self):
        card = [
            "default\tcomfortable\tdark\t3\tCard\tdefault-comfortable-dark-003-card.png\tcenter=#101010",
            "default\tcomfortable\tlight\t3\tCard\tdefault-comfortable-light-003-card.png\tcenter=#F0F0F0",
        ]
        result, argv, summary, out = self.run_captures("Card,Button", "--preset flat --size 1400x900")
        self.assertEqual(
            ["--mode", "dark,light", "--preset", "flat", "--size", "1400x900", "--out", out, "Card,Button"], argv
        )
        launcher = ["launcher\tdark\tlauncher-dark.png\tcenter=#101010", "launcher\tlight\tlauncher-light.png\tcenter=#F0F0F0"]
        result, argv, summary, out = self.run_captures("--showcase", manifest=launcher)
        self.assertEqual(["--showcase", "--out", out], argv)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("## Captures", summary)
        self.assertIn("- launcher/dark", summary.splitlines())
        result, argv, summary, out = self.run_captures("--showcase", manifest=launcher + ["settings\tdark\tERROR: boom"])
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("::error::capture error: settings dark ERROR: boom", result.stdout.splitlines())
        self.assertIn("- ERROR: boom", summary.splitlines())
        self.assertNotIn("- settings/dark", summary.splitlines())

        for exit_code in (0, 1):
            with self.subTest(logs_with_exit=exit_code):
                result, argv, summary, out = self.run_captures("Card", manifest=card, exit_code=exit_code)
                for name in ("capture-build.log", "capture-run.log"):
                    self.assertTrue(os.path.isfile(os.path.join(out, name)), name)

        result, argv, summary, out = self.run_captures("Card", manifest=card)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertNotIn("::error::", result.stdout)
        self.assertIn("## Captures", summary)
        self.assertIn("- default/comfortable/dark #3 Card", summary.splitlines())
        self.assertNotIn("\r", summary)

        failing = card + ["default\tcomfortable\tdark\t4\tButton\tERROR: boom"]
        result, argv, summary, out = self.run_captures("Card", manifest=failing)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("::error::capture error:", result.stdout)
        self.assertIn("- ERROR: boom", summary.splitlines())

        result, argv, summary, out = self.run_captures("Card,Nope", manifest=card)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("::error::no capture for page Nope", result.stdout.splitlines())
        self.assertNotIn("::error::no capture for page Card", result.stdout)
        self.assertIn("## Captures", summary)

        result, argv, summary, out = self.run_captures("3", manifest=card)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        result, argv, summary, out = self.run_captures("4", manifest=card)
        self.assertIn("::error::no capture for page 4", result.stdout.splitlines())
        padded = [
            "default\tcomfortable\tdark\t017\tCard\tdefault_comfortable_dark_017_Card.png\tcenter=#1B1D21",
            "default\tcomfortable\tlight\t017\tCard\tdefault_comfortable_light_017_Card.png\tcenter=#FFFFFF",
        ]
        for part in ("17", "017"):
            result, argv, summary, out = self.run_captures(part, manifest=padded)
            self.assertEqual(0, result.returncode, part + result.stdout + result.stderr)
        result, argv, summary, out = self.run_captures("18", manifest=padded)
        self.assertIn("::error::no capture for page 18", result.stdout.splitlines())

        result, argv, summary, out = self.run_captures("Card", manifest=card, exit_code=1)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("::error::capture.sh exited 1", result.stdout.splitlines())
        self.assertIn("## Captures", summary)

        state = [
            "default\tcomfortable\tdark\t40\tImage Editor: Surfaces [dialog-ImageSize]\tx.png\tcenter=#101010",
            "default\tcomfortable\tlight\t40\tImage Editor: Surfaces [dialog-ImageSize]\ty.png\tcenter=#F0F0F0",
        ]
        result, argv, summary, out = self.run_captures("image editor: surfaces", manifest=state)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        result, argv, summary, out = self.run_captures("image editor", manifest=state)
        self.assertIn("::error::no capture for page image editor", result.stdout.splitlines())

    def test_combinations(self):
        job_if = self.job["if"]
        refusal_if = self.steps[0]["if"]
        for name in ("windows", "macos", "aot"):
            with self.subTest(beside=name):
                self.assertTrue(self.evaluate(job_if, captures="Card", **{name: True}))
                self.assertFalse(self.evaluate(refusal_if, captures="Card", **{name: True}))
        for name, value in (("references", "png"), ("corpus", True), ("bench", True), ("fuzz", "x"), ("scenes", True)):
            with self.subTest(refused=name):
                self.assertTrue(self.evaluate(job_if, captures="Card", **{name: value}))
                self.assertTrue(self.evaluate(refusal_if, captures="Card", **{name: value}))
        # The fuzz refusal is the one that no other test pins with captures set.
        fuzz = self.ci["jobs"]["fuzz"]["steps"][0]
        self.assertTrue(self.evaluate(fuzz["env"]["COMBINED"], captures="Card"))
        self.assertFalse(self.evaluate(fuzz["env"]["COMBINED"]))
        self.assertIn("fuzz runs alone: unset windows, macos, corpus, references, bench, aot, scenes and captures", fuzz["run"])
        self.assertFalse(self.evaluate(job_if, "push"))
        self.assertFalse(self.evaluate(job_if))

    def test_portable_and_concurrency(self):
        portable_if = self.ci["jobs"]["portable"]["if"]
        self.assertEqual(PORTABLE_SKIP, portable_if)
        self.assertEqual(CONCURRENCY_GROUP, self.ci["concurrency"]["group"])
        self.assertFalse(self.evaluate(portable_if, captures="Card"))
        for name in ("macos", "aot"):
            self.assertTrue(self.evaluate(portable_if, captures="Card", **{name: True}), name)
        self.assertFalse(self.evaluate(portable_if, windows=True))
        for name in ("rest", "corpus", "macos", "aot"):
            self.assertTrue(self.evaluate(portable_if, windows=True, **{name: True}), name)
        self.assertTrue(self.evaluate(portable_if, "push"))
        self.assertTrue(self.evaluate(portable_if))


class RemoteServersTests(unittest.TestCase):
    """The remote job of portable-tests.yml: the SSH test servers, what they offer, the client audit and the behaviour
    suite on both hosts. It runs on the refs of the Remote programme alone."""

    JOB_IF = "${{ inputs.remote && (inputs.only == '' || inputs.only == 'remote') }}"
    BUILT_IF = "${{ !cancelled() && steps.core-tests.outcome == 'success' }}"
    SERVERS_FILE = '--out "$RUNNER_TEMP/remote-servers.json"'
    REMOTE_IDS = "openssh-10.6,openssh-8.9,dropbear-2026.94,dropbear-2013.60"
    REMOTE_FILTER = "--trait Category=RemoteServer --minimum-expected-tests 248"
    CORE_HOST = re.compile(r"darkraise-core-tests|Darkraise\.Core\.Tests|core-tests-\$\{\{ matrix\.rid \}\}")
    # The compiler runs before the servers start, so the two never hold memory together.
    ORDER = [
        "Remove the image's .NET",
        "Host check",
        "Build the Remote tests",
        "Publish the Remote tests",
        "Restore remote tools",
        "Remote tools",
        "Save remote tools",
        "Restore remote images",
        "Start remote servers",
        "Save remote images",
        "Remote offers",
        "Upload remote offers",
        "Remote client audit",
        "Upload remote client audit",
        "Remote tests (JIT)",
        "Remote tests (linux-x64)",
        "Remote runs agree",
        "Rebuild the Remote reports from their journals",
        "Stop remote servers",
        "Summary",
        "Shut down the build server",
    ]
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
    def remote():
        return DatabaseServersTests.named_steps(jobs(read("portable-tests.yml"))["remote"])

    @staticmethod
    def run_lines(step):
        """The non-empty lines of a step's script, whether it is a `run: |` block or a one-line `run:`."""
        script = step_script(step)
        if script is not None:
            return [line for line in script.splitlines() if line]
        return [m.group(1) for line in step if (m := re.match(r"^        run: (.+)$", line))]

    def command(self, step):
        return FrameworkTestsStepsTests.flat("\n".join(self.run_lines(step)))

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
        portable = read("portable-tests.yml")
        declared = "\n".join(top_level_block(portable, "on"))
        self.assertRegex(
            declared,
            r"\n  workflow_call:\n    inputs:\n(.*\n)*?      remote:\s*\n(\s+\w.*\n)*?\s+type: boolean\s*\n\s+default: false",
        )
        self.assertIn("      remote: ${{ startsWith(github.ref_name, 'feat/remote') }}", jobs(read("ci.yml"))["portable"])
        self.assertEqual([line for line in read("publish.yml") if re.match(r"^\s+remote:", line)], [])

        self.assertIn("remote", jobs(portable))
        self.assertEqual(job_value(jobs(portable)["remote"], "if"), self.JOB_IF)
        for name in ("portable-tests.yml", "ci.yml", "publish.yml"):
            for job, body in jobs(read(name)).items():
                if (name, job) == ("portable-tests.yml", "remote-windows"):
                    # On the same refs; of that folder it reads the pin of the programs that it starts.
                    self.assertEqual(job_value(body, "if"), self.JOB_IF)
                    self.assertEqual(["tools/remote/windows.json"], re.findall(r"tools/remote/[\w./-]*", "\n".join(body)))
                elif (name, job) == ("portable-tests.yml", "remote-sample-windows"):
                    self.assertEqual(job_value(body, "if"), self.JOB_IF)
                    self.assertEqual(["tools/remote/windows_sample.py"], re.findall(r"tools/remote/[\w./-]*", "\n".join(body)))
                elif (name, job) not in (("portable-tests.yml", "remote"), ("portable-tests.yml", "remote-sample")):
                    self.assertNotIn("tools/remote/", "\n".join(body), f"{name} {job}")

    def test_the_job_builds_and_publishes_before_the_servers_start(self):
        body = jobs(read("portable-tests.yml"))["remote"]
        remote = self.remote()
        self.assertEqual(self.ORDER, list(remote))
        self.assertEqual(job_value(body, "timeout-minutes"), "20")
        setup = next(i for i, step in enumerate(steps(body)) if step[0] == "      - uses: ./.github/actions/setup-dotnet")
        self.assertGreater(setup, remote["Host check"][0])
        self.assertLess(setup, remote["Build the Remote tests"][0])

        build = remote["Build the Remote tests"][1]
        self.assertEqual(self.value(build, "id"), "core-tests")
        self.assertIsNone(self.value(build, "if"))
        self.assertEqual(
            self.run_lines(build), ["dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2"]
        )
        publish = remote["Publish the Remote tests"][1]
        self.assertEqual(self.value(publish, "id"), "core-tests-aot")
        self.assertEqual(self.value(publish, "if"), self.BUILT_IF)
        self.assertEqual(self.value(publish, "timeout-minutes"), "11")
        self.assertEqual(
            self.run_lines(publish),
            [
                "tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev",
                "dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64"
                ' -o "$RUNNER_TEMP/core-tests-aot" -m:2 -p:RemoteServerTestsOnly=true',
            ],
        )

    def test_the_tools_and_the_servers_with_their_caches(self):
        remote = self.remote()
        for name, step_id, script, (restore_name, restore_id, save_name), path, key_hash in self.CACHED:
            with self.subTest(step=name):
                step, restore, save = remote[name][1], remote[restore_name][1], remote[save_name][1]
                self.assertEqual(self.value(step, "id"), step_id)
                self.assertEqual(self.value(step, "if"), self.BUILT_IF)
                self.assertEqual(self.run_lines(step), [script])

                self.assertEqual(self.value(restore, "uses"), "actions/cache/restore@v4")
                self.assertEqual(self.value(restore, "id"), restore_id)
                self.assertEqual(self.value(restore, "if"), self.BUILT_IF)
                self.assertEqual(self.value(save, "uses"), "actions/cache/save@v4")
                self.assertEqual(
                    self.value(save, "if"),
                    f"${{{{ !cancelled() && steps.{step_id}.outcome == 'success'"
                    f" && steps.{restore_id}.outputs.cache-hit != 'true' }}}}",
                )
                for cache in (restore, save):
                    self.assertEqual(self.with_value(cache, "path"), path)
                    self.assertIn(key_hash, self.with_value(cache, "key"))
                self.assertEqual(self.with_value(restore, "key"), self.with_value(save, "key"))

        stop = remote["Stop remote servers"][1]
        self.assertEqual(self.value(stop, "if"), "always()")
        self.assertEqual(self.run_lines(stop), [f"python3 tools/remote/servers.py down {self.SERVERS_FILE}"])

    def test_the_offers_step(self):
        remote = self.remote()
        offers = remote["Remote offers"][1]
        self.assertEqual(
            self.value(offers, "if"),
            "${{ !cancelled() && steps.remote-servers.outcome == 'success' && steps.remote-tools.outcome == 'success' }}",
        )
        self.assertEqual(
            self.run_lines(offers),
            [
                'python3 tools/remote/audit.py offers --servers "$RUNNER_TEMP/remote-servers.json"'
                ' --tools "$RUNNER_TEMP/remote-tools" --scanned "$RUNNER_TEMP/remote-offers.json"'
            ],
        )
        upload = remote["Upload remote offers"][1]
        self.assertEqual(self.value(upload, "uses"), "actions/upload-artifact@v4")
        self.assertEqual(self.value(upload, "if"), "${{ !cancelled() && steps.remote-servers.outcome == 'success' }}")
        self.assertEqual(self.with_value(upload, "name"), "remote-offers")
        self.assertEqual(self.with_value(upload, "path"), "${{ runner.temp }}/remote-offers.json*")
        self.assertEqual(self.with_value(upload, "retention-days"), "7")

    def test_the_client_audit_step(self):
        remote = self.remote()
        audit = remote["Remote client audit"][1]
        self.assertEqual(self.value(audit, "if"), "${{ !cancelled() && steps.remote-tools.outcome == 'success' }}")
        self.assertEqual(
            self.run_lines(audit),
            [
                'python3 tools/remote/audit.py client --tools "$RUNNER_TEMP/remote-tools"'
                ' --report "$RUNNER_TEMP/remote-client-audit.txt" --expect tools/remote/modern.json'
                f" -- env DARKRAISE_REMOTE_AUDIT_PORT={{port}} dotnet {FrameworkTestsStepsTests.DLL}"
                " --explicit --filter Client_offers_modern"
            ],
        )
        upload = remote["Upload remote client audit"][1]
        self.assertEqual(self.value(upload, "uses"), "actions/upload-artifact@v4")
        self.assertEqual(self.value(upload, "if"), "${{ !cancelled() && steps.remote-tools.outcome == 'success' }}")
        self.assertEqual(self.with_value(upload, "name"), "remote-client-audit")
        self.assertEqual(self.with_value(upload, "path"), "${{ runner.temp }}/remote-client-audit.txt")
        self.assertEqual(self.with_value(upload, "retention-days"), "7")

    def test_remote_tests_run_on_both_hosts(self):
        remote = self.remote()
        with open(os.path.join(ROOT, "tools", "remote", "compose.yml"), encoding="utf-8") as f:
            compose = json.load(f)
        self.assertEqual(sorted(self.REMOTE_IDS.split(",")), sorted(compose["services"]))

        started = "!cancelled() && steps.remote-servers.outcome == 'success'"
        for name, host_id, host, suite in (
            ("Remote tests (JIT)", "core-tests", FrameworkTestsStepsTests.JIT, "remote"),
            (
                "Remote tests (linux-x64)",
                "core-tests-aot",
                '"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests"',
                "remote-aot",
            ),
        ):
            with self.subTest(step=name):
                step = remote[name][1]
                self.assertEqual(self.value(step, "if"), f"${{{{ {started} && steps.{host_id}.outcome == 'success' }}}}")
                self.assertEqual(self.value(step, "timeout-minutes"), "10")
                self.assertEqual(
                    self.command(step),
                    f'{host} {self.REMOTE_FILTER} --results-directory "$GITHUB_WORKSPACE/test-results/{suite}"'
                    f' --report-trx --report-trx-filename {suite}.trx --journal "$RUNNER_TEMP/{suite}.journal"',
                )
                self.assertIn("          DARKRAISE_REMOTE_SERVERS: ${{ runner.temp }}/remote-servers.json", step)
                self.assertIn(f"          DARKRAISE_REMOTE_REQUIRE: {self.REMOTE_IDS}", step)
                # The framework floor is read from every line that names the core tests and a minimum.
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
            [("portable-tests.yml", "remote", "Remote tests (JIT)"), ("portable-tests.yml", "remote", "Remote tests (linux-x64)")],
        )

    def test_remote_runs_agree_rebuild_and_summary(self):
        remote = self.remote()
        agree = remote["Remote runs agree"][1]
        self.assertEqual(
            self.value(agree, "if"),
            "${{ !cancelled() && steps.remote-servers.outcome == 'success'"
            " && steps.core-tests.outcome == 'success' && steps.core-tests-aot.outcome == 'success' }}",
        )
        self.assertEqual(
            self.run_lines(agree),
            ["python3 tools/ci-summary.py --same-counts remote=test-results/remote remote-aot=test-results/remote-aot"],
        )

        rebuild = remote["Rebuild the Remote reports from their journals"][1]
        self.assertEqual(self.value(rebuild, "if"), self.BUILT_IF)
        script = step_script(rebuild)
        self.assertIn('journals=("$RUNNER_TEMP/remote.journal" "$RUNNER_TEMP/remote-aot.journal")', script)
        self.assertIn('reports=("test-results/remote/remote.trx" "test-results/remote-aot/remote-aot.trx")', script)
        self.assertIn('[ -f "$journal" ] && ! grep -qs \'<UnitTestResult \' "$report"', script)
        self.assertIn(f'dotnet {FrameworkTestsStepsTests.DLL} --report-from "$journal" --results "$report" || true', script)

        summary = "\n".join(remote["Summary"][1])
        for suite in ("remote", "remote-aot"):
            self.assertIn(
                f"if [ -d test-results/{suite} ]; then suites+=(--suite {suite}=test-results/{suite}); fi", summary
            )

    def test_framework_steps_leave_the_trait_out(self):
        framework = {
            ("framework-jit", "Framework tests (JIT)"): "$RUNNER_TEMP/core-tests.journal",
            ("framework-aot", "Framework tests (linux-x64)"): "$RUNNER_TEMP/core-tests-aot.journal",
            ("framework-coverage", "Framework coverage"): None,
            ("macos", "Framework tests (JIT)"): "$RUNNER_TEMP/core-tests.journal",
            ("aot-tests", "Framework tests (${{ matrix.rid }})"): "$RUNNER_TEMP/core-tests-aot-${{ matrix.rid }}.journal",
        }
        own_floor = {
            ("remote", "Remote tests (JIT)"),
            ("remote", "Remote tests (linux-x64)"),
            ("webview", "Webview tests (JIT)"),
        }
        found = {}
        for name in ("portable-tests.yml", "ci.yml"):
            for job, body in jobs(read(name)).items():
                for step_name, (_, step) in DatabaseServersTests.named_steps(body).items():
                    text = "\n".join(step)
                    if self.CORE_HOST.search(text) and "--minimum-expected-tests" in text:
                        found[(job, step_name)] = step
        self.assertEqual(sorted(found), sorted(set(framework) | own_floor))
        for key, journal in framework.items():
            with self.subTest(step=key):
                step = found[key]
                command = self.command(step)
                self.assertIn("--not-trait Category=RemoteServer --minimum-expected-tests ", command)
                if journal is None:
                    continue
                self.assertIn(f'--journal "{journal}" || status=$?', command)
                # The line is printed whether or not the tests passed; the step still ends with the tests' status.
                self.assertEqual(
                    [line.strip() for line in self.run_lines(step)[-2:]],
                    [f"grep -h 'platform: MLKem.IsSupported=' \"{journal}\"", 'exit "${status:-0}"'],
                )


class RemoteSampleJobTests(unittest.TestCase):
    """The remote-sample job of portable-tests.yml: the Remote sample, published with NativeAOT and run against the SSH test
    servers. It runs where the remote job runs and starts the same servers from the same image cache."""

    ORDER = [
        "Remove the image's .NET",
        "Host check",
        "Publish the Remote sample",
        "Restore remote images",
        "Start remote servers",
        "Save remote images",
        "Remote sample (linux-x64)",
        "Stop remote servers",
        "Shut down the build server",
    ]

    def setUp(self):
        portable = jobs(read("portable-tests.yml"))
        self.body, self.remote_body = portable["remote-sample"], portable["remote"]
        self.sample = {name: step for name, (_, step) in DatabaseServersTests.named_steps(self.body).items()}
        self.remote = {name: step for name, (_, step) in DatabaseServersTests.named_steps(self.remote_body).items()}

    @staticmethod
    def text(step, without_if=False):
        """The lines of a step that say something."""
        return [line for line in step if line.strip() and not (without_if and line.startswith("        if: "))]

    def test_it_runs_where_the_remote_job_runs(self):
        for key in ("runs-on", "if"):
            self.assertEqual(job_value(self.body, key), job_value(self.remote_body, key), key)
        self.assertEqual(job_value(self.body, "if"), RemoteServersTests.JOB_IF)
        self.assertIsNone(job_value(self.body, "needs"))
        self.assertIn("\n    permissions:\n      contents: read\n      actions: read\n", "\n".join(self.body))

    def test_its_steps_and_their_bounds(self):
        self.assertEqual(list(self.sample), self.ORDER)
        self.assertEqual(job_value(self.body, "timeout-minutes"), "15")
        bounds = {name: RemoteServersTests.value(step, "timeout-minutes") for name, step in self.sample.items()}
        self.assertEqual(
            {name: bound for name, bound in bounds.items() if bound is not None},
            {"Publish the Remote sample": "7", "Remote sample (linux-x64)": "4"},
        )
        # Checkout, the image's SDK, the host check, setup-dotnet.
        own, shared = steps(self.body)[:4], steps(self.remote_body)[:4]
        self.assertEqual([self.text(step) for step in own], [self.text(step) for step in shared])
        self.assertEqual(own[3][0], "      - uses: ./.github/actions/setup-dotnet")

    def test_the_sample_is_published_and_run(self):
        publish = self.sample["Publish the Remote sample"]
        self.assertIsNone(RemoteServersTests.value(publish, "if"))
        self.assertEqual(
            RemoteServersTests.run_lines(publish),
            [
                "tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev",
                "dotnet publish samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj -c Release -r linux-x64"
                ' -o "$RUNNER_TEMP/remote-sample" -m:2',
            ],
        )
        run = self.sample["Remote sample (linux-x64)"]
        self.assertIsNone(RemoteServersTests.value(run, "if"))
        self.assertEqual(
            RemoteServersTests.run_lines(run),
            [
                'python3 tools/remote/sample.py --servers "$RUNNER_TEMP/remote-servers.json"'
                ' --sample "$RUNNER_TEMP/remote-sample/darkraise-remote-sample" --summary "$GITHUB_STEP_SUMMARY"'
            ],
        )

    def test_the_servers_are_those_of_the_remote_job(self):
        # Of the remote job's conditions only the build's falls away: here a failed step ends the job by itself.
        for name in ("Restore remote images", "Start remote servers"):
            with self.subTest(step=name):
                self.assertIsNone(RemoteServersTests.value(self.sample[name], "if"))
                self.assertEqual(self.text(self.sample[name]), self.text(self.remote[name], without_if=True))
        for name in ("Save remote images", "Stop remote servers", "Shut down the build server"):
            with self.subTest(step=name):
                self.assertEqual(self.text(self.sample[name]), self.text(self.remote[name]))
        for name in ("Stop remote servers", "Shut down the build server"):
            self.assertEqual(RemoteServersTests.value(self.sample[name], "if"), "always()")

    def test_the_servers_are_not_announced(self):
        # The two variables belong to the behaviour tests, and an acceptance test counts them in the whole file.
        self.assertNotIn("DARKRAISE_REMOTE_", "\n".join(self.body))


if __name__ == "__main__":
    unittest.main()
