# Darkraise Framework

A modular .NET 11 application framework with **zero third-party dependencies in its core**. It ships a general-purpose
core library, a hardware-accelerated Win32/Direct2D desktop UI framework, a WPF extension layer, and opt-in data
provider packages.

## What's inside

| Project | Description |
| --- | --- |
| `Darkraise` | Core library (BCL only): dependency injection, repository pattern, CQRS, logging, background jobs, REST client, SMTP, Telegram bot, HTML/XPath parsing, an image engine with codecs for the common picture formats, PDF, a vector canvas with SVG, fonts and text shaping, books and Office documents, audio and video, an SSH and SFTP client that also speaks Telnet ([Remote](src/Darkraise/Remote/README.md)), clients for the language models of Anthropic, OpenAI, Google, Ollama and compatible servers ([Llm](src/Darkraise/Llm/README.md)), translation, language and embedding models that run on this machine ([Inference](src/Darkraise/Inference/README.md)), shared MVVM (`DarkraiseScreen`, conductors, `RelayCommand`), dialogs abstraction. Runs on Windows, Linux and macOS. |
| `Darkraise.Win32UI` | Pure Win32/Direct2D desktop UI framework — 90+ themed controls, fluent builder API, draml runtime XML markup views, MVVM with convention-based View resolution, data binding, theming (light/dark, accents, surfaces, density), NativeAOT compatible. No WPF, no WinForms. Also Windows automation (input, windows, screen capture, OCR, triggers) and crash dumps. |
| `Darkraise.WpfEx` | WPF framework: custom MVVM, runtime light/dark theming with 15 accent presets, ~1900 Lucide icons, themed control styles, dialogs. |
| `Darkraise.DataProvider.EFCore` (+ `SqlServer` / `Postgresql` / `Sqlite` / `MySql`) | EF Core bounded-context implementation of the core repository abstractions, one package per database provider. |
| `Darkraise.Jobs.EFCore`, `Darkraise.Logging.Serilog`, `Darkraise.Logging.OpenTelemetry`, `Darkraise.Api` | Optional integrations for job storage, logging sinks, and ASP.NET Core. |

## Referencing the framework

Four projects ship as NuGet packages — MIT-licensed, with XML documentation and symbol packages. Referencing
`Darkraise.Win32UI` or `Darkraise.WpfEx` pulls in the core `Darkraise` library transitively:

```bash
dotnet add package Darkraise
dotnet add package Darkraise.Win32UI
dotnet add package Darkraise.Win32UI.Generators   # compiles .drui/.draml markup views
dotnet add package Darkraise.WpfEx
```

Releases publish to GitHub Packages on every push to `master` (as `2.0.0-preview.<run>`) and to both GitHub Packages and
nuget.org on a `v*` tag — see [.github/workflows/publish.yml](.github/workflows/publish.yml). To build a package
locally:

```bash
dotnet pack src/Darkraise/Darkraise.csproj -c Release
```

Consumer projects can also reference the framework by `ProjectReference`:

```xml
<ItemGroup>
  <ProjectReference Include="path/to/darkraise-framework/src/Darkraise.Win32UI/Darkraise.Win32UI.csproj" />
</ItemGroup>
```

`Darkraise.Win32UI` targets `net11.0-windows`; the core `Darkraise` library targets `net11.0` and runs on Windows, Linux and macOS.

## Quickstart: a Win32UI app

```csharp
// Program.cs
using Darkraise.Win32UI.Application;

public static class Program
{
    [STAThread]
    public static void Main() => new App().Run();
}

// App.cs
using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

public class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        // Register your own services; AddWin32UI() runs afterwards and respects overrides.
    }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Hello Win32UI";
        config.Theme = AppTheme.Dark;
        config.Accent = AccentPreset.Blue;
        config.Assemblies = [typeof(App).Assembly];
    }
}

// ViewModels/ShellViewModel.cs
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace HelloApp.ViewModels;

[RootViewModel]
public class ShellViewModel : DarkraiseScreen
{
    private string _status = "Ready";

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public void Greet() => Status = $"Hello from Win32UI at {DateTime.Now:T}";
}

// Views/ShellView.cs — resolved by convention: ShellViewModel → ShellView
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using HelloApp.ViewModels;

namespace HelloApp.Views;

public class ShellView : ViewBase<ShellViewModel>
{
    protected override Control BuildView(ShellViewModel vm) =>
        View.Stack(
                Orientation.Vertical,
                16,
                View.Label("Hello, Win32UI").FontSize(FontSize.Xl).Bold(),
                View.Label().Bind(vm, x => x.Status).Muted(),
                View.Button("Greet").OnClick(vm.Greet)
            )
            .Padding(24);
}
```

`DarkraiseApplication.Run()` sets up the DI container, scans the configured assemblies for `[ViewModel]`-attributed
classes, locates the `[RootViewModel]`, resolves its View, and pumps the message loop until the app shuts down.
See [docs/win32ui/getting-started.md](docs/win32ui/getting-started.md) for the full walkthrough, and
`samples/Darkraise.Win32UIDemo` for a complete showcase of every control.

## Building the repository

```bash
dotnet build "Darkraise Framework.slnx"                    # build the entire solution
dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj                 # portable core suite (any OS)
dotnet test --project tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj # Win32UI suite (Windows)
csharpier format .                                         # format (printWidth 130)
```

Requires the .NET 11 SDK (`global.json` holds the oldest accepted version). An app runs on the
[systems .NET 11 supports](https://github.com/dotnet/core/blob/main/release-notes/11.0/supported-os.md) and, on x64,
needs a processor with SSE4.2 and POPCNT (x86-64-v2). The Win32UI framework and its demo/tests run on Windows.

## Documentation

- [Win32UI getting started](docs/win32ui/getting-started.md) — full application walkthrough: lifecycle, theming,
  dialogs, multi-window, shutdown modes, exception handling, single instance, NativeAOT.
- [The Remote module](src/Darkraise/Remote/README.md) — SSH shells, commands, SFTP, tunnels, forwards, jump hosts,
  `ssh_config`, Telnet and raw TCP: a first program, every option, limits, failures, speed.
- [Language models](src/Darkraise/Llm/README.md) — answers, streams, typed answers, tools, pictures, translation: samples, what
  each provider does with an option, errors and retries, local servers.
- [Models on this machine](src/Darkraise/Inference/README.md) — translation, language models, tools, vectors, labels, proofreading: samples, the files
  that are read, processor and graphics card, measured speed, what was not tried.
- [Win32UI known limitations](docs/win32ui/known-limitations.md) — current gaps and platform constraints.

## License

MIT — see [LICENSE](LICENSE). Embedded icon geometry is derived from the [Lucide](https://lucide.dev) icon set
(ISC license); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
