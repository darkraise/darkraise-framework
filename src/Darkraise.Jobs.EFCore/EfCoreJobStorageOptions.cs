namespace Darkraise.Jobs.EFCore;

/// <summary>
/// Configuration options for the EF Core job storage.
/// </summary>
public sealed class EfCoreJobStorageOptions
{
    /// <summary>
    /// Gets or sets the table name prefix. Default is empty.
    /// </summary>
    public string TablePrefix { get; set; } = "";

    /// <summary>
    /// Gets or sets the database schema. Default is null (provider default).
    /// </summary>
    public string? Schema { get; set; }

    /// <summary>
    /// Gets or sets whether to automatically create tables on registration.
    /// Default is false.
    /// </summary>
    public bool AutoCreateTables { get; set; }
}
