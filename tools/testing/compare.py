#!/usr/bin/env python3
"""Measure the framework's hosts against an xUnit host built from the same sources.

compare.py [--runs N] [--only synthetic|slice] [--keep DIR]

Builds, in a temporary directory, the framework host under the JIT, the framework host published with NativeAOT and
an xUnit host under the JIT, for a synthetic suite of 20,000 empty tests and for a copy of tests/Darkraise.Core.Tests.
Prints the median wall time of each host per measurement; exits 1 when a gated ratio is above its limit, 2 when a
build, a publish or a run fails.
"""

import argparse
import glob
import os
import platform
import shutil
import statistics
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SLICE = os.path.join(ROOT, "tests", "Darkraise.Core.Tests")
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


def project_text(host, assembly_name, sources_dir):
    properties = [
        "<OutputType>Exe</OutputType>",
        "<TargetFramework>net10.0</TargetFramework>",
        f"<AssemblyName>{assembly_name}</AssemblyName>",
        "<RootNamespace>Darkraise.Tests</RootNamespace>",
        "<ImplicitUsings>enable</ImplicitUsings>",
        "<Nullable>enable</Nullable>",
        "<AllowUnsafeBlocks>true</AllowUnsafeBlocks>",
        "<EnableDefaultCompileItems>false</EnableDefaultCompileItems>",
    ]
    references = [f'<ProjectReference Include="{msbuild_path(CORE)}" />']
    if host == "framework":
        properties += ["<IsAotCompatible>true</IsAotCompatible>", "<PublishAot>true</PublishAot>"]
        using = "Darkraise.Testing"
        references += [
            f'<ProjectReference Include="{msbuild_path(TESTING)}" />',
            f'<ProjectReference Include="{msbuild_path(GENERATORS)}" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />',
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


def write_projects(sources_dir, work_dir, assembly_name):
    projects = {}
    for host in ("framework", "xunit"):
        directory = os.path.join(work_dir, host)
        os.makedirs(directory, exist_ok=True)
        path = os.path.join(directory, f"{assembly_name}.csproj")
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(project_text(host, assembly_name, os.path.abspath(sources_dir)))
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


def capped(command, seconds):
    prefix = CAP if shutil.which("systemd-run") else []
    return prefix + ["timeout", str(seconds)] + command


def build_command(project):
    return capped(["dotnet", "build", project, "-c", "Release", "-m:2", "-nologo"], BUILD_TIMEOUT)


def publish_command(project, rid, out):
    return capped(["dotnet", "publish", project, "-c", "Release", "-r", rid, "-o", out, "-m:2", "-nologo"], PUBLISH_TIMEOUT)


def runtime_identifier():
    system = {"Linux": "linux", "Darwin": "osx", "Windows": "win"}[platform.system()]
    arch = "arm64" if platform.machine().lower() in ("arm64", "aarch64") else "x64"
    return f"{system}-{arch}"


def log(message):
    print(f"compare: {message}", file=sys.stderr, flush=True)


def run_step(command, what):
    log(what)
    completed = subprocess.run(command, cwd=ROOT, capture_output=True, text=True)
    if completed.returncode != 0:
        tail = "\n".join((completed.stdout + completed.stderr).splitlines()[-40:])
        raise ToolFailure(f"{what} failed with exit code {completed.returncode}\n{tail}")


def prepare(name, work, sources):
    """Writes one source set and builds its three hosts; returns each host's command."""
    root = os.path.join(work, name)
    sources_dir = os.path.join(root, "src")
    for relative, text in sources:
        path = os.path.join(sources_dir, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(text)
    assembly = SYNTHETIC_NAME if name == "synthetic" else SLICE_NAME
    projects = write_projects(sources_dir, root, assembly)
    run_step(build_command(projects["framework"]), f"building the {name} framework host")
    published = os.path.join(root, "publish")
    run_step(publish_command(projects["framework"], runtime_identifier(), published), f"publishing the {name} framework host")
    run_step(build_command(projects["xunit"]), f"building the {name} xUnit host")
    executable = assembly + (".exe" if platform.system() == "Windows" else "")
    return {
        "framework-jit": ["dotnet", os.path.join(root, "framework", "bin", "Release", "net10.0", assembly + ".dll")],
        "framework-aot": [os.path.join(published, executable)],
        "xunit-jit": ["dotnet", os.path.join(root, "xunit", "bin", "Release", "net10.0", assembly + ".dll")],
    }


def slice_sources():
    sources = []
    for path in sorted(glob.glob(os.path.join(SLICE, "**", "*.cs"), recursive=True)):
        relative = os.path.relpath(path, SLICE)
        if relative.split(os.sep)[0] in ("bin", "obj"):
            continue
        with open(path, encoding="utf-8") as handle:
            sources.append((relative, handle.read()))
    return sources


def timed(command, output):
    with open(output, "wb") as sink:
        start = time.perf_counter()
        completed = subprocess.run(command, cwd=os.path.dirname(output), stdout=sink, stderr=subprocess.STDOUT,
                                   timeout=RUN_TIMEOUT)
        elapsed = time.perf_counter() - start
    if completed.returncode != 0:
        with open(output, encoding="utf-8", errors="replace") as handle:
            tail = "\n".join(handle.read().splitlines()[-20:])
        raise ToolFailure(f"{' '.join(command)} exited with {completed.returncode}\n{tail}")
    return elapsed


def measure(name, commands, runs, work):
    """One unmeasured warm-up run per host, then `runs` rounds that run each host once."""
    log(f"measuring {name}")
    outputs = os.path.join(work, "runs")
    os.makedirs(outputs, exist_ok=True)
    slug = name.replace(" ", "-")
    for host in HOSTS:
        timed(commands[host], os.path.join(outputs, f"{slug}-{host}.out"))
    times = {host: [] for host in HOSTS}
    for _ in range(runs):
        for host in HOSTS:
            times[host].append(timed(commands[host], os.path.join(outputs, f"{slug}-{host}.out")))
    return {host: median(values) for host, values in times.items()}


def check_listing(command):
    listed = subprocess.run(command + ["--list"], capture_output=True, text=True, timeout=RUN_TIMEOUT)
    count = len(listed.stdout.splitlines())
    if listed.returncode != 0 or count != CLASSES * TESTS_PER_CLASS:
        raise ToolFailure(f"the synthetic framework host listed {count} tests (exit {listed.returncode}), "
                          f"expected {CLASSES * TESTS_PER_CLASS}")


def measure_all(only, runs, work):
    medians = {}
    if only in (None, "synthetic"):
        hosts = prepare("synthetic", work, synthetic_sources())
        check_listing(hosts["framework-jit"])
        medians["synthetic suite"] = measure("synthetic suite", hosts, runs, work)
        one = {
            "framework-jit": hosts["framework-jit"] + ["--filter", ONE_TEST],
            "framework-aot": hosts["framework-aot"] + ["--filter", ONE_TEST],
            "xunit-jit": hosts["xunit-jit"] + ["--filter-method", ONE_TEST],
        }
        medians["one synthetic test"] = measure("one synthetic test", one, runs, work)
    if only in (None, "slice"):
        hosts = prepare("slice", work, slice_sources())
        medians["slice"] = measure("slice", hosts, runs, work)
    return medians


def main(argv=None):
    parser = argparse.ArgumentParser(description="Measure the framework's hosts against xUnit.")
    parser.add_argument("--runs", type=int, default=5)
    parser.add_argument("--only", choices=("synthetic", "slice"))
    parser.add_argument("--keep", metavar="DIR")
    args = parser.parse_args(argv)
    if args.runs < 1:
        parser.error("--runs must be 1 or more")
    work = os.path.abspath(args.keep) if args.keep else tempfile.mkdtemp(prefix="darkraise-compare-")
    os.makedirs(work, exist_ok=True)
    try:
        medians = measure_all(args.only, args.runs, work)
    except (ToolFailure, subprocess.TimeoutExpired) as failure:
        print(f"compare: {failure}", file=sys.stderr)
        return 2
    finally:
        if not args.keep:
            shutil.rmtree(work, ignore_errors=True)
        subprocess.run(["dotnet", "build-server", "shutdown"], cwd=ROOT, capture_output=True, timeout=300)
    lines, code = evaluate(medians)
    for line in lines:
        print(line)
    return code


if __name__ == "__main__":
    sys.exit(main())
