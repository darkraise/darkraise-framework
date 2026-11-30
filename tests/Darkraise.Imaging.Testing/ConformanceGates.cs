namespace Darkraise.Imaging.Testing;

public abstract record ConformanceGates
{
    private static readonly Dictionary<string, AssetGate> ByName = Enum.GetValues<AssetGate>().ToDictionary(GateName);

    private ConformanceGates() { }

    public sealed record All : ConformanceGates;

    public sealed record Only(IReadOnlySet<AssetGate> Gates) : ConformanceGates;

    public sealed record Unknown(string Name) : ConformanceGates;

    public static ConformanceGates Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return new All();
        var gates = new HashSet<AssetGate>();
        foreach (var part in value.Split(','))
        {
            var name = part.Trim();
            if (!ByName.TryGetValue(name, out var gate))
                return new Unknown(name);
            gates.Add(gate);
        }
        return new Only(gates);
    }

    public static string GateName(AssetGate gate) =>
        gate switch
        {
            AssetGate.Commit => "commit",
            AssetGate.Nightly => "nightly",
            AssetGate.Milestone => "milestone",
            _ => throw new ArgumentOutOfRangeException(nameof(gate)),
        };
}
