namespace Darkraise.Data.Testing.Model.Relationships;

// The relationship model of the behaviour rows and unit tests. Its own namespace, because Darkraise.Data.Testing.Model
// and Behaviour.Postgres already declare a Note and a Tag: rows name these types as Rel.<Type>.

/// <summary>The principal of most relationships: orders, a profile, a passport, notes and items.</summary>
public sealed class Customer
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public ICollection<Order> Orders { get; set; } = new List<Order>();

    public Profile? Profile { get; set; }

    public Passport? Passport { get; set; }
}

/// <summary>A required dependent of <see cref="Customer"/>, and the principal of its lines.</summary>
public sealed class Order
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    public decimal Total { get; set; }

    public DateTimeOffset PlacedOn { get; set; }

    public List<Line> Lines { get; set; } = [];
}

/// <summary>An identifying dependent: its key is <c>OrderId, LineNo</c>.</summary>
public sealed class Line
{
    public int OrderId { get; set; }

    public int LineNo { get; set; }

    public Order Order { get; set; } = null!;

    public string Item { get; set; } = "";
}

/// <summary>A one-to-one dependent whose key is its foreign key.</summary>
public sealed class Profile
{
    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    public string Bio { get; set; } = "";
}

/// <summary>A one-to-one dependent with its own key and a unique foreign key.</summary>
public sealed class Passport
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    public string Number { get; set; } = "";
}

/// <summary>An optional dependent over a shadow foreign key <c>CustomerId</c>.</summary>
public sealed class Note
{
    public int Id { get; set; }

    public Customer? Customer { get; set; }
}

/// <summary>A dependent with a generated timestamp, and the principal of badges.</summary>
public sealed class Item
{
    public Guid Id { get; set; }

    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    public DateTimeOffset Stamp { get; set; }
}

/// <summary>A dependent of <see cref="Item"/> over a <see cref="Guid"/> foreign key.</summary>
public sealed class Badge
{
    public int Id { get; set; }

    public Guid ItemId { get; set; }

    public Item Item { get; set; } = null!;
}

/// <summary>A principal with a <see cref="Guid"/> key.</summary>
public sealed class Shipment
{
    public Guid Id { get; set; }

    public ICollection<Parcel> Parcels { get; set; } = new List<Parcel>();

    public Manifest? Manifest { get; set; }
}

/// <summary>An identifying dependent over a <see cref="Guid"/>: its key is <c>ShipmentId, ParcelNo</c>.</summary>
public sealed class Parcel
{
    public Guid ShipmentId { get; set; }

    public int ParcelNo { get; set; }

    public Shipment Shipment { get; set; } = null!;
}

/// <summary>A one-to-one dependent whose <see cref="Guid"/> key is its foreign key.</summary>
public sealed class Manifest
{
    public Guid ShipmentId { get; set; }

    public Shipment Shipment { get; set; } = null!;

    public string Text { get; set; } = "";
}

/// <summary>One side of an implicit many-to-many relationship.</summary>
public sealed class Post
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public ICollection<Tag> Tags { get; set; } = new List<Tag>();
}

/// <summary>The other side of <see cref="Post.Tags"/>.</summary>
public sealed class Tag
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public ICollection<Post> Posts { get; set; } = new List<Post>();
}

/// <summary>A self-referencing tree.</summary>
public sealed class Folder
{
    public int Id { get; set; }

    public int? ParentId { get; set; }

    public Folder? Parent { get; set; }

    public ICollection<Folder> Children { get; set; } = new List<Folder>();
}

/// <summary>One side of a many-to-many relationship through <see cref="ArticleLabel"/>.</summary>
public sealed class Article
{
    public int Id { get; set; }

    public ICollection<Label> Labels { get; set; } = new List<Label>();
}

/// <summary>The other side of <see cref="Article.Labels"/>.</summary>
public sealed class Label
{
    public int Id { get; set; }

    public ICollection<Article> Articles { get; set; } = new List<Article>();
}

/// <summary>The explicit join entity of <see cref="Article"/> and <see cref="Label"/>.</summary>
public sealed class ArticleLabel
{
    public int ArticleId { get; set; }

    public int LabelId { get; set; }

    public DateTimeOffset AddedOn { get; set; }
}

/// <summary>The shop: one-to-many, identifying, one-to-one (key as foreign key, and own key), shadow and Guid keys.</summary>
public sealed class ShopContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder, Options);

    /// <summary>The shop's types and keys, for a context that changes one of its relationships.</summary>
    public static void Configure(ModelBuilder modelBuilder, DbContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Customer>();
        modelBuilder.Entity<Order>();
        modelBuilder.Entity<Line>().HasKey(nameof(Line.OrderId), nameof(Line.LineNo));
        modelBuilder.Entity<Profile>().HasKey(p => p.CustomerId);
        modelBuilder.Entity<Passport>();
        modelBuilder.Entity<Note>();
        modelBuilder
            .Entity<Item>()
            .Property(i => i.Stamp)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql(options.By("now()", "now()", "SYSUTCDATETIME()"));
        modelBuilder.Entity<Badge>();
        modelBuilder.Entity<Shipment>();
        modelBuilder.Entity<Parcel>().HasKey(nameof(Parcel.ShipmentId), nameof(Parcel.ParcelNo));
        modelBuilder.Entity<Manifest>().HasKey(m => m.ShipmentId);
    }
}

/// <summary>Posts and tags: an implicit many-to-many.</summary>
public sealed class BlogContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Post>();
        modelBuilder.Entity<Tag>();
    }
}

/// <summary>Articles and labels: a many-to-many through the explicit join entity <see cref="ArticleLabel"/>.</summary>
public sealed class TaggedContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Article>().HasMany(a => a.Labels).WithMany(l => l.Articles).UsingEntity<ArticleLabel>();
        modelBuilder.Entity<Label>();
        modelBuilder.Entity<ArticleLabel>().HasKey(nameof(ArticleLabel.ArticleId), nameof(ArticleLabel.LabelId));
    }
}

/// <summary>Folders: a self-referencing tree.</summary>
public sealed class TreeContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>();
}
