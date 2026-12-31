import ast
import os
import re
import tempfile
import textwrap
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

# Each entry is a reviewed change: a gate or fuzz script's own unit tests against fixture repositories, or a test that
# runs a copy of tools/test.sh inside a temporary repository with a stubbed dotnet.
EXEMPT = {
    "tools/tests/test_fuzz_floor.py": "unit tests of tools/gates/fuzz_floor.py",
    "tools/tests/test_start_gate.py": "unit tests of tools/gates/start_gate.py",
    "tools/tests/test_ratchet_held.py": "unit tests of tools/gates/ratchet_held.py",
    "tools/tests/test_scene_budgets_gate.py": "unit tests of tools/gates/scene_budgets.py",
    "tools/tests/test_conformance_pending.py": "unit tests of tools/gates/conformance_pending.py",
    "tools/tests/test_fuzz_run.py": "unit tests of tools/fuzz/run.py",
    "tools/tests/test_sweep_green.py": "unit tests of tools/gates/sweep_green.py",
    "tools/tests/test_local_run.py": "runs local_run.py and push_green.py on fixture repositories",
    "tools/tests/test_lfs_pointers.py": "runs a copy of tools/test.sh with a stubbed dotnet",
    "tools/tests/test_build_reuse.py": "runs a copy of tools/test.sh with a stubbed dotnet",
    "tools/tests/test_acceptance_assembly.py": "runs a copy of tools/test.sh with a stubbed dotnet",
    "tools/tests/test_verification_speed_qa_acceptance.py": "runs sweep_green.py and a copy of tools/test.sh on fixture repositories",
    "tools/tests/test_tool_tests.py": "runs a copy of tools/tool-tests.py over fixture test files",
    "tools/tests/test_start_gate_acceptance.py": "runs start_gate.py against repositories the tests build",
    "tools/tests/test_programme_gates_acceptance.py": "runs ratchet_held.py and scene_budgets.py on fixture repositories",
    "tools/tests/test_register_sweep_2_acceptance.py": "runs tools/fuzz/run.py with a fake sharpfuzz on fixtures",
    "tools/tests/test_register_sweep_3_acceptance.py": "runs tools/fuzz/run.py take on fixture stores",
    "tools/tests/test_gates_declared_acceptance.py": "runs gate scripts and tools/fuzz/run.py on fixture repositories",
    "tests/Darkraise.Acceptance.Tests/Aot/core-aot.acceptance.cs": "reruns single tests with reflection-based JSON off",
    "tests/Darkraise.Acceptance.Tests/Data/Behaviour/data-ci-services.acceptance.cs": "checks how the host reports a broken servers file",
    "tests/Darkraise.Acceptance.Tests/Data/Guards/data-gates.acceptance.cs": "runs a few guard tests over fixture files",
    "tests/Darkraise.Acceptance.Tests/Data/Drivers/data-postgres-sweep.acceptance.cs": "checks how the host reports a skip and an empty filter",
    "tests/Darkraise.Acceptance.Tests/Data/Drivers/data-postgres-driver.acceptance.cs": "runs the driver fuzz guard over a fixture register",
}

SUBPROCESS_CALLS = {"run", "Popen", "call", "check_call", "check_output"}
LOADER_CALLS = {"spec_from_file_location", "run_path", "SourceFileLoader"}
GATE_SCRIPT = re.compile(r"(^|[/\s])gates/\S*\.py")
SKIPPED_KEYWORDS = {"cwd", "env", "input", "timeout", "stdout", "stderr", "stdin", "text", "check", "capture_output"}
PATH_CALLS = {"join", "Path", "PurePath", "PosixPath", "joinpath", "str", "fspath"}
OPAQUE_CALLS = {"dirname", "abspath", "realpath", "resolve", "absolute", "parent", "expanduser", "which"}
UNKNOWN = "<?>"
SKIPPED_DIRS = {"bin", "obj", ".git", "node_modules", "__pycache__"}


def scan_tree(root):
    sites = []
    for directory, extension, scanner in (("tools/tests", ".py", scan_python), ("tests", ".cs", scan_csharp)):
        base = os.path.join(root, directory)
        for current, dirs, files in os.walk(base):
            dirs[:] = sorted(d for d in dirs if d not in SKIPPED_DIRS)
            for name in sorted(files):
                if not name.endswith(extension):
                    continue
                path = os.path.join(current, name)
                relative = os.path.relpath(path, root).replace(os.sep, "/")
                if relative in EXEMPT:
                    continue
                with open(path, encoding="utf-8-sig", errors="replace") as handle:
                    text = handle.read()
                sites.extend((relative, line, command) for line, command in scanner(text))
    return sites


def pipeline_command(text):
    tokens = text.split()
    if tokens and tokens[0].rsplit("/", 1)[-1] == "git":
        return False
    for i, token in enumerate(tokens[:-1]):
        if token.rsplit("/", 1)[-1] == "bash" and tokens[i + 1] == "-n":
            return False
    if GATE_SCRIPT.search(text):
        return True
    if "test.sh" in text or "fuzz/run.py" in text or "tool-tests.py" in text:
        return True
    if "unittest" in tokens and "discover" in tokens and not {"-p", "--pattern"} & set(tokens):
        return True
    if "Darkraise.Tests.dll" in text or "Darkraise.Acceptance.Tests" in text:
        return True
    for i, token in enumerate(tokens[:-1]):
        if token.rsplit("/", 1)[-1] == "dotnet" and tokens[i + 1] in ("publish", "test"):
            return True
    return False


def scan_python(text):
    try:
        tree = ast.parse(text)
    except SyntaxError:
        return []
    module_env = assignments(tree.body)
    subprocess_names = {
        alias.asname or alias.name
        for node in ast.walk(tree)
        if isinstance(node, ast.ImportFrom) and node.module == "subprocess"
        for alias in node.names
        if alias.name in SUBPROCESS_CALLS
    }
    functions = [node for node in ast.walk(tree) if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef))]

    def is_subprocess(call):
        func = call.func
        if isinstance(func, ast.Attribute) and func.attr in SUBPROCESS_CALLS:
            return isinstance(func.value, ast.Name) and func.value.id == "subprocess"
        return isinstance(func, ast.Name) and func.id in subprocess_names

    def called_name(call):
        if isinstance(call.func, ast.Name):
            return call.func.id
        if isinstance(call.func, ast.Attribute):
            return call.func.attr
        return None

    runners = set()
    changed = True
    while changed:
        changed = False
        for function in functions:
            if function.name in runners:
                continue
            for node in ast.walk(function):
                if isinstance(node, ast.Call) and (is_subprocess(node) or called_name(node) in runners):
                    runners.add(function.name)
                    changed = True
                    break

    sites = []
    seen = set()

    def visit(scope_nodes, env):
        for node in scope_nodes:
            for call in ast.walk(node):
                if not isinstance(call, ast.Call) or call.lineno in seen:
                    continue
                loader = called_name(call) in LOADER_CALLS
                if not (loader or is_subprocess(call) or called_name(call) in runners):
                    continue
                parts = [a for a in call.args] + [k.value for k in call.keywords if k.arg not in SKIPPED_KEYWORDS]
                fragments = []
                for part in parts:
                    fragments.extend(resolve(part, env, set()))
                command = " ".join(fragments)
                if GATE_SCRIPT.search(command) if loader else pipeline_command(command):
                    seen.add(call.lineno)
                    sites.append((call.lineno, command[:200]))

    for function in functions:
        env = dict(module_env)
        for name, values in assignments(list(ast.walk(function))).items():
            env[name] = values + env.get(name, [])
        visit(function.body, env)
    visit([n for n in tree.body if not isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef))], module_env)
    return sorted(sites)


def assignments(nodes):
    env = {}
    for node in nodes:
        targets, value = [], None
        if isinstance(node, ast.Assign):
            targets, value = node.targets, node.value
        elif isinstance(node, ast.AnnAssign) and node.value is not None:
            targets, value = [node.target], node.value
        for target in targets:
            if isinstance(target, ast.Name):
                env.setdefault(target.id, []).append(value)
    return env


def resolve(node, env, active):
    if isinstance(node, ast.Constant):
        return [node.value] if isinstance(node.value, str) else [UNKNOWN]
    if isinstance(node, ast.JoinedStr):
        return ["".join(joined(resolve(v.value if isinstance(v, ast.FormattedValue) else v, env, active)) for v in node.values)]
    if isinstance(node, (ast.List, ast.Tuple, ast.Set)):
        return [f for element in node.elts for f in resolve(element, env, active)]
    if isinstance(node, ast.Starred):
        return resolve(node.value, env, active)
    if isinstance(node, ast.Name):
        if node.id in active or node.id not in env:
            return [UNKNOWN]
        inner = active | {node.id}
        return [f for value in env[node.id] for f in resolve(value, env, inner)]
    if isinstance(node, ast.BinOp) and isinstance(node.op, ast.Div):
        return [joined(resolve(node.left, env, active)) + "/" + joined(resolve(node.right, env, active))]
    if isinstance(node, ast.BinOp) and isinstance(node.op, ast.Add):
        left, right = resolve(node.left, env, active), resolve(node.right, env, active)
        if len(left) == 1 and len(right) == 1 and not isinstance(node.left, (ast.List, ast.Tuple)):
            return [left[0] + right[0]]
        return left + right
    if isinstance(node, ast.IfExp):
        return resolve(node.body, env, active) + resolve(node.orelse, env, active)
    if isinstance(node, ast.Call):
        func = node.func
        name = func.attr if isinstance(func, ast.Attribute) else func.id if isinstance(func, ast.Name) else None
        if name in OPAQUE_CALLS:
            return [UNKNOWN]
        parts = []
        if name == "joinpath" and isinstance(func, ast.Attribute):
            parts.append(joined(resolve(func.value, env, active)))
        parts.extend(joined(resolve(a, env, active)) for a in node.args)
        if name in PATH_CALLS or name is None or parts:
            return ["/".join(parts)] if parts else [UNKNOWN]
        return [UNKNOWN]
    return [UNKNOWN]


def joined(fragments):
    return " ".join(fragments)


PROCESS_START = re.compile(r"Process\s*\.\s*Start\s*\(|new\s+Process\s*\(|ProcessStartInfo")
DOTNET_CALL = re.compile(r"\bDotnet\s*\(")


PATH_COMBINE = re.compile(r"\bPath\s*\.\s*(?:Combine|Join)\s*\(")


def path_combine_literals(code, literals, offsets):
    """Adjacent literal arguments of one Path.Combine or Path.Join call joined with '/', from each one to the run's end."""
    joined = []
    by_offset = {offset: index for index, offset in enumerate(offsets)}
    for call in PATH_COMBINE.finditer(code):
        depth, end = 1, call.end()
        while end < len(code) and depth:
            depth += {"(": 1, ")": -1}.get(code[end], 0)
            end += 1
        inside = sorted(i for o, i in by_offset.items() if call.end() <= o < end)
        runs, current = [], []
        for index in inside:
            if current:
                previous = current[-1]
                gap = code[offsets[previous] + 2 + literals[previous][1].count("\n"):offsets[index]]
                if not re.fullmatch(r"\s*,\s*", gap):
                    runs.append(current)
                    current = []
            current.append(index)
        runs.append(current)
        for run in runs:
            for start in range(len(run) - 1):
                parts = [literals[i][1].strip().strip("/") for i in run[start:]]
                joined.append((literals[run[start]][0], "/".join(parts)))
    return joined


def scan_csharp(text):
    code, literals, offsets = csharp_tokens(text, with_offsets=True)
    if not PROCESS_START.search(code):
        return []
    literals = literals + path_combine_literals(code, literals, offsets)
    dotnet_lines = {line for line, value in literals if value == "dotnet"}
    for number, source in enumerate(code.split("\n"), start=1):
        if DOTNET_CALL.search(source):
            dotnet_lines.add(number)
    sites = []
    for line, value in literals:
        literal = value.strip()
        site = (
            (literal.startswith("tools/gates/") and ".py" in literal)
            or literal.startswith("tools/test.sh")
            or literal.startswith("tools/fuzz/run.py")
            or literal.endswith("Darkraise.Tests.dll")
            or literal.startswith("Darkraise.Acceptance.Tests")
            or (
                (literal in ("publish", "test") or literal.startswith(("publish ", "test ")))
                and any(line - 15 <= d <= line for d in dotnet_lines)
            )
        )
        if site:
            sites.append((line, value[:200]))
    return sites


def regular_string(text, j, verbatim, interpolated):
    """The value of a one-quote string starting after its quote, and the index after it; holes are kept as text."""
    chars, n = [], len(text)
    while j < n:
        ch = text[j]
        if verbatim and text.startswith('""', j):
            chars.append('"')
            j += 2
            continue
        if not verbatim and ch == "\\" and j + 1 < n:
            chars.append(text[j:j + 2])
            j += 2
            continue
        if interpolated and ch == "{":
            if text.startswith("{{", j):
                chars.append("{{")
                j += 2
                continue
            depth, k = 1, j + 1
            while k < n and depth:
                if text[k] == '"':
                    nested = re.match(r'[$@]{0,2}', text[k - 2:k][::-1]).group(0)
                    _, k = regular_string(text, k + 1, "@" in nested, "$" in nested)
                    continue
                depth += {"{": 1, "}": -1}.get(text[k], 0)
                k += 1
            chars.append(text[j:k])
            j = k
            continue
        if ch == '"':
            return "".join(chars), j + 1
        if ch == "\n" and not verbatim:
            return "".join(chars), j
        chars.append(ch)
        j += 1
    return "".join(chars), n


class Pieces(list):
    """A list of strings that keeps its total length."""

    total = 0

    def append(self, piece):
        super().append(piece)
        self.total += len(piece)


def csharp_tokens(text, with_offsets=False):
    """The source with comments and string contents blanked, and every string literal with its starting line.

    With with_offsets, also each literal's offset in the blanked source."""
    code, literals, offsets = Pieces(), [], []
    i, line, n = 0, 1, len(text)
    while i < n:
        c = text[i]
        if text.startswith("//", i):
            end = text.find("\n", i)
            i = n if end < 0 else end
            continue
        if text.startswith("/*", i):
            end = text.find("*/", i + 2)
            end = n if end < 0 else end + 2
            line += text.count("\n", i, end)
            code.append("\n" * text.count("\n", i, end))
            i = end
            continue
        if c == "'":
            end = i + 1
            while end < n and text[end] != "'":
                end += 2 if text[end] == "\\" else 1
            code.append("' '")
            i = end + 1
            continue
        prefix = re.match(r'[$@]{0,3}"', text[i:i + 4])
        if prefix and (i == 0 or not (text[i - 1].isalnum() or text[i - 1] == "_")):
            start_line = line
            quote = i + len(prefix.group(0)) - 1
            verbatim = "@" in prefix.group(0)
            run = len(re.match(r'"*', text[quote:]).group(0))
            if run >= 3:
                closing = '"' * run
                end = text.find(closing, quote + run)
                end = n if end < 0 else end
                value, i = text[quote + run:end], end + run
            else:
                value, i = regular_string(text, quote + 1, verbatim, "$" in prefix.group(0))
            literals.append((start_line, value))
            offsets.append(code.total)
            newlines = value.count("\n")
            line += newlines
            code.append('""' + "\n" * newlines)
            continue
        if c == "\n":
            line += 1
        code.append(c)
        i += 1
    if with_offsets:
        return "".join(code), literals, offsets
    return "".join(code), literals


class NoPipelinesInTestsTests(unittest.TestCase):
    def test_no_test_runs_a_pipeline(self):
        sites = scan_tree(ROOT)
        self.assertEqual([], sites, "\n" + "\n".join(f"{f}:{line}: {command}" for f, line, command in sites))

    def test_the_guard_flags_each_kind(self):
        flagged = {
            "tools/tests/floor.py": """
                import os, subprocess, sys
                ROOT = os.path.dirname(os.path.abspath(__file__))
                FLOOR = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")
                def test_floor():
                    subprocess.run([sys.executable, FLOOR])
                """,
            "tools/tests/suite.py": """
                import subprocess
                def test_suite():
                    subprocess.run(["bash", "tools/test.sh", "--project", "core"])
                """,
            "tools/tests/publish.py": """
                import subprocess
                P = "tests/X/X.csproj"
                def test_publish():
                    subprocess.run(["dotnet", "publish", P])
                """,
            "tools/tests/inprocess.py": """
                import importlib.util, os
                ROOT = os.path.dirname(os.path.abspath(__file__))
                FLOOR = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")
                def test_floor():
                    spec = importlib.util.spec_from_file_location("floor", FLOOR)
                    module = importlib.util.module_from_spec(spec)
                    spec.loader.exec_module(module)
                    module.main(["--repo", ROOT])
                """,
            "tools/tests/wholesuite.py": """
                import subprocess, sys
                def test_suite():
                    subprocess.run([sys.executable, "-m", "unittest", "discover", "-s", "tools/tests"])
                """,
            "tools/tests/runner.py": """
                import subprocess
                def test_runner():
                    subprocess.run(["python3", "tools/tool-tests.py"])
                """,
            "tests/A/Floor.cs": """
                using System.Diagnostics;
                public class Floor
                {
                    public void Run()
                    {
                        var start = new ProcessStartInfo("python3");
                        start.ArgumentList.Add("tools/gates/fuzz_floor.py");
                        Process.Start(start);
                    }
                }
                """,
            "tests/A/Publish.cs": """
                using System.Diagnostics;
                public class Publish
                {
                    public void Run()
                    {
                        var start = new ProcessStartInfo("dotnet")
                        {
                            ArgumentList = { "publish", "tests/X/X.csproj" },
                        };
                        Process.Start(start);
                    }
                }
                """,
            "tests/A/Nested.cs": """
                using System;
                using System.Diagnostics;
                using System.IO;
                public class Nested
                {
                    public void Run()
                    {
                        string dll = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll");
                        Process.Start("dotnet", dll);
                    }
                }
                """,
            "tests/A/SplitGate.cs": """
                using System.Diagnostics;
                using System.IO;
                public class SplitGate
                {
                    public void Run(string root)
                    {
                        var start = new ProcessStartInfo("python3");
                        start.ArgumentList.Add(Path.Combine(root, "tools", "gates", "fuzz_floor.py"));
                        Process.Start(start);
                    }
                }
                """,
            "tests/A/SplitSuite.cs": """
                using System.Diagnostics;
                using System.IO;
                public class SplitSuite
                {
                    public void Run(string root) => Process.Start("bash", Path.Combine(root, "tools", "test.sh"));
                }
                """,
            "tests/A/SplitFuzz.cs": """
                using System.Diagnostics;
                using System.IO;
                public class SplitFuzz
                {
                    public void Run(string root)
                    {
                        var start = new ProcessStartInfo("python3");
                        start.ArgumentList.Add(Path.Join(root,
                            "tools", "fuzz",
                            "run.py"));
                        Process.Start(start);
                    }
                }
                """,
        }
        clean = {
            "tools/tests/mentions.py": """
                import unittest
                class T(unittest.TestCase):
                    def test_text(self):
                        self.assertIn("dotnet publish tests/X.csproj", "dotnet publish tests/X.csproj -c Release")
                """,
            "tools/tests/gitdiff.py": """
                import subprocess
                def test_diff():
                    subprocess.run(["git", "diff", "HEAD", "--", "tests/Darkraise.Acceptance.Tests/Data", "tools/gates/x.py"])
                """,
            "tools/tests/onefile.py": """
                import importlib.util, os, subprocess, sys
                RUN = os.path.join("tools", "fuzz", "run.py")
                def test_one_file():
                    subprocess.run([sys.executable, "-m", "unittest", "discover", "-s", "tools/tests", "-p", "test_x.py"])
                def test_helpers():
                    spec = importlib.util.spec_from_file_location("run", RUN)
                """,
            "tools/tests/syntax.py": """
                import os, subprocess
                def path(p):
                    return os.path.join("root", p)
                def test_syntax():
                    subprocess.run(["bash", "-n", path("tools/test.sh")])
                """,
            "tests/B/Comment.cs": """
                using System.Diagnostics;
                public class Comment
                {
                    // Run tools/test.sh to see the whole suite.
                    public void Run() => Process.Start("ls");
                }
                """,
            "tests/B/DataFile.cs": """
                using System.Diagnostics;
                using System.IO;
                public class DataFile
                {
                    public void Run(string root)
                    {
                        var projects = File.ReadAllLines(Path.Combine(root, "tools", "gates", "src-projects.txt"));
                        Process.Start("ls", projects[0]);
                    }
                }
                """,
            "tests/B/Host.cs": """
                using System.Diagnostics;
                public class Host
                {
                    public void Run() => Process.Start(new ProcessStartInfo("darkraise-core-tests") { ArgumentList = { "--list-tests" } });
                }
                """,
        }
        with tempfile.TemporaryDirectory() as flagged_root, tempfile.TemporaryDirectory() as clean_root:
            write_tree(flagged_root, flagged)
            write_tree(clean_root, clean)
            sites = scan_tree(flagged_root)
            self.assertEqual(sorted(flagged), sorted(f for f, _, _ in sites), sites)
            self.assertEqual([], scan_tree(clean_root))


def write_tree(root, files):
    for relative, text in files.items():
        path = os.path.join(root, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(textwrap.dedent(text).lstrip())


if __name__ == "__main__":
    unittest.main()
