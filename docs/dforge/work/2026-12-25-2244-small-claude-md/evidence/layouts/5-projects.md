docs/guides/projects.md
# Projects

What each project beside the core library, Win32UI and WpfEx is for: the ones with an external dependency, then tests, tools
and samples.

@@ 293-299
@@ 311-316
- **Darkraise.Core.Tests** - the core suite's portable tests on `Darkraise.Testing` (`net10.0`, executable `darkraise-core-tests`, NativeAOT-publishable): `IO`, `Text`, Assets, Audio, Models, Git, Jobs, Net, Settings, Helpers, `Games/SpaceRanger`, Documents, DependencyInjection, Mailing, Crawling, Mvvm, Telegram, Configurations, Extensions, Logging, Business, Serialization, the root files and the Timing guard, moved from `Darkraise.Tests` with only the edits of src/Darkraise.Testing/README.md §Moving a file from xUnit, and the Remote module's tests (`Remote/`: the public types and the README's samples, each namespace of the module in a folder of its name, against the scripted server; the server-less tests of the test servers' support in `Remote/Servers`; and the behaviour tests against the servers in `Remote/Behaviour`); `Darkraise.Tests.AskpassHost` is copied beside the binary and its NativeAOT publish; it runs on the Microsoft Testing Platform through `Darkraise.Testing.Platform` (under the JIT it keeps dynamic code on, for coverage); `tools/test.sh --project core`, `dotnet test --project` and the CI framework steps run it. Not packed.
@@ 318-335
