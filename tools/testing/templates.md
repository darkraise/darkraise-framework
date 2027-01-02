# Start a Darkraise test project

Install the local template once from the root of this checkout. The generated project uses the standalone runner, targets .NET 11 and enables NativeAOT publishing. Point `--framework-root` at the checkout, relative to the generated project or as an absolute path. This example creates a project under `tests`.

```sh
dotnet new install ./tools/testing/templates/darkraise-tests
dotnet new darkraise-tests -n Example.Tests -o tests/Example.Tests --framework-root ../..
dotnet run --project tests/Example.Tests -c Release -- --verbose
dotnet run --project tests/Example.Tests -c Release -- --filter LengthCountsCharacters
```

The generated example contains two inline rows and one asynchronous fact. The full run should pass all three cases. Add project references to the libraries under test. For IDE test discovery and `dotnet test`, follow the [Microsoft.Testing.Platform opt-in instructions](../../src/Darkraise.Testing/README.md#opting-in).

To publish on a Windows x64 developer machine with the .NET NativeAOT toolchain installed, run these PowerShell commands. Change the runtime identifier and executable suffix for a different target.

```powershell
dotnet publish tests/Example.Tests -c Release -r win-x64 -o ./artifacts/example-native
./artifacts/example-native/Example.Tests.exe --verbose
```

## Run the template smoke check

From the checkout root, run `python tools/testing/smoke.py` with Python 3, the repository SDK and the NativeAOT toolchain for your host. The script installs the template in a temporary template cache, generates a project and adds [SmokeTests.cs](SmokeTests.cs). It builds and publishes in the same temporary directory, then cleans up automatically.

Both the JIT and native executables should report 12 passes and two skips. The script checks fixture lifetimes, typed asynchronous rows from a parameterized provider, class data, combinations, retries with fresh instances, conditional skips, property checks and snapshots. Four filtered runs each select one case by row trait, stable key, numeric row ID or explicit opt-in with an exclusion.

## Async checks in the editor and build

The template references the generator and code fix projects as analyzers with `ReferenceOutputAssembly="false"`. Only the runtime is linked into the executable. The analyzer also runs on the command line, while the code fix is for Roslyn-based editors.

| Error | Cause | Resolution |
|---|---|---|
| DRTEST015 | The test discards an async assertion or `Record.ExceptionAsync`, including an explicit discard. | Await the call, return its task or include it in a group of awaited tasks. |
| DRTEST016 | A synchronous assertion or property check accepts an async callback as an `async void` delegate. | Use the asynchronous counterpart where available, for example `await Assert.AllAsync(items, async item => …)`. Otherwise await the work first and check the completed result. |

For a directly discarded invocation in an async method or synchronous void test, **Await the asynchronous assertion** inserts `await` and converts a synchronous test to `async Task`. The editor preserves `ConfigureAwait` and `AsTask` calls and leaves ordinary synchronous helper signatures and nested callbacks alone. The checks cover direct discards. They cannot trace arbitrary data flow through user code.

Run the editor tests separately with `dotnet test --project tests/Darkraise.Testing.CodeFixes.Tests/Darkraise.Testing.CodeFixes.Tests.csproj`. Uninstall the local template with `dotnet new uninstall ./tools/testing/templates/darkraise-tests` from the checkout root.
