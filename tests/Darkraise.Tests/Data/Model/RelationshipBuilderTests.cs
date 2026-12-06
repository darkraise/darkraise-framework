using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Testing.Model.Relationships;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class RelationshipBuilderTests
{
    [Theory]
    [InlineData(
        "reference-collection",
        "Order.Customer one; inverse Customer.Orders many; fk CustomerId; dependent -; required True; delete Restrict; constraint FK_x; join -"
    )]
    [InlineData(
        "collection-reference",
        "Customer.Orders many; inverse Order.- one; fk -; dependent -; required -; delete -; constraint -; join -"
    )]
    [InlineData(
        "reference-reference",
        "Customer.Profile one; inverse Profile.Customer one; fk CustomerId; dependent Profile; required -; delete -; constraint -; join -"
    )]
    [InlineData(
        "collection-collection",
        "Post.Tags many; inverse Tag.Posts many; fk -; dependent -; required -; delete -; constraint -; join PostTags"
    )]
    [InlineData(
        "explicit-join",
        "Article.Labels many; inverse Label.Articles many; fk -; dependent -; required -; delete -; constraint -; join ArticleLabel"
    )]
    public void Fluent_calls_record_configuration(string chain, string expected)
    {
        EntityConfiguration configuration = chain switch
        {
            "reference-collection" => Configure<Order>(order =>
            {
                ReferenceCollectionBuilder<Customer, Order> builder = order.HasOne(o => o.Customer).WithMany(c => c.Orders);
                Assert.Same(builder, builder.HasForeignKey(o => o.CustomerId));
                Assert.Same(builder, builder.IsRequired());
                Assert.Same(builder, builder.OnDelete(DeleteBehavior.Restrict));
                Assert.Same(builder, builder.HasConstraintName("FK_x"));
            }),
            "collection-reference" => Configure<Customer>(customer => customer.HasMany(c => c.Orders).WithOne()),
            "reference-reference" => Configure<Customer>(customer =>
            {
                ReferenceReferenceBuilder<Customer, Profile> builder = customer.HasOne(c => c.Profile).WithOne(p => p.Customer);
                Assert.Same(builder, builder.HasForeignKey<Profile>("CustomerId"));
            }),
            "collection-collection" => Configure<Post>(post =>
            {
                CollectionCollectionBuilder<Post, Tag> builder = post.HasMany(p => p.Tags).WithMany(t => t.Posts);
                Assert.Same(builder, builder.UsingEntity("PostTags"));
            }),
            _ => Configure<Article>(article =>
                article.HasMany(a => a.Labels).WithMany(l => l.Articles).UsingEntity<ArticleLabel>()
            ),
        };

        Assert.Equal(expected, Describe(Assert.Single(configuration.Relationships)));
    }

    [Fact]
    public void Repeated_chains_over_one_navigation_configure_one_relationship()
    {
        EntityConfiguration configuration = Configure<Order>(order =>
        {
            order.HasOne(o => o.Customer).WithMany(c => c.Orders).OnDelete(DeleteBehavior.Cascade);
            order.HasOne(o => o.Customer).WithMany(c => c.Orders).IsRequired(false);
        });

        RelationshipConfiguration relationship = Assert.Single(configuration.Relationships);
        Assert.Equal(DeleteBehavior.Cascade, relationship.DeleteBehavior);
        Assert.False(relationship.Required);
    }

    [Fact]
    public void One_to_one_dependent_is_one_of_the_two_sides()
    {
        ReferenceReferenceBuilder<Customer, Passport> builder = new EntityTypeBuilder<Customer>(
            new EntityConfiguration<Customer>()
        )
            .HasOne(c => c.Passport)
            .WithOne(p => p.Customer);

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            builder.HasForeignKey<Order>("CustomerId")
        );

        Assert.Equal("The dependent Order is neither Customer nor Passport, the two sides of the relationship.", failure.Message);
    }

    [Fact]
    public void Named_types_join_the_model_list()
    {
        ModelBuilder model = new();
        model.Entity<Order>().HasOne<Customer>();
        model.Entity<Article>().HasMany(a => a.Labels).WithMany(l => l.Articles).UsingEntity<ArticleLabel>();
        model.Entity<Post>().HasMany<Tag>();

        Assert.Equal(
            [typeof(Order), typeof(Customer), typeof(Article), typeof(Label), typeof(ArticleLabel), typeof(Post), typeof(Tag)],
            model.EntityTypes
        );
    }

    [Fact]
    public void Property_by_name_records_a_property()
    {
        EntityConfiguration<Note> configuration = new();
        EntityTypeBuilder<Note> note = new(configuration);

        PropertyBuilder<int?> property = note.Property<int?>("CustomerId");

        Assert.Same(property, property.HasColumnName("cust"));
        PropertyConfiguration recorded = Assert.Single(configuration.Properties);
        Assert.Equal("CustomerId", recorded.Name);
        Assert.Equal("cust", recorded.Column);
        Assert.Equal(typeof(int?), recorded.DeclaredType);
        Assert.Null(typeof(Note).GetProperty("CustomerId"));
    }

    [Fact]
    public void Public_types_are_experimental()
    {
        Type[] types =
        [
            typeof(DeleteBehavior),
            typeof(ReferenceNavigationBuilder<,>),
            typeof(CollectionNavigationBuilder<,>),
            typeof(ReferenceCollectionBuilder<,>),
            typeof(ReferenceReferenceBuilder<,>),
            typeof(CollectionCollectionBuilder<,>),
        ];
        foreach (Type type in types)
        {
            Assert.True(type.IsPublic, type.Name);
            Assert.Equal("DRDATA001", type.GetCustomAttribute<ExperimentalAttribute>()?.DiagnosticId);
        }

        Assert.Equal(
            ["ClientSetNull", "Restrict", "SetNull", "Cascade", "ClientCascade", "NoAction", "ClientNoAction"],
            Enum.GetNames<DeleteBehavior>()
        );
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], Enum.GetValues<DeleteBehavior>().Select(value => (int)value));
    }

    private static EntityConfiguration<TEntity> Configure<TEntity>(Action<EntityTypeBuilder<TEntity>> configure)
        where TEntity : class
    {
        EntityConfiguration<TEntity> configuration = new();
        configure(new EntityTypeBuilder<TEntity>(configuration));
        return configuration;
    }

    private static string Describe(RelationshipConfiguration relationship) =>
        $"{relationship.DeclaringType.Name}.{relationship.NavigationName ?? "-"} {(relationship.IsCollection ? "many" : "one")}; "
        + $"inverse {relationship.InverseType.Name}.{relationship.InverseName ?? "-"} {Many(relationship.Many)}; "
        + $"fk {(relationship.ForeignKeyNames is { } names ? string.Join(",", names) : "-")}; "
        + $"dependent {relationship.DependentType?.Name ?? "-"}; "
        + $"required {relationship.Required?.ToString() ?? "-"}; "
        + $"delete {relationship.DeleteBehavior?.ToString() ?? "-"}; "
        + $"constraint {relationship.ConstraintName ?? "-"}; "
        + $"join {relationship.JoinEntityName ?? relationship.JoinEntityType?.Name ?? "-"}";

    private static string Many(bool? many) =>
        many switch
        {
            true => "many",
            false => "one",
            null => "-",
        };
}
