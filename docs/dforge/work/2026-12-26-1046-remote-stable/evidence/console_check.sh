#!/usr/bin/env bash
# `connect` on a console of Windows, with keys and without a person: console_check.cs says what it tries. From Git Bash on Windows:
#
#   bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/console_check.sh
#
# It needs what tools/remote-check.sh built last (the scripted server), and builds the sample, whose program it starts. No window opens,
# and no file of the user is read: the sample gets an ssh_config, a key and a known_hosts file of its own. Under a minute.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../../../.."
OUT=artifacts/console-check; mkdir -p "$OUT"
cat > "$OUT/console-check.csproj" <<'P'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>Darkraise.Win32UI.Remote.Dev</AssemblyName><!-- to which the quick build grants its internals -->
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems><RunAnalyzers>false</RunAnalyzers>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../docs/dforge/work/2026-12-26-1046-remote-stable/evidence/console_check.cs" />
    <Reference Include="../../tests/Darkraise.Remote.Dev/bin/Release/net10.0/darkraise-core-tests.dll" />
    <Reference Include="../../tests/Darkraise.Remote.Dev/bin/Release/net10.0/Darkraise.dll" />
    <Reference Include="../../tests/Darkraise.Remote.Dev/bin/Release/net10.0/Darkraise.Testing.dll" />
  </ItemGroup>
</Project>
P
tools/dq/dq --limit 300 dotnet build samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj -c Release -nologo -v q -nodeReuse:false
tools/dq/dq --limit 300 dotnet build "$OUT/console-check.csproj" -c Release -nologo -v q -nodeReuse:false
timeout -k 5 120 dotnet "$OUT/bin/Release/net10.0/Darkraise.Win32UI.Remote.Dev.dll" \
  "$(cygpath -w "$PWD/samples/Darkraise.Remote.Sample/bin/Release/net10.0/darkraise-remote-sample.exe")"
