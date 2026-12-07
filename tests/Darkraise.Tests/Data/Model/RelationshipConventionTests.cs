using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Model;

public sealed class RelationshipConventionTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public sealed class Ctx;

    public sealed class Customer
    {
        public int Id { get; set; }
    }

    public sealed class Composite
    {
        public int A { get; set; }

        public int B { get; set; }
    }

    public sealed class NavKey
    {
        public int Id { get; set; }

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class UpperId
    {
        public int Id { get; set; }

        public int CustomerID { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class ByNavigation
    {
        public int Id { get; set; }

        public int BuyerId { get; set; }

        public Customer Buyer { get; set; } = null!;
    }

    public sealed class ByComposite
    {
        public int Id { get; set; }

        public int OwnerB { get; set; }

        public int OwnerA { get; set; }

        public Composite Owner { get; set; } = null!;
    }

    public sealed class ShadowOptional
    {
        public int Id { get; set; }

        public Customer? Customer { get; set; }
    }

    public sealed class ShadowRequired
    {
        public int Id { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class Owner
    {
        public int Id { get; set; }

        public ICollection<Pet> Pets { get; set; } = [];
    }

    public sealed class Pet
    {
        public int Id { get; set; }
    }

    public sealed class NullableKey
    {
        public int Id { get; set; }

        public int? CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class OnNavigation
    {
        public int Id { get; set; }

        public int Ref { get; set; }

        public int Other { get; set; }

        [ForeignKey(nameof(Ref))]
        public Customer Customer { get; set; } = null!;
    }

    public sealed class OnProperty
    {
        public int Id { get; set; }

        [ForeignKey(nameof(Customer))]
        public int Ref { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class Marked
    {
        public int Id { get; set; }

        [Required]
        public Customer? Customer { get; set; }
    }

    public sealed class Person
    {
        public int Id { get; set; }

        [InverseProperty(nameof(Doc.Author))]
        public ICollection<Doc> Written { get; set; } = [];

        public ICollection<Doc> Reviewed { get; set; } = [];
    }

    public sealed class Doc
    {
        public int Id { get; set; }

        public int AuthorId { get; set; }

        public Person Author { get; set; } = null!;

        public int ReviewerId { get; set; }

        public Person Reviewer { get; set; } = null!;
    }

    public sealed class Husband
    {
        public int Id { get; set; }

        public Wife? Wife { get; set; }
    }

    public sealed class Wife
    {
        public int Id { get; set; }

        public Husband? Husband { get; set; }
    }

    public sealed class Writer
    {
        public int Id { get; set; }

        public ICollection<Page> Written { get; set; } = [];

        public ICollection<Page> Reviewed { get; set; } = [];
    }

    public sealed class Page
    {
        public int Id { get; set; }

        public Writer Author { get; set; } = null!;

        public Writer Reviewer { get; set; } = null!;
    }

    public sealed class Coded
    {
        public int Id { get; set; }

        public string Code { get; set; } = "";

        public Customer Customer { get; set; } = null!;
    }

    public sealed class Misnamed
    {
        public int Id { get; set; }

        [ForeignKey("Nope")]
        public Customer Customer { get; set; } = null!;
    }

    public sealed class Viewed
    {
        public int Value { get; set; }

        public Customer? Customer { get; set; }
    }

    public sealed class Dual
    {
        public int Id { get; set; }

        public Customer? First { get; set; }

        public Customer? Second { get; set; }
    }

    public sealed class Groom
    {
        public int Id { get; set; }

        public int BrideId { get; set; }

        public Bride? Bride { get; set; }
    }

    public sealed class Bride
    {
        public int Id { get; set; }

        public int GroomId { get; set; }

        public Groom? Groom { get; set; }
    }

    public sealed class Captain
    {
        public int Id { get; set; }

        public Ship? Ship { get; set; }
    }

    public sealed class Ship
    {
        public int Id { get; set; }

        public int Ref { get; set; }

        [ForeignKey(nameof(Ref))]
        public Captain? Captain { get; set; }
    }

    public sealed class Hidden
    {
        public int Id { get; set; }

        [NotMapped]
        public Customer? Customer { get; set; }
    }

    public sealed class Reader
    {
        public int Id { get; set; }

        [InverseProperty("Nope")]
        public Customer? Customer { get; set; }
    }

    public sealed class Plain
    {
        public int Value { get; set; }
    }

    public sealed class Viewer
    {
        public int Id { get; set; }

        public Plain? Plain { get; set; }
    }

    public sealed class Badge
    {
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class Stamp
    {
        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;
    }

    public sealed class Taken
    {
        public int Id { get; set; }

        [NotMapped]
        public string CustomerId { get; set; } = "";

        public Customer? Customer { get; set; }
    }

    [Fact]
    public void One_to_many_by_convention()
    {
        RuntimeModel model = new Rel.ShopContext(Options<Rel.ShopContext>()).GetModel();

        RuntimeEntityType order = model.FindEntityType(typeof(Rel.Order))!;
        RuntimeForeignKey key = Assert.Single(order.ForeignKeys);
        Assert.Same(model.FindEntityType(typeof(Rel.Customer)), key.Principal);
        Assert.Equal(["CustomerId"], key.Properties.Select(property => property.Name));
        Assert.True(key.IsRequired);
        Assert.False(key.IsUnique);
        Assert.Equal(DeleteBehavior.Cascade, key.DeleteBehavior);
        Assert.Equal("FK_Order_Customer_CustomerId", key.ConstraintName);
        RuntimeIndex index = Assert.Single(order.Indexes);
        Assert.Equal("IX_Order_CustomerId", index.Name);
        Assert.False(index.IsUnique);
        Assert.Same(order.FindNavigation("Customer"), key.DependentToPrincipal);
        Assert.Same(key.Principal.FindNavigation("Orders"), key.PrincipalToDependent);
        Assert.Same(key.PrincipalToDependent, key.DependentToPrincipal!.Inverse);
        Assert.Same(key, key.PrincipalToDependent!.ForeignKey);
        Assert.Contains(key, key.Principal.ReferencingForeignKeys);
    }

    [Theory]
    [InlineData("nav-key", "CustomerId; not null; required; Cascade; clr")]
    [InlineData("upper-id", "CustomerID; not null; required; Cascade; clr")]
    [InlineData("by-navigation", "BuyerId; not null; required; Cascade; clr")]
    [InlineData("composite", "OwnerA,OwnerB; not null; required; Cascade; clr")]
    [InlineData("shadow-optional", "CustomerId; null; optional; ClientSetNull; shadow")]
    [InlineData("shadow-required", "CustomerId; not null; required; Cascade; shadow")]
    [InlineData("lone-collection", "OwnerId; null; optional; ClientSetNull; shadow")]
    [InlineData("nullable-key", "CustomerId; null; optional; ClientSetNull; clr")]
    [InlineData("nullable-key-required", "CustomerId; not null; required; Cascade; clr")]
    public void Foreign_key_name_forms(string form, string expected)
    {
        ModelBuilder model = new();
        model.Entity<Customer>();
        Type dependent = form switch
        {
            "nav-key" => Add<NavKey>(model),
            "upper-id" => Add<UpperId>(model),
            "by-navigation" => Add<ByNavigation>(model),
            "composite" => Composite(model),
            "shadow-optional" => Add<ShadowOptional>(model),
            "shadow-required" => Add<ShadowRequired>(model),
            "lone-collection" => LoneCollection(model),
            "nullable-key" => Add<NullableKey>(model),
            _ => NullableKeyRequired(model),
        };

        RuntimeForeignKey key = Assert.Single(Build(model).FindEntityType(dependent)!.ForeignKeys);

        Assert.Equal(expected, Describe(key));
        Assert.Equal("convention", key.Origin);

        static Type Composite(ModelBuilder model)
        {
            model.Entity<Composite>().HasKey(c => new { c.A, c.B });
            return Add<ByComposite>(model);
        }

        static Type LoneCollection(ModelBuilder model)
        {
            model.Entity<Owner>();
            return Add<Pet>(model);
        }

        static Type NullableKeyRequired(ModelBuilder model)
        {
            model.Entity<NullableKey>().HasOne(n => n.Customer).WithMany().IsRequired();
            return typeof(NullableKey);
        }
    }

    [Theory]
    [InlineData("foreign-key-on-navigation", "Ref; not null; required; Cascade; clr; [ForeignKey]")]
    [InlineData("foreign-key-on-property", "Ref; not null; required; Cascade; clr; [ForeignKey]")]
    [InlineData("required", "CustomerId; not null; required; Cascade; shadow; convention")]
    [InlineData("fluent-foreign-key", "Other; not null; required; Restrict; clr; HasForeignKey; FK_x")]
    [InlineData("fluent-optional", "CustomerId; null; optional; ClientSetNull; shadow; convention")]
    public void Annotations_and_fluent_precedence(string name, string expected)
    {
        ModelBuilder model = new();
        model.Entity<Customer>();
        Type dependent = name switch
        {
            "foreign-key-on-navigation" => Add<OnNavigation>(model),
            "foreign-key-on-property" => Add<OnProperty>(model),
            "required" => Add<Marked>(model),
            "fluent-foreign-key" => FluentForeignKey(model),
            _ => FluentOptional(model),
        };

        RuntimeForeignKey key = Assert.Single(Build(model).FindEntityType(dependent)!.ForeignKeys);

        string description = Describe(key) + "; " + key.Origin;
        if (name == "fluent-foreign-key")
            description += "; " + key.ConstraintName;
        Assert.Equal(expected, description);

        static Type FluentForeignKey(ModelBuilder model)
        {
            model
                .Entity<OnNavigation>()
                .HasOne(o => o.Customer)
                .WithMany()
                .HasForeignKey(o => o.Other)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_x");
            return typeof(OnNavigation);
        }

        static Type FluentOptional(ModelBuilder model)
        {
            model.Entity<Marked>().HasOne(m => m.Customer).WithMany().IsRequired(false);
            return typeof(Marked);
        }
    }

    [Fact]
    public void Inverse_property_pairs_what_the_convention_cannot()
    {
        ModelBuilder model = new();
        model.Entity<Person>();
        model.Entity<Doc>();

        RuntimeEntityType doc = Build(model).FindEntityType(typeof(Doc))!;

        Assert.Equal(
            ["Author/Written FK_Doc_Person_AuthorId", "Reviewer/Reviewed FK_Doc_Person_ReviewerId"],
            doc.ForeignKeys.Select(key =>
                $"{key.DependentToPrincipal!.Name}/{key.PrincipalToDependent!.Name} {key.ConstraintName}"
            )
        );
    }

    [Fact]
    public void One_to_one()
    {
        RuntimeModel model = new Rel.ShopContext(Options<Rel.ShopContext>()).GetModel();

        RuntimeEntityType profile = model.FindEntityType(typeof(Rel.Profile))!;
        RuntimeForeignKey key = Assert.Single(profile.ForeignKeys);
        Assert.True(key.IsUnique);
        Assert.Equal(["CustomerId"], key.Properties.Select(property => property.Name));
        Assert.Same(profile.RequiredKey.Properties[0], key.Properties[0]);
        Assert.Equal(ValueGeneration.Never, key.Properties[0].Generated);
        Assert.Empty(profile.Indexes);

        RuntimeEntityType passport = model.FindEntityType(typeof(Rel.Passport))!;
        Assert.True(Assert.Single(passport.ForeignKeys).IsUnique);
        RuntimeIndex index = Assert.Single(passport.Indexes);
        Assert.Equal("IX_Passport_CustomerId", index.Name);
        Assert.True(index.IsUnique);
        Assert.Equal(ValueGeneration.OnAdd, passport.RequiredKey.Properties[0].Generated);

        RuntimeEntityType manifest = model.FindEntityType(typeof(Rel.Manifest))!;
        Assert.Equal(ValueGeneration.Never, manifest.RequiredKey.Properties[0].Generated);
    }

    [Fact]
    public void One_to_one_dependent_named_by_foreign_key_attribute()
    {
        ModelBuilder model = new();
        model.Entity<Captain>();
        model.Entity<Ship>();

        RuntimeModel built = Build(model);

        Assert.Empty(built.FindEntityType(typeof(Captain))!.ForeignKeys);
        RuntimeForeignKey key = Assert.Single(built.FindEntityType(typeof(Ship))!.ForeignKeys);
        Assert.Equal("Ref; not null; required; Cascade; clr; [ForeignKey]", Describe(key) + "; " + key.Origin);
        Assert.True(key.IsUnique);
    }

    [Fact]
    public void Foreign_key_index_suppression()
    {
        ModelBuilder declared = new();
        declared.Entity<Customer>();
        declared.Entity<NavKey>().HasIndex(n => n.CustomerId).IsUnique();
        Assert.Equal(
            ["IX_NavKey_CustomerId unique"],
            Build(declared)
                .FindEntityType(typeof(NavKey))!
                .Indexes.Select(index => $"{index.Name} {(index.IsUnique ? "unique" : "plain")}")
        );

        ModelBuilder leading = new();
        leading.Entity<Customer>();
        leading.Entity<NavKey>().HasIndex(nameof(NavKey.CustomerId), nameof(NavKey.Id));
        Assert.Equal(
            ["IX_NavKey_CustomerId_Id"],
            Build(leading).FindEntityType(typeof(NavKey))!.Indexes.Select(index => index.Name)
        );

        RuntimeModel shop = new Rel.ShopContext(Options<Rel.ShopContext>()).GetModel();
        RuntimeEntityType line = shop.FindEntityType(typeof(Rel.Line))!;
        Assert.Equal(["OrderId"], Assert.Single(line.ForeignKeys).Properties.Select(property => property.Name));
        Assert.Empty(line.Indexes);
    }

    [Theory]
    [InlineData("convention", "Never")]
    [InlineData("annotation", "OnAdd")]
    [InlineData("fluent", "OnAdd")]
    public void Key_foreign_key_generation(string source, string expected)
    {
        ModelBuilder model = new();
        model.Entity<Customer>();
        Type dependent;
        switch (source)
        {
            case "convention":
                model.Entity<Stamp>().HasKey(s => s.CustomerId);
                dependent = typeof(Stamp);
                break;
            case "annotation":
                model.Entity<Badge>().HasKey(b => b.CustomerId);
                dependent = typeof(Badge);
                break;
            default:
                model.Entity<Stamp>().HasKey(s => s.CustomerId);
                model.Entity<Stamp>().Property(s => s.CustomerId).ValueGeneratedOnAdd();
                dependent = typeof(Stamp);
                break;
        }

        RuntimeEntityType type = Build(model).FindEntityType(dependent)!;

        Assert.Same(type.RequiredKey.Properties[0], Assert.Single(Assert.Single(type.ForeignKeys).Properties));
        Assert.Equal(expected, type.RequiredKey.Properties[0].Generated.ToString());
    }

    [Fact]
    public void Relationship_names()
    {
        ModelBuilder taken = new();
        taken.Entity<Customer>();
        taken.Entity<Taken>().HasOne(t => t.Customer).WithMany();
        RuntimeForeignKey shadow = Assert.Single(Build(taken).FindEntityType(typeof(Taken))!.ForeignKeys);
        Assert.Equal("CustomerId1; null; optional; ClientSetNull; shadow", Describe(shadow));

        ModelBuilder longNames = new();
        longNames.Entity<Customer>().ToTable(new string('p', 30));
        longNames.Entity<NavKey>().ToTable(new string('d', 55));
        RuntimeEntityType dependent = Build(longNames).FindEntityType(typeof(NavKey))!;
        string constraint = Assert.Single(dependent.ForeignKeys).ConstraintName;
        string index = Assert.Single(dependent.Indexes).Name;
        Assert.Equal(63, constraint.Length);
        Assert.Equal(63, index.Length);
        Assert.Matches($"^FK_{new string('d', 51)}_[0-9a-f]{{8}}$", constraint);
        Assert.Matches($"^IX_{new string('d', 51)}_[0-9a-f]{{8}}$", index);
        Assert.NotEqual(constraint[^8..], index[^8..]);
    }

    public interface ICase
    {
        string Expected { get; }

        void Configure(ModelBuilder model);
    }

    public sealed class Failing<TCase>(DbContextOptions options) : DbContext(options)
        where TCase : ICase, new()
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => new TCase().Configure(modelBuilder);
    }

    public sealed class AmbiguousCase : ICase
    {
        public string Expected =>
            "Page: the navigations Author, Reviewer to Writer cannot be paired with their inverses. Fix: [InverseProperty] or HasOne/HasMany, naming which navigations pair.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Writer>();
            model.Entity<Page>();
        }
    }

    public sealed class OneToOneCase : ICase
    {
        public string Expected =>
            "Husband.Wife: the one-to-one relationship with Wife has no side that is clearly the dependent. Fix: HasForeignKey<TDependent> naming the dependent side, or [ForeignKey] on it.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Husband>();
            model.Entity<Wife>();
        }
    }

    public sealed class MismatchCase : ICase
    {
        public string Expected =>
            "Coded.Customer: the foreign key (Code) does not match the key (Id) of Customer. Fix: name one foreign-key property per key property, each of the key property's type or its nullable form.";

        public void Configure(ModelBuilder model) =>
            model.Entity<Coded>().HasOne(c => c.Customer).WithMany().HasForeignKey(c => c.Code);
    }

    public sealed class MisnamedCase : ICase
    {
        public string Expected =>
            "Misnamed: [ForeignKey] names Nope, which is not a mapped property of Misnamed. Fix: name a mapped property, or a name the type has no property of for a shadow foreign key.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Customer>();
            model.Entity<Misnamed>();
        }
    }

    public sealed class SetNullCase : ICase
    {
        public string Expected =>
            "NavKey.Customer: OnDelete(SetNull) is set on the required relationship to Customer. Fix: make the relationship optional, or choose another delete behaviour.";

        public void Configure(ModelBuilder model) =>
            model.Entity<NavKey>().HasOne(n => n.Customer).WithMany().OnDelete(DeleteBehavior.SetNull);
    }

    public sealed class OptionalValueKeyCase : ICase
    {
        public string Expected =>
            "NavKey.Customer: IsRequired(false) is set on the relationship to Customer, but the foreign key CustomerId of type Int32 cannot hold null. Fix: remove IsRequired(false), or make the foreign-key property's type nullable.";

        public void Configure(ModelBuilder model) => model.Entity<NavKey>().HasOne(n => n.Customer).WithMany().IsRequired(false);
    }

    public sealed class KeylessCase : ICase
    {
        public string Expected =>
            "Viewed.Customer: the entity type is keyless, so it cannot have a navigation. Fix: mark the navigation [NotMapped], or give both entity types a key.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Customer>();
            model.Entity<Viewed>().HasNoKey();
        }
    }

    public sealed class SharedShadowCase : ICase
    {
        public string Expected =>
            "Dual: two relationships name the shadow foreign key Ref. Fix: give each relationship its own foreign-key name.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Dual>().HasOne(d => d.First).WithMany().HasForeignKey("Ref");
            model.Entity<Dual>().HasOne(d => d.Second).WithMany().HasForeignKey("Ref");
        }
    }

    public sealed class BothSidesCase : ICase
    {
        public string Expected =>
            "Bride.Groom: the one-to-one relationship with Groom has no side that is clearly the dependent. Fix: HasForeignKey<TDependent> naming the dependent side, or [ForeignKey] on it.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Groom>();
            model.Entity<Bride>();
        }
    }

    public sealed class NotNavigationCase : ICase
    {
        public string Expected =>
            "Hidden.Customer: HasOne names Customer, which is not a navigation of Hidden. Fix: name a navigation: a public property of an entity type of the model, or a supported collection of one.";

        public void Configure(ModelBuilder model) => model.Entity<Hidden>().HasOne(h => h.Customer).WithMany();
    }

    public sealed class InverseMisnamedCase : ICase
    {
        public string Expected =>
            "Customer.Nope: [InverseProperty] names Nope, which is not a navigation of Customer. Fix: name a navigation: a public property of an entity type of the model, or a supported collection of one.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Customer>();
            model.Entity<Reader>();
        }
    }

    public sealed class KeylessTargetCase : ICase
    {
        public string Expected =>
            "Viewer.Plain: the navigation leads to the keyless entity type Plain. Fix: mark the navigation [NotMapped], or give both entity types a key.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Plain>().HasNoKey();
            model.Entity<Viewer>();
        }
    }

    public sealed class KeylessEndCase : ICase
    {
        public string Expected =>
            "Plain: the relationship with Customer has a keyless end. Fix: give both entity types a key, or remove the relationship.";

        public void Configure(ModelBuilder model)
        {
            model.Entity<Plain>().HasNoKey();
            model.Entity<Plain>().HasOne<Customer>().WithMany();
        }
    }

    [Theory]
    [InlineData("ambiguous")]
    [InlineData("one-to-one")]
    [InlineData("mismatch")]
    [InlineData("misnamed")]
    [InlineData("set-null")]
    [InlineData("optional-value-key")]
    [InlineData("keyless")]
    [InlineData("shared-shadow")]
    [InlineData("both-sides")]
    [InlineData("not-navigation")]
    [InlineData("inverse-misnamed")]
    [InlineData("keyless-target")]
    [InlineData("keyless-end")]
    public void Model_failures(string name)
    {
        switch (name)
        {
            case "ambiguous":
                Fails<AmbiguousCase>();
                break;
            case "one-to-one":
                Fails<OneToOneCase>();
                break;
            case "mismatch":
                Fails<MismatchCase>();
                break;
            case "misnamed":
                Fails<MisnamedCase>();
                break;
            case "set-null":
                Fails<SetNullCase>();
                break;
            case "optional-value-key":
                Fails<OptionalValueKeyCase>();
                break;
            case "keyless":
                Fails<KeylessCase>();
                break;
            case "shared-shadow":
                Fails<SharedShadowCase>();
                break;
            case "both-sides":
                Fails<BothSidesCase>();
                break;
            case "not-navigation":
                Fails<NotNavigationCase>();
                break;
            case "inverse-misnamed":
                Fails<InverseMisnamedCase>();
                break;
            case "keyless-target":
                Fails<KeylessTargetCase>();
                break;
            default:
                Fails<KeylessEndCase>();
                break;
        }
    }

    [Fact]
    public void Dump_prints_relationships()
    {
        string dump = new Rel.ShopContext(Options<Rel.ShopContext>()).GetModel().ToDebugString();
        string customer = typeof(Rel.Customer).FullName!;

        Assert.Contains(
            $"  ForeignKey FK_Order_Customer_CustomerId (CustomerId) principal {customer} (Id) required delete Cascade origin convention\n"
                + $"  Navigation Customer reference {customer} inverse Orders foreign key FK_Order_Customer_CustomerId\n"
                + $"  Navigation Lines collection {typeof(Rel.Line).FullName} inverse Order foreign key FK_Line_Order_OrderId\n",
            dump,
            StringComparison.Ordinal
        );
        Assert.Contains(
            $"  ForeignKey FK_Note_Customer_CustomerId (CustomerId shadow) principal {customer} (Id) optional delete ClientSetNull origin convention\n"
                + $"  Navigation Customer reference {customer} inverse - foreign key FK_Note_Customer_CustomerId\n",
            dump,
            StringComparison.Ordinal
        );
        Assert.Contains(
            $"  ForeignKey FK_Profile_Customer_CustomerId (CustomerId) principal {customer} (Id) unique required delete Cascade origin convention\n",
            dump,
            StringComparison.Ordinal
        );
    }

    private static void Fails<TCase>()
        where TCase : ICase, new()
    {
        string first = Assert
            .Throws<InvalidOperationException>(() => new Failing<TCase>(Options<Failing<TCase>>()).GetModel())
            .Message;
        string[] lines = first.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("- Failing`1: " + new TCase().Expected, lines[1]);

        string second = Assert
            .Throws<InvalidOperationException>(() => new Failing<TCase>(Options<Failing<TCase>>()).GetModel())
            .Message;
        Assert.Equal(first, second);
    }

    private static Type Add<TEntity>(ModelBuilder model)
        where TEntity : class
    {
        model.Entity<TEntity>();
        return typeof(TEntity);
    }

    private static string Describe(RuntimeForeignKey key) =>
        $"{string.Join(",", key.Properties.Select(property => property.Name))}; "
        + $"{(key.Properties.All(property => property.IsNullable) ? "null" : "not null")}; "
        + $"{(key.IsRequired ? "required" : "optional")}; {key.DeleteBehavior}; "
        + (key.Properties.All(property => property.IsShadow) ? "shadow" : "clr");

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(Ctx), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(ConnectionString).Options;
}
