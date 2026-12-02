namespace Darkraise.Benchmarks.Data;

public sealed class BenchCustomer
{
    public long Id { get; set; }

    public string Name { get; set; } = "";

    public string Email { get; set; } = "";

    public string Country { get; set; } = "";

    public bool IsActive { get; set; }

    public int Visits { get; set; }

    public decimal Balance { get; set; }

    public double Score { get; set; }

    public DateTime Created { get; set; }

    public Guid ExternalId { get; set; }

    public string? Notes { get; set; }
}

public sealed record CustomerSummary(long Id, string Name, decimal Balance);
