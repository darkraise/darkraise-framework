using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// The page's side of modules (HTML §8.1.4.2): what a name in an import stands for, by the page's import maps, the files of
// modules, asked for with the leave of the servers they come from, and the script elements, links and calls that need them.
// The engine links and runs them.
public sealed partial class WebPage
{
    private sealed partial class PageScript
    {
        // It waits for the whole document as a deferred script does, unless it is async, and for all that it imports.
        public bool IsModule { get; init; }

        public bool IsImportMap { get; init; }

        // Its text came from the address in `src`.
        public bool IsModuleFile { get; set; }

        // What its loading ended with: one of the two, once it is read.
        public ScriptModule? Module { get; set; }

        public ModuleFailure? Failure { get; set; }

        // A policy of the page does not let it run, of which its element hears nothing.
        public bool IsRefused { get; set; }
    }

    internal static NetworkCredentials CredentialsOf(HtmlElement element) =>
        "use-credentials".Equals(element.GetAttributeValue("crossorigin"), StringComparison.OrdinalIgnoreCase)
            ? NetworkCredentials.Include
            : NetworkCredentials.SameOrigin;

    private static CorsFetch FetchOf(Load load, HtmlElement element, string address) =>
        new(CredentialsOf(element), load.Identity.ReferrerTo(address, ReferrerPolicies.OfElement(element)));

    // For an element of another kind, which asks for the server's leave only when it says so.
    private static CorsFetch? CorsOf(Load load, HtmlElement element, string address) =>
        element.HasAttribute("crossorigin") ? FetchOf(load, element, address) : null;

    // The files that the document's elements name are asked for before there is an engine to link them, which then finds them
    // here.
    private static void AskForModules(Load load)
    {
        foreach (PageScript script in load.Scripts)
            if (script.IsModule && script.Element.GetAttributeValue("src") is { } src)
                AskForModule(load, script.Element, src, ModuleType.JavaScript);
    }

    private static void AskForModule(Load load, HtmlElement element, string href, ModuleType type)
    {
        WebReference file = load.Identity.Resolve(href);
        if (file.Kind == WebReferenceKind.Web)
            load.Files.Read(
                file,
                DestinationOf(type),
                static _ => true,
                static _ => { },
                cors: FetchOf(load, element, file.Location),
                gate: GateOf(load, element, href, type),
                tells: false
            );
    }

    private static LoadGate? GateOf(Load load, HtmlElement element, string href, ModuleType type) =>
        load.Identity.Guard is not { } guard ? null
        : element.LocalName != "link" ? guard.ScriptGateOf(element)
        : guard.LinkGateOf(element, href, DirectiveOf(type));

    private static PolicyDirective DirectiveOf(ModuleType type) =>
        type == ModuleType.Json ? PolicyDirective.Connect : PolicyDirective.ScriptElement;

    private static NetworkDestination DestinationOf(ModuleType type) =>
        type == ModuleType.Json ? NetworkDestination.Json : NetworkDestination.Script;

    // What a modulepreload link asks for, or null when no module is of that kind.
    private static ModuleType? PreloadedType(HtmlElement link) =>
        link.GetAttributeValue("as")?.ToLowerInvariant() switch
        {
            null or "" or "script" or "worker" or "sharedworker" or "serviceworker" or "audioworklet" or "paintworklet" =>
                ModuleType.JavaScript,
            "json" => ModuleType.Json,
            _ => null,
        };

    // A modulepreload link is there, perhaps not for the first time.
    private void PreloadModule(Load load, HtmlElement link, string href)
    {
        if (!_options.RunsScripts || load.PreloadedModules.TryGetValue(link, out string? known) && known == href)
            return;
        load.PreloadedModules.AddOrUpdate(link, href);
        if (PreloadedType(link) is { } named)
            load.TellRefused(link, "module", href, load.Identity.Resolve(href), DirectiveOf(named));
        if (load.Scripting is { } scripting)
        {
            scripting.Preload(link, href);
            return;
        }
        load.NamedModules.Add((link, href));
        if (load.IsEarly && PreloadedType(link) is { } type)
            AskForModule(load, link, href, type);
    }

    private sealed partial class Load
    {
        // The modulepreload links seen so far, each with its address then.
        internal ConditionalWeakTable<HtmlElement, string> PreloadedModules { get; } = [];

        // Those that came before there was an engine.
        internal List<(HtmlElement Link, string Href)> NamedModules { get; } = [];
    }

    private sealed partial class PageScripting : IModuleHost
    {
        private readonly ImportMaps _importMaps = new();

        // The modules asked for, whether each was read, and the links that wait to hear of that.
        private readonly Dictionary<(string Address, ModuleType Type), ModuleState> _modules = [];
        private long _moduleText;

        private sealed class ModuleState
        {
            public bool? IsRead { get; set; }

            public List<HtmlElement>? Links { get; set; }
        }

        // A file as a module's text, or why it is none.
        private readonly record struct ModuleAnswer(
            string? Text,
            string Address,
            string? Refusal,
            NetworkFailure Failure,
            ReferrerPolicy Policy
        );

        ModuleAddress IModuleHost.Resolve(string specifier, ModuleReferrer referrer) =>
            _importMaps.Resolve(
                specifier,
                referrer.Address ?? (referrer.Origin as ScriptOrigin)?.Base ?? Identity.BaseAddress.ToString(),
                referrer.IsCall,
                referrer.Origin is ScriptOrigin { IsMuted: true }
            );

        void IModuleHost.Fetch(ModuleRequest request)
        {
            var state = new ModuleState();
            bool isAsked = false;
            _modules[(request.Address, request.Type)] = state;
            var element = request.Tag as HtmlElement;
            var origin = request.Referrer.Origin as ScriptOrigin;
            NetworkCredentials credentials = element is null
                ? origin?.Credentials ?? NetworkCredentials.SameOrigin
                : CredentialsOf(element);
            ReferrerPolicy? policy = element is null ? origin?.Policy : ReferrerPolicies.OfElement(element);
            string? integrity = element?.GetAttributeValue("integrity") ?? _importMaps.IntegrityOf(request.Address);
            bool isJson = request.Type == ModuleType.Json;
            WebReference file = ModuleFileOf(request.Address);
            LoadTerms terms = element is null ? origin?.Terms ?? default : Identity.Guard?.TermsOf(element) ?? default;
            LoadGate? gate =
                element is not null ? GateOf(_load, element, request.Address, request.Type)
                : isJson ? Identity.Guard?.GateNow(PolicyDirective.Connect)
                : Identity.Guard?.ModuleGateOf(terms with { Integrity = integrity });

            // Told before anyone else can name the module, and wait for this answer with leave of its own.
            if (gate?.RefusalOf(file) is { } refusal)
            {
                Identity.Guard!.TellRefusal(gate, file);
                Refuse(refusal, NetworkFailure.None);
                return;
            }
            if (file.Kind == WebReferenceKind.Object)
            {
                if (gate is not null)
                    Identity.Guard!.TellRefusal(gate, file);
                string address = file.Location;
                PageFile given = Dom.ObjectAt(address) is { } bytes
                    ? PageFile.Of(address, bytes)
                    : new PageFile
                    {
                        Location = address,
                        Reason = "The object URL was never made by this page, or it was revoked.",
                    };
                Take(Read(given));
                return;
            }
            if (file.Kind == WebReferenceKind.Local || !file.IsLoadable)
            {
                Refuse(file.Kind == WebReferenceKind.Local ? ReportClassification.ModuleOfFile : null, NetworkFailure.None);
                return;
            }
            isAsked = true;
            string? referrer =
                element is null && origin?.Asker is { } asker
                    ? Identity.ReferrerOf(asker, file.Location, policy)
                    : Identity.ReferrerTo(file.Location, policy);
            _load.Files.Read(
                file,
                DestinationOf(request.Type),
                Read,
                answer =>
                {
                    if (_page.Continue(_load))
                        Take(answer);
                },
                cors: new CorsFetch(credentials, referrer),
                gate: gate
            );

            ModuleAnswer Read(PageFile read)
            {
                string? refusal = read.RefusalAsModule(isJson) ?? read.RefusalByIntegrity(integrity);
                string? text = refusal is null ? TextOf(read.Content.Span) : null;
                return new ModuleAnswer(text, read.Location, refusal, read.Failure, read.ReferrerPolicy);
            }

            void Take(ModuleAnswer answer)
            {
                if (answer.Text is not { } text)
                {
                    Refuse(answer.Refusal, answer.Failure);
                    return;
                }
                _moduleText += text.Length;
                // A character takes two bytes, and what is read of a text a multiple of it.
                if (_moduleText > Limits.MaxLiveBytes / 4)
                {
                    Report(PageIssueKind.Limit, "The page's modules are longer than it may have: the rest are not loaded.");
                    Settle(isRead: false, () => request.Fail("Too much text"));
                    return;
                }
                // Its errors name the file as asked for; what it imports starts from where it came from.
                var from = new ScriptOrigin(_load.Shown(file.Location), 1, 1)
                {
                    Asker = answer.Address,
                    Credentials = credentials,
                    Policy = answer.Policy == ReferrerPolicy.Default ? policy : answer.Policy,
                    Terms = terms,
                    Address = file.Location,
                };
                if (isJson || text.Length < LongScript || text.Length > Limits.MaxSourceLength)
                {
                    Settle(isRead: true, () => request.Complete(text, answer.Address, from));
                    return;
                }
                _page.Compile(
                    _load,
                    () =>
                        ScriptCode.ReadModule(
                            text,
                            answer.Address,
                            from,
                            Limits,
                            _page._options.Limits.LoadingTaskTimeout,
                            _load.Token
                        ),
                    code =>
                        Settle(
                            isRead: true,
                            () =>
                            {
                                if (code is null)
                                    request.Complete(text, answer.Address, from);
                                else
                                    request.Complete(code);
                            }
                        )
                );
            }

            void Refuse(string? reason, NetworkFailure failure)
            {
                string reference = file.Kind == WebReferenceKind.Local ? _load.Shown(file.Location) ?? "" : request.Address;
                (PageIssueKind kind, string message) = ReportClassification.Unloaded("module", reference, file, reason, failure);
                message = RuntimeIssues.Cut(message);
                if (element is not null)
                    Report(element, kind, message);
                else
                    _load.Runtime.Add(kind, message, origin?.File ?? _load.FileName);
                if (isAsked)
                    Settle(isRead: false, () => request.Fail(message));
                else
                {
                    // Nothing else of the page waits for a file that is never asked for.
                    state.IsRead = false;
                    request.Fail(message);
                }
            }

            void Settle(bool isRead, Action answer) =>
                Dom.QueueTask(() =>
                {
                    state.IsRead = isRead;
                    answer();
                    foreach (HtmlElement link in state.Links ?? [])
                        Settled(link, isRead);
                    state.Links = null;
                    Dom.Checkpoint();
                });
        }

        private WebReference ModuleFileOf(string address) =>
            WebReference.ObjectOf(address) is { } made
                ? new WebReference(WebReferenceKind.Object, made, null)
                : Identity.Resolve(address);

        private ScriptLimits Limits => _page._options.Limits.Scripts;

        // A module is UTF-8, whatever its server or the page say.
        private static string TextOf(ReadOnlySpan<byte> bytes) =>
            Encoding.UTF8.GetString(bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes);

        /// <summary>Starts what the modulepreload links name that were there before the engine.</summary>
        public void PreloadNamed()
        {
            foreach ((HtmlElement link, string href) in _load.NamedModules)
                Preload(link, href);
            _load.NamedModules.Clear();
        }

        public void Preload(HtmlElement link, string href)
        {
            if (Engine.StoppedBy is not null)
                return;
            if (PreloadedType(link) is not { } type || Identity.AddressOf(href) is not { } address)
            {
                Settled(link, loaded: false);
                return;
            }
            Engine.PreloadModule(address, type, link);
            // The engine refuses more modules than it keeps.
            if (!_modules.TryGetValue((address, type), out ModuleState? state))
                Settled(link, loaded: false);
            else if (state.IsRead is { } isRead)
                Settled(link, isRead);
            else
                (state.Links ??= []).Add(link);
        }

        /// <summary>
        /// Does what a script asks for where the parser meets it, and not in its turn: a module is loaded with all it imports,
        /// an import map counts from here on. False for a script of another kind.
        /// </summary>
        public bool Prepare(PageScript script)
        {
            if (script.IsModule)
                LoadModule(script);
            else if (script.IsImportMap)
                AddImportMap(script);
            return script.IsModule || script.IsImportMap;
        }

        private void LoadModule(PageScript script)
        {
            HtmlElement element = script.Element;
            if (element.GetAttributeValue("src") is { } src)
            {
                script.IsModuleFile = true;
                if (Identity.AddressOf(src) is not { } address)
                {
                    var none = new WebReference(
                        WebReferenceKind.Refused,
                        "",
                        src.Length == 0 ? "The reference is empty."
                            : Identity.IsWeb ? "The address is not valid."
                            : ReportClassification.ModuleOfFile
                    );
                    NotLoaded(src, none, null);
                }
                // Also of a module that is there already, which something else may have been allowed to load.
                else if (
                    Identity.Guard is { IsActive: true } guard
                    && ModuleFileOf(address) is var file
                    && guard.ScriptGateOf(element).RefusalOf(file) is { } refusal
                )
                {
                    guard.TellRefusal(guard.ScriptGateOf(element), file);
                    NotLoaded(address, file, refusal);
                }
                else
                    Engine.LoadModule(address, element, Loaded);
                return;
            }
            string text = script.Inline;
            if (_load.Identity.Guard?.AllowsScript(element, text) == false)
            {
                script.IsRefused = true;
                Loaded(null, null);
                return;
            }
            Heap.Allocate(Heap.StringBytes(text.Length));
            script.Text = text;
            ScriptOrigin origin = WebPage.OriginOf(_load, script);
            string from = Identity.BaseAddress.ToString();
            if (text.Length < LongScript || text.Length > Limits.MaxSourceLength)
                Engine.LoadModuleText(text, from, origin, Loaded);
            else
                _page.Compile(
                    _load,
                    () =>
                        ScriptCode.ReadModule(text, from, origin, Limits, _page._options.Limits.LoadingTaskTimeout, _load.Token),
                    code =>
                    {
                        if (code is null)
                            Engine.LoadModuleText(text, from, origin, Loaded);
                        else
                            Engine.LoadModuleText(code, Loaded);
                    }
                );

            void NotLoaded(string reference, WebReference file, string? reason)
            {
                (PageIssueKind kind, string message) = ReportClassification.Unloaded("module", reference, file, reason);
                message = RuntimeIssues.Cut(message);
                Report(element, kind, message);
                var error = new ScriptError(ScriptErrorKind.Exception, "TypeError", message, 1, 1);
                Loaded(null, new ModuleFailure(error, null, IsFetch: true));
            }

            void Loaded(ScriptModule? module, ModuleFailure? failure)
            {
                script.Module = module;
                script.Failure = failure;
                script.IsRead = true;
                script.Arrived = _load.NextArrival();
            }
        }

        // Its element hears that a file is missing, of its own or of what it imports; the window hears of any other error,
        // after which the element counts as loaded.
        private void RunModule(PageScript script)
        {
            if (!IsShown || script.IsRefused || Engine.StoppedBy is not null)
                return;
            if (script.Module is { } module)
                Run(null, () => Engine.RunModule(module, Dom.Failed));
            else if (script.Failure is { IsFetch: false } failure)
            {
                Dom.Failed(failure.Error);
                Dom.Checkpoint();
            }
            else
            {
                // Every other file that is missing was told of when that was known.
                if (script.Failure is { Address: { } address } && !_modules.ContainsKey((address, ModuleType.JavaScript)))
                    Report(PageIssueKind.Limit, script.Failure.Error.Message + ".");
                Dom.Fire(script.Element, EventInterface.Event, "error", bubbles: false, cancelable: false);
                return;
            }
            if (IsShown && script.IsModuleFile)
                Dom.Fire(script.Element, EventInterface.Event, "load", bubbles: false, cancelable: false);
        }

        // Where the element stands in the page's file; one that a script made stands nowhere, and there is no end to those.
        private void Report(HtmlElement element, PageIssueKind kind, string message)
        {
            if (element.SourcePosition.IsKnown)
                _load.Add(element.SourcePosition, PageIssueSeverity.NotShown, kind, message);
            else
                Report(kind, message);
        }

        private void AddImportMap(PageScript script)
        {
            if (script.Element.HasAttribute("src"))
            {
                Report(script.Element, PageIssueKind.Script, ReportClassification.ImportMapOfFile);
                Settled(script.Element, loaded: false);
                return;
            }
            string text = script.Inline;
            if (_load.Identity.Guard?.AllowsScript(script.Element, text) == false)
                return;
            string from = Identity.BaseAddress.ToString();
            ScriptResult result = Engine.RunTask(() =>
            {
                _importMaps.Add(Engine.Realm, text, from, warning => Report(PageIssueKind.Script, warning));
                return JsValue.Undefined;
            });
            if (result.Error is { } error)
                Dom.Failed(error.WithOrigin(WebPage.OriginOf(_load, script)));
            Dom.Checkpoint();
        }
    }
}
