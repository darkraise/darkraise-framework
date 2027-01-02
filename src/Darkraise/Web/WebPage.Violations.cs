using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// What goes against the policies of a page: its scripts hear of each in a task of its own, and the servers that the policies name
// get a report.
public sealed partial class WebPage
{
    // Of the page of the window, for all its frames.
    private PolicyReports? _reports;

    private PolicyReports? Reports =>
        Root is var root && root._options.Network is { } network
            ? root._reports ??= new PolicyReports(network, root._host)
            : null;

    private void GuardLoad(Load load)
    {
        if (load.Identity.Guard is not { } guard)
            return;
        guard.PlaceOf = load.PlaceIn;
        guard.ReachHere = () =>
        {
            load.Scripting?.ReachHere();
            return load.Scripting is not null;
        };
        guard.NonceSetOf = element => load.Scripting?.Dom.NonceSetOf(element);
        guard.Post = action =>
            _host.Post(() =>
            {
                if (!_disposed)
                    action();
            });
        guard.Violated = violation => Violated(load, violation);
        guard.Report = (kind, message, element) =>
            load.Runtime.Add(
                kind,
                RuntimeIssues.Cut(message),
                element is null ? load.FileName : load.LocationOf(element.SourcePosition)
            );
    }

    private void Violated(Load load, PolicyViolation violation)
    {
        (string Address, int Line, int Column)? place = load.Scripting?.PlaceNow;
        PageIdentity identity = load.Identity;
        var text = new ViolationText
        {
            Document = ViolationText.Stripped(identity.Address),
            Referrer = ViolationText.Stripped(identity.Referrer),
            Blocked = ViolationText.Stripped(violation.Blocked),
            Directive = violation.Directive,
            Policy = violation.Policy.Text,
            IsReport = violation.Policy.IsReport,
            Sample = violation.Sample,
            Status = identity.Status,
            Source = place is { } at ? ViolationText.Stripped(at.Address) : null,
            Line = place?.Line ?? 0,
            Column = place?.Column ?? 0,
        };
        if (identity.CodePolicy is { } policies)
            SendReports(load, policies, violation.Policy, text, identity.Initiator, address => identity.ReferrerTo(address));
        if (load.Scripting is { } scripting)
            scripting.Dom.QueueViolation(text, violation.Element);
        else
            load.Unheard.Add((text, violation.Element));
    }

    // The server of a page in a frame is told that others show it; the pages around it hear nothing of that (CSP 3 §6.4.2.1).
    private void ReportFraming(
        Load load,
        WebDocument document,
        WebAddress address,
        WebOrigin own,
        IReadOnlyList<WebOrigin> around
    )
    {
        if (!ContentPolicies.HasFraming(document.Headers))
            return;
        PageIdentity identity = PageIdentity.OfAnswer(address, document.IsLocalNetwork, null, PlaceOf(load.Allows));
        CodePolicy policies = identity.CodePolicy!;
        policies.Add(document.Headers);
        string place = ViolationText.Stripped(address.ToString());
        foreach (LoadPolicy violated in policies.ViolatedByFraming(own, around))
            SendReports(
                load,
                policies,
                violated,
                new ViolationText
                {
                    Document = place,
                    Blocked = place,
                    Directive = "frame-ancestors",
                    Policy = violated.Text,
                    IsReport = violated.IsReport,
                    Status = document.Result.Status,
                },
                identity.Initiator,
                static _ => null
            );
    }

    private void SendReports(
        Load load,
        CodePolicy policies,
        LoadPolicy policy,
        ViolationText text,
        NetworkInitiator initiator,
        Func<string, string?> referrerTo
    )
    {
        (IReadOnlyList<WebAddress> places, bool isEndpoint) = policies.ReportsOf(policy);
        if (places.Count == 0 || Reports is not { } reports || !load.MayReport(policy, text))
            return;
        byte[]? body = isEndpoint
            ? text.ToEndpoint(_options.Network?.UserAgent ?? PageNetworkOptions.DefaultUserAgent)
            : text.ToReport();
        if (body is null)
            return;
        foreach (WebAddress place in places)
        {
            string address = (policies.Upgrades ? InsecureRequests.Upgraded(place) : place).ToString();
            reports.Send(
                new NetworkRequest
                {
                    Address = address,
                    Destination = NetworkDestination.Report,
                    Initiator = initiator,
                    Method = "POST",
                    Headers =
                    [
                        new NetworkHeader("Content-Type", isEndpoint ? "application/reports+json" : "application/csp-report"),
                    ],
                    Body = body,
                    Referrer = referrerTo(address),
                    Mode = isEndpoint ? NetworkMode.Cors : NetworkMode.NoCors,
                    Credentials = NetworkCredentials.SameOrigin,
                    Redirect = NetworkRedirect.Error,
                    CacheMode = NetworkCacheMode.NoStore,
                }
            );
        }
    }

    private sealed partial class Load
    {
        private const int MostReports = 100;

        private readonly HashSet<(LoadPolicy Policy, ViolationText Text)> _reported = [];

        // What went against a policy before there was an engine that could be told.
        internal List<(ViolationText Text, Text.Html.Core.HtmlElement? Element)> Unheard { get; } = [];

        // The same is reported once.
        internal bool MayReport(LoadPolicy policy, ViolationText text) =>
            _reported.Count < MostReports && _reported.Add((policy, text));
    }
}
