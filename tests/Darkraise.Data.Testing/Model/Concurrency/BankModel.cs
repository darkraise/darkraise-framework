using System.ComponentModel.DataAnnotations;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Testing.Model.Concurrency;

// The bank model of the concurrency, property-value, savepoint and bulk rows. Its own namespace, because the grouping
// model already declares a ledger: rows name these types as Bank.<Type>.

/// <summary>The principal of accounts, with a rate a bulk update reads through a join.</summary>
public sealed class Branch
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Rate { get; set; }

    public List<Account> Accounts { get; set; } = [];
}

/// <summary>The account status, stored as its integer.</summary>
public enum AccountStatus
{
    Open,
    Frozen,
    Closed,
}

/// <summary>An account with an application-managed token, <see cref="Version"/>, and a shadow property <c>Region</c>.</summary>
public sealed class Account
{
    public int Id { get; set; }

    public string Owner { get; set; } = "";

    public decimal Balance { get; set; }

    public AccountStatus Status { get; set; }

    public string? Note { get; set; }

    public int? BranchId { get; set; }

    public Branch? Branch { get; set; }

    public List<Entry> Entries { get; set; } = [];

    /// <summary>A concurrency token the application increments, marked with <c>IsConcurrencyToken()</c>.</summary>
    public int Version { get; set; }
}

/// <summary>A required dependent of <see cref="Account"/>; deleting the account deletes its entries.</summary>
public sealed class Entry
{
    public int Id { get; set; }

    public int AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public decimal Amount { get; set; }

    /// <summary>An instant, stored <c>timestamp with time zone</c>; its <c>Kind</c> is <c>Utc</c>.</summary>
    public DateTime At { get; set; }
}

/// <summary>A document with the row version and a nullable token, both from annotations, and two optional self-references.</summary>
public sealed class Document
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    /// <summary>The row version, PostgreSQL's <c>xmin</c>.</summary>
    [Timestamp]
    public uint Version { get; set; }

    [ConcurrencyCheck]
    public string? Tag { get; set; }

    public int? ReplacesId { get; set; }

    public Document? Replaces { get; set; }

    public int? SeeAlsoId { get; set; }

    public Document? SeeAlso { get; set; }
}

/// <summary>A type with a two-column key.</summary>
public sealed class Pair
{
    public int Left { get; set; }

    public int Right { get; set; }

    public string Label { get; set; } = "";
}

/// <summary>A keyless type mapped to the table <c>AuditLines</c>.</summary>
public sealed class AuditLine
{
    public string Text { get; set; } = "";

    public int Level { get; set; }
}

/// <summary>A keyless type over the view <c>AccountView</c>, which the oracle creates.</summary>
public sealed class AccountView
{
    public int Id { get; set; }

    public decimal Balance { get; set; }
}

/// <summary>A type whose optional foreign key is itself a concurrency token.</summary>
public sealed class Holder
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int? AccountId { get; set; }

    public Account? Account { get; set; }
}

/// <summary>Branches, accounts, entries, documents, pairs and holders, the keyless audit table and the account view.</summary>
public sealed class BankContext(DbContextOptions options) : DbContext(options)
{
    private const string OfflineConnection = "Host=localhost;Username=none;Database=none";

    public DbSet<Branch> Branches => Set<Branch>();

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<Entry> Entries => Set<Entry>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Pair> Pairs => Set<Pair>();

    public DbSet<AuditLine> AuditLines => Set<AuditLine>();

    public DbSet<AccountView> AccountViews => Set<AccountView>();

    public DbSet<Holder> Holders => Set<Holder>();

    /// <summary>A context over the model that never connects, for golden texts.</summary>
    public static BankContext Offline() => new(new DbContextOptionsBuilder<BankContext>().UsePostgres(OfflineConnection).Options);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Account>().HasOne(a => a.Branch).WithMany(b => b.Accounts).HasForeignKey(a => a.BranchId);
        modelBuilder.Entity<Account>().Property(a => a.Version).IsConcurrencyToken();
        modelBuilder.Entity<Account>().Property<string?>("Region");
        modelBuilder.Entity<Entry>().HasOne(e => e.Account).WithMany(a => a.Entries).HasForeignKey(e => e.AccountId);
        modelBuilder
            .Entity<Document>()
            .HasOne(d => d.Replaces)
            .WithMany()
            .HasForeignKey(d => d.ReplacesId)
            .OnDelete(DeleteBehavior.ClientSetNull);
        modelBuilder
            .Entity<Document>()
            .HasOne(d => d.SeeAlso)
            .WithMany()
            .HasForeignKey(d => d.SeeAlsoId)
            .OnDelete(DeleteBehavior.ClientSetNull);
        modelBuilder.Entity<Pair>().HasKey(nameof(Pair.Left), nameof(Pair.Right));
        modelBuilder.Entity<AuditLine>().HasNoKey().ToTable("AuditLines");
        modelBuilder.Entity<AccountView>().HasNoKey().ToView(nameof(AccountView));
        modelBuilder.Entity<Holder>().HasOne(h => h.Account).WithMany().HasForeignKey(h => h.AccountId);
        modelBuilder.Entity<Holder>().Property(h => h.AccountId).IsConcurrencyToken();
    }
}
