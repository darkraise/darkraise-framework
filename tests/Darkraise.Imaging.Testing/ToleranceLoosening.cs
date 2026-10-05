using System.Globalization;
using System.Text.Json;

namespace Darkraise.Imaging.Testing;

public static class ToleranceLoosening
{
    public static IReadOnlyList<string> Compare(string baseJson, string headJson)
    {
        var baseRows = Index(baseJson);
        var headRows = Index(headJson);
        var offenders = new List<string>();
        foreach (var (key, head) in headRows)
        {
            if (!baseRows.TryGetValue(key, out var b))
                continue; // new rows can't loosen
            bool loosened =
                head.MaxPerChannelDelta > b.MaxPerChannelDelta
                || (head.MeanDelta ?? double.MaxValue) > (b.MeanDelta ?? double.MaxValue)
                || (head.MinSsim ?? double.MinValue) < (b.MinSsim ?? double.MinValue)
                || (head.MinIoU ?? double.MinValue) < (b.MinIoU ?? double.MinValue);
            if (loosened && head.DecisionRef == b.DecisionRef) // unchanged decisionRef => not authorized
                offenders.Add(key);
        }
        return offenders;
    }

    private static Dictionary<string, ToleranceRow> Index(string json)
    {
        var file = JsonSerializer.Deserialize(json, ImagingTestingJsonContext.Default.ToleranceFile)!;
        var map = new Dictionary<string, ToleranceRow>();
        foreach (var r in file.Rows)
        {
            string depth =
                r.Depth.ValueKind == JsonValueKind.String
                    ? "both"
                    : r.Depth.GetInt32().ToString(CultureInfo.InvariantCulture);
            map[$"{r.Id}@{depth}"] = r;
        }
        return map;
    }
}
