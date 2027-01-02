#!/usr/bin/env python3
"""Measure Darkraise JIT and NativeAOT against xUnit or another Darkraise checkout.

compare.py [--runs N] [--only synthetic|slice] [--keep DIR]
compare.py --baseline CHECKOUT [--max-regression-percent N] [--runs N] [--only synthetic|slice] [--keep DIR]

Workloads are 20,000 empty tests, one selected test, and the portable IO/Text tests.
With --baseline, both revisions run the current checkout's workloads against the same
core library. Each engine gets one warm-up before the timed rounds alternate order.
Any median slower than the baseline plus the requested tolerance (default 0%) fails.
Exit 1 means a regression, 2 means a build, publish, run or workload validation failed.
"""

import argparse
import glob
import json
import math
import os
import platform
import shutil
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SLICE = os.path.join(ROOT, "tests", "Darkraise.Core.Tests")
SLICE_FOLDERS = ("IO", "Text")
CORE = os.path.join(ROOT, "src", "Darkraise", "Darkraise.csproj")
TESTING = os.path.join(ROOT, "src", "Darkraise.Testing", "Darkraise.Testing.csproj")
GENERATORS = os.path.join(ROOT, "src", "Darkraise.Testing.Generators", "Darkraise.Testing.Generators.csproj")

CAP = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--"]
BUILD_TIMEOUT = 1500
PUBLISH_TIMEOUT = 2400
RUN_TIMEOUT = 900

CLASSES = 400
TESTS_PER_CLASS = 50
SYNTHETIC_NAME = "synthetic-tests"
# The slice's internals grant (src/Darkraise/Darkraise.csproj) names this assembly, so both copies carry it.
SLICE_NAME = "darkraise-core-tests"
ONE_TEST = "Synthetic.Class000.Test00"

HOSTS = ("framework-jit", "framework-aot", "xunit-jit")
MEASUREMENTS = ("synthetic suite", "one synthetic test", "slice")
GATES = {
    "synthetic suite": (("framework-jit", 0.25),),
    "one synthetic test": (("framework-jit", 0.5), ("framework-aot", 0.1)),
}


class ToolFailure(Exception):
    pass


def synthetic_sources():
    sources = []
    for number in range(CLASSES):
        name = f"Class{number:03d}"
        lines = ["namespace Synthetic;", "", f"public sealed class {name}", "{"]
        for test in range(TESTS_PER_CLASS):
            lines += ["    [Fact]", f"    public void Test{test:02d}() {{ }}", ""]
        lines[-1] = "}"
        sources.append((f"{name}.cs", "\n".join(lines) + "\n"))
    return sources


def xunit_version():
    props = ET.parse(os.path.join(ROOT, "tests", "Directory.Build.props")).getroot()
    return props.find("./PropertyGroup/XunitV3Version").text


def msbuild_path(path):
    """A path as an MSBuild item attribute: MSBuild's special characters escaped, then XML's."""
    for char in "%$@;'*?":
        path = path.replace(char, "%{:02X}".format(ord(char)))
    return path.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace('"', "&quot;")


def project_text(host, assembly_name, sources_dir, baseline=None):
    properties = [
        "<OutputType>Exe</OutputType>",
        "<TargetFramework>net11.0</TargetFramework>",
        f"<AssemblyName>{assembly_name}</AssemblyName>",
        "<RootNamespace>Darkraise.Tests</RootNamespace>",
        "<ImplicitUsings>enable</ImplicitUsings>",
        "<Nullable>enable</Nullable>",
        "<AllowUnsafeBlocks>true</AllowUnsafeBlocks>",
        "<EnableDefaultCompileItems>false</EnableDefaultCompileItems>",
    ]
    references = []
    if assembly_name != SYNTHETIC_NAME:
        references.append(f'<ProjectReference Include="{msbuild_path(CORE)}" />')
    if assembly_name == SLICE_NAME:
        resource = os.path.join(SLICE, "IO", "Compression", "libwebp-writers.json")
        references.append(f'<EmbeddedResource Include="{msbuild_path(resource)}" '
                          'LogicalName="Darkraise.Tests.IO.Compression.libwebp-writers.json" />')
    if host in ("framework", "baseline"):
        properties += ["<IsAotCompatible>true</IsAotCompatible>", "<PublishAot>true</PublishAot>"]
        using = "Darkraise.Testing"
        testing, generators = TESTING, GENERATORS
        if host == "baseline":
            testing = os.path.join(baseline, os.path.relpath(TESTING, ROOT))
            generators = os.path.join(baseline, os.path.relpath(GENERATORS, ROOT))
        references += [
            f'<ProjectReference Include="{msbuild_path(testing)}" />',
            f'<ProjectReference Include="{msbuild_path(generators)}" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />',
        ]
    else:
        properties += [
            "<IsTestProject>true</IsTestProject>",
            "<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>",
        ]
        using = "Xunit"
        references.append(f'<PackageReference Include="xunit.v3" Version="{xunit_version()}" />')
    lines = ['<Project Sdk="Microsoft.NET.Sdk">', "  <PropertyGroup>"]
    lines += [f"    {line}" for line in properties]
    lines += ["  </PropertyGroup>", "  <ItemGroup>", f'    <Compile Include="{msbuild_path(sources_dir)}/**/*.cs" />', "  </ItemGroup>"]
    lines += ["  <ItemGroup>", f'    <Using Include="{using}" />', "  </ItemGroup>", "  <ItemGroup>"]
    lines += [f"    {line}" for line in references]
    lines += ["  </ItemGroup>", "</Project>"]
    return "\n".join(lines) + "\n"


def write_projects(sources_dir, work_dir, assembly_name, baseline=None):
    projects = {}
    for host in (("baseline", "framework") if baseline else ("framework", "xunit")):
        directory = os.path.join(work_dir, host)
        os.makedirs(directory, exist_ok=True)
        path = os.path.join(directory, f"{assembly_name}.csproj")
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(project_text(host, assembly_name, os.path.abspath(sources_dir), baseline))
        projects[host] = path
    return projects


def compiled_sources(project_path):
    include = [element.get("Include") for element in ET.parse(project_path).getroot().iter("Compile")]
    files = []
    for pattern in include:
        base = pattern.split("/**", 1)[0]
        files += [os.path.relpath(path, base) for path in glob.glob(pattern, recursive=True)]
    return sorted(files)


def median(values):
    return statistics.median(values)


def evaluate(medians):
    lines = []
    code = 0
    for measurement in MEASUREMENTS:
        if measurement not in medians:
            continue
        times = medians[measurement]
        line = f"{measurement}: " + ", ".join(f"{host} {times[host]:.2f} s" for host in HOSTS)
        for host, limit in GATES.get(measurement, ()):
            ratio = times[host] / times["xunit-jit"]
            verdict = "ok" if ratio <= limit else "FAILED"
            if verdict == "FAILED":
                code = 1
            line += f" — {host} ratio {ratio:.3f} (limit {limit:g}): {verdict}"
        lines.append(line)
    return lines, code


def evaluate_baseline(medians, tolerance):
    lines = []
    code = 0
    for workload, times in medians.items():
        for engine in ("jit", "aot"):
            before = times[f"baseline-{engine}"]
            after = times[f"framework-{engine}"]
            change = 100 * (after - before) / before
            failed = after > before * (1 + tolerance / 100)
            if failed:
                code = 1
            lines.append(f"{workload} {engine}: {before * 1000:.3f} ms -> {after * 1000:.3f} ms "
                         f"({change:+.2f}%, limit +{tolerance:g}%): {'FAILED' if failed else 'ok'}")
    return lines, code


def capped(command, seconds):
    # Windows timeout.exe is an interactive delay, not the GNU command wrapper.
    if platform.system() != "Linux":
        return command
    prefix = CAP if shutil.which("systemd-run") else []
    timeout = ["timeout", str(seconds)] if shutil.which("timeout") else []
    return prefix + timeout + command


def build_command(project):
    return capped(["dotnet", "build", project, "-c", "Release", "-m:2", "-nodeReuse:false", "-nologo"], BUILD_TIMEOUT)


def publish_command(project, rid, out):
    return capped(["dotnet", "publish", project, "-c", "Release", "-r", rid, "-o", out, "-m:2", "-nodeReuse:false", "-nologo"],
                  PUBLISH_TIMEOUT)


def runtime_identifier():
    system = {"Linux": "linux", "Darwin": "osx", "Windows": "win"}[platform.system()]
    arch = "arm64" if platform.machine().lower() in ("arm64", "aarch64") else "x64"
    return f"{system}-{arch}"


def log(message):
    print(f"compare: {message}", file=sys.stderr, flush=True)


def run_step(command, what, seconds):
    log(what)
    completed = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, errors="replace", timeout=seconds)
    if completed.returncode != 0:
        tail = "\n".join((completed.stdout + completed.stderr).splitlines()[-40:])
        raise ToolFailure(f"{what} failed with exit code {completed.returncode}\n{tail}")


def prepare(name, work, sources, baseline=None):
    """Write one source set, build the hosts and return their commands."""
    root = os.path.join(work, name)
    sources_dir = os.path.join(root, "src")
    if baseline and os.path.exists(sources_dir):
        raise ToolFailure(f"use a fresh --keep directory to avoid compiling stale sources from {sources_dir}")
    for relative, text in sources:
        path = os.path.join(sources_dir, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(text)
    assembly = SYNTHETIC_NAME if name == "synthetic" else SLICE_NAME
    projects = write_projects(sources_dir, root, assembly, baseline)
    executable = assembly + (".exe" if platform.system() == "Windows" else "")
    commands = {}
    for host, project in projects.items():
        run_step(build_command(project), f"building the {name} {host} host", BUILD_TIMEOUT)
        commands[host + "-jit"] = ["dotnet", os.path.join(root, host, "bin", "Release", "net11.0", assembly + ".dll")]
        if host != "xunit":
            published = os.path.join(root, "publish" if host == "framework" else "baseline-publish")
            run_step(publish_command(project, runtime_identifier(), published), f"publishing the {name} {host} host",
                     PUBLISH_TIMEOUT)
            commands[host + "-aot"] = [os.path.join(published, executable)]
    return commands


def slice_sources():
    sources = []
    for folder in SLICE_FOLDERS:
        for path in sorted(glob.glob(os.path.join(SLICE, folder, "**", "*.cs"), recursive=True)):
            with open(path, encoding="utf-8") as handle:
                sources.append((os.path.relpath(path, SLICE), handle.read()))
    return sources


def timed(command, output, expected=None):
    with open(output, "wb") as sink:
        start = time.perf_counter()
        with subprocess.Popen(command, cwd=os.path.dirname(output), stdout=sink, stderr=subprocess.STDOUT) as child:
            if platform.system() == "Windows":
                try:
                    code = child.wait(timeout=RUN_TIMEOUT)
                except subprocess.TimeoutExpired:
                    child.kill()
                    raise
            else:
                # POSIX wait(timeout) can poll in 50 ms increments. Block on the child directly
                # so this overhead does not dominate a filtered NativeAOT run.
                expired = threading.Event()

                def abort():
                    expired.set()
                    child.kill()

                timer = threading.Timer(RUN_TIMEOUT, abort)
                timer.start()
                try:
                    code = child.wait()
                finally:
                    timer.cancel()
                if expired.is_set():
                    raise subprocess.TimeoutExpired(command, RUN_TIMEOUT)
            elapsed = time.perf_counter() - start
    if code != 0 or expected is not None:
        with open(output, encoding="utf-8", errors="replace") as handle:
            lines = handle.read().splitlines()
        if code != 0:
            tail = "\n".join(lines[-20:])
            raise ToolFailure(f"{' '.join(command)} exited with {code}\n{tail}")
        if not lines or lines[-1] != f"result: {expected} passed, 0 failed":
            raise ToolFailure(f"expected {expected} passes in {output}, got {lines[-1:]}")
    return elapsed


def measure(name, commands, runs, work, expected=None):
    """One unmeasured warm-up run per host, then `runs` rounds that run each host once."""
    log(f"measuring {name}")
    outputs = os.path.join(work, "runs")
    os.makedirs(outputs, exist_ok=True)
    slug = name.replace(" ", "-")
    hosts = tuple(commands)
    times = {host: [] for host in hosts}
    for round_number in range(-1, runs):
        order = reversed(hosts) if round_number >= 0 and round_number % 2 else hosts
        for host in order:
            duration = timed(commands[host], os.path.join(outputs, f"{slug}-{host}.out"), expected)
            if round_number >= 0:
                times[host].append(duration)
    with open(os.path.join(outputs, f"{slug}-seconds.json"), "w", encoding="utf-8") as data:
        json.dump(times, data, indent=2)
    return {host: median(values) for host, values in times.items()}


def check_listings(commands, expected=None):
    reference = None
    for host, command in commands.items():
        listed = subprocess.run(command + ["--list"], capture_output=True, encoding="utf-8", timeout=RUN_TIMEOUT)
        ids = listed.stdout.splitlines()
        unique = set(ids)
        if listed.returncode or not ids or len(ids) != len(unique) or (expected is not None and len(ids) != expected):
            raise ToolFailure(f"{host} listed {len(ids)} tests ({len(unique)} unique, exit {listed.returncode}), "
                              f"expected {expected if expected is not None else 'a nonempty selection'}")
        if reference is not None and reference != unique:
            raise ToolFailure(f"{host} listed a different workload, first different ID: {min(reference ^ unique)}")
        reference = unique
    return len(reference)


def measure_all(only, runs, work, baseline=None):
    medians = {}
    if only in (None, "synthetic"):
        hosts = prepare("synthetic", work, synthetic_sources(), baseline)
        count = check_listings(hosts if baseline else {"framework-jit": hosts["framework-jit"]}, CLASSES * TESTS_PER_CLASS)
        medians["synthetic suite"] = measure("synthetic suite", hosts, runs, work, count if baseline else None)
        one = {host: command + ["--filter-method" if host == "xunit-jit" else "--filter", ONE_TEST]
               for host, command in hosts.items()}
        if baseline:
            check_listings(one, 1)
        medians["one synthetic test"] = measure("one synthetic test", one, runs, work, 1 if baseline else None)
    if only in (None, "slice"):
        hosts = prepare("slice", work, slice_sources(), baseline)
        count = check_listings(hosts) if baseline else None
        medians["slice"] = measure("slice", hosts, runs, work, count)
    return medians


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--runs", type=int, default=5)
    parser.add_argument("--only", choices=("synthetic", "slice"))
    parser.add_argument("--keep", metavar="DIR")
    parser.add_argument("--baseline", type=os.path.abspath, metavar="CHECKOUT",
                        help="compare both Darkraise engines with a different checkout instead of xUnit")
    parser.add_argument("--max-regression-percent", type=float, metavar="N", default=0.0,
                        help="per-workload tolerance against --baseline (default 0)")
    args = parser.parse_args(argv)
    if args.runs < 1:
        parser.error("--runs must be 1 or more")
    tolerance = args.max_regression_percent
    if not math.isfinite(tolerance) or tolerance < 0:
        parser.error("--max-regression-percent must be a non-negative finite number")
    if args.baseline:
        for project in (TESTING, GENERATORS):
            other = os.path.join(args.baseline, os.path.relpath(project, ROOT))
            if not os.path.isfile(other) or os.path.samefile(project, other):
                parser.error(f"--baseline must supply a separate checkout of {os.path.relpath(project, ROOT)}")
    elif tolerance:
        parser.error("--max-regression-percent requires --baseline")
    work = os.path.abspath(args.keep) if args.keep else tempfile.mkdtemp(prefix="darkraise-compare-")
    os.makedirs(work, exist_ok=True)
    try:
        medians = measure_all(args.only, args.runs, work, args.baseline)
    except (ToolFailure, subprocess.TimeoutExpired, OSError) as failure:
        print(f"compare: {failure}", file=sys.stderr)
        return 2
    finally:
        if not args.keep:
            shutil.rmtree(work, ignore_errors=True)
        subprocess.run(["dotnet", "build-server", "shutdown"], cwd=ROOT, capture_output=True, timeout=300)
    lines, code = evaluate_baseline(medians, tolerance) if args.baseline else evaluate(medians)
    for line in lines:
        print(line)
    return code


if __name__ == "__main__":
    sys.exit(main())
