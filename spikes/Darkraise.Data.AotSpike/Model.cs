namespace Darkraise.Data.AotSpike;

public enum OrderStatus
{
    New = 0,
    Paid = 1,
    Shipped = 2,
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Balance { get; set; }
    public bool IsActive { get; set; }
    public Guid ExternalId { get; set; }
    public int? Age { get; set; }
    public long Visits { get; set; }
    public double Score { get; set; }
    public OrderStatus Status { get; set; }
}

public sealed class CustomerDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Balance { get; set; }
}

public sealed class Row
{
    public int Id;
    public string Name = "";
    public string? Email;
    public DateTime CreatedAt;
    public decimal Balance;
    public bool IsActive;
    public Guid ExternalId;
    public int? Age;
    public long Visits;
    public double Score;
    public int Status;
}

/// <summary>Stands in for a driver's row reader: typed getters by ordinal, plus a boxing getter.</summary>
public sealed class RowReader
{
    public static readonly string[] ColumnNames =
    [
        "Id", "Name", "Email", "CreatedAt", "Balance", "IsActive", "ExternalId", "Age", "Visits", "Score", "Status",
    ];

    private Row _row = new();

    public static int OrdinalOf(string column) => Array.IndexOf(ColumnNames, column);

    public void MoveTo(Row row) => _row = row;

    public bool IsNull(int ordinal) =>
        ordinal switch
        {
            2 => _row.Email is null,
            7 => _row.Age is null,
            _ => false,
        };

    public int GetInt32(int ordinal) =>
        ordinal switch
        {
            0 => _row.Id,
            7 => _row.Age.GetValueOrDefault(),
            10 => _row.Status,
            _ => throw Bad(ordinal),
        };

    public string GetString(int ordinal) =>
        ordinal switch
        {
            1 => _row.Name,
            2 => _row.Email!,
            _ => throw Bad(ordinal),
        };

    public DateTime GetDateTime(int ordinal) => ordinal == 3 ? _row.CreatedAt : throw Bad(ordinal);

    public decimal GetDecimal(int ordinal) => ordinal == 4 ? _row.Balance : throw Bad(ordinal);

    public bool GetBoolean(int ordinal) => ordinal == 5 ? _row.IsActive : throw Bad(ordinal);

    public Guid GetGuid(int ordinal) => ordinal == 6 ? _row.ExternalId : throw Bad(ordinal);

    public long GetInt64(int ordinal) => ordinal == 8 ? _row.Visits : throw Bad(ordinal);

    public double GetDouble(int ordinal) => ordinal == 9 ? _row.Score : throw Bad(ordinal);

    public object? GetValue(int ordinal) =>
        ordinal switch
        {
            0 => _row.Id,
            1 => _row.Name,
            2 => _row.Email,
            3 => _row.CreatedAt,
            4 => _row.Balance,
            5 => _row.IsActive,
            6 => _row.ExternalId,
            7 => _row.Age,
            8 => _row.Visits,
            9 => _row.Score,
            10 => _row.Status,
            _ => throw Bad(ordinal),
        };

    private static InvalidOperationException Bad(int ordinal) => new($"No column of that type at ordinal {ordinal}.");
}
