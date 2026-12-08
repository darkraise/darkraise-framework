using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Model;

public sealed class ManyToManyModelTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public sealed class Ctx;

    public sealed class HalfJoin
    {
        public int Id { get; set; }

        public int ArticleId { get; set; }
    }

    public sealed class Post
    {
        public int Id { get; set; }

        public ICollection<Tag> Tags { get; set; } = [];

        public ICollection<Tag> Pinned { get; set; } = [];
    }

    public sealed class Tag
    {
        public int Id { get; set; }

        public ICollection<Post> Posts { get; set; } = [];

        public ICollection<Post> PinnedBy { get; set; } = [];
    }

    [Fact]
    public void Implicit_join_entity()
    {
        RuntimeModel model = new Rel.BlogContext(Options<Rel.BlogContext>()).GetModel();
        RuntimeEntityType post = model.FindEntityType(typeof(Rel.Post))!;
        RuntimeEntityType tag = model.FindEntityType(typeof(Rel.Tag))!;

        RuntimeEntityType<JoinRow> join = Assert.IsType<RuntimeEntityType<JoinRow>>(model.FindEntityType("PostTag"));
        Assert.Null(model.FindEntityType(typeof(JoinRow)));
        Assert.Equal(("PostTag", "PostTag", "PostTag", (string?)null), (join.Name, join.DisplayName, join.Table, join.Schema));
        Assert.Equal(["PostsId", "TagsId"], join.Properties.Select(property => property.Name));
        Assert.All(
            join.Properties,
            property =>
            {
                Assert.Equal(
                    (ScalarKind.Int32, "integer", false, false),
                    (property.Kind, property.StoreType, property.IsNullable, property.IsShadow)
                );
                Assert.Equal(ValueGeneration.Never, property.Generated);
                Assert.IsType<JoinRowBinder>(join.Binders[property.Index]);
            }
        );
        RuntimeKey key = join.RequiredKey;
        Assert.Equal("PK_PostTag", key.Name);
        Assert.Equal([join.Properties[0], join.Properties[1]], key.Properties);
        RuntimeIndex index = Assert.Single(join.Indexes);
        Assert.Equal(("IX_PostTag_TagsId", false), (index.Name, index.IsUnique));
        Assert.Same(join.Properties[1], Assert.Single(index.Properties));

        Assert.Equal(2, join.ForeignKeys.Count);
        RuntimeForeignKey toPost = join.ForeignKeys[0];
        RuntimeForeignKey toTag = join.ForeignKeys[1];
        Assert.Equal(("FK_PostTag_Post_PostsId", true, false, DeleteBehavior.Cascade), Facets(toPost));
        Assert.Equal(("FK_PostTag_Tag_TagsId", true, false, DeleteBehavior.Cascade), Facets(toTag));
        Assert.Same(post, toPost.Principal);
        Assert.Same(tag, toTag.Principal);
        Assert.Same(join.Properties[0], Assert.Single(toPost.Properties));
        Assert.Same(join.Properties[1], Assert.Single(toTag.Properties));
        Assert.Contains(toPost, post.ReferencingForeignKeys);
        Assert.Contains(toTag, tag.ReferencingForeignKeys);

        Assert.Empty(post.Navigations);
        Assert.Null(post.FindNavigation("Tags"));
        RuntimeSkipNavigation tags = Assert.Single(post.SkipNavigations);
        RuntimeSkipNavigation posts = Assert.Single(tag.SkipNavigations);
        Assert.Equal(("Tags", "Posts"), (tags.Name, posts.Name));
        Assert.Same(post, tags.DeclaringType);
        Assert.Same(tag, tags.TargetType);
        Assert.Same(join, tags.JoinType);
        Assert.Same(toPost, tags.ForeignKey);
        Assert.Same(toTag, tags.InverseForeignKey);
        Assert.Same(toTag, posts.ForeignKey);
        Assert.Same(toPost, posts.InverseForeignKey);
        Assert.Same(posts, tags.Inverse);
        Assert.Same(tags, posts.Inverse);
        Assert.IsType<CollectionAccessor<Rel.Post, Rel.Tag, ICollection<Rel.Tag>>>(tags.Accessor);

        JoinRow row = join.Create();
        Assert.Equal([ScalarValue.From(0), ScalarValue.From(0)], join.Snapshot(row));
        Assert.Empty(row.Values);
        join.Binders[0].Set(row, ScalarValue.From(3));
        join.Binders[1].Set(row, ScalarValue.From(4));
        Assert.Equal([ScalarValue.From(3), ScalarValue.From(4)], row.Values);
        Assert.Equal(new CompositeKey([ScalarValue.From(3), ScalarValue.From(4)]), join.GetCompositeKey(row));
        Assert.Throws<ArgumentException>(() => join.Binders[0].Set(row, ScalarValue.From(3L)));
        Assert.Throws<InvalidOperationException>(() => join.Binders[0].Set(row, ScalarValue.Null(ScalarKind.Int32)));
    }

    [Fact]
    public void UsingEntity_name_renames()
    {
        ModelBuilder model = new();
        model.Entity<Rel.Post>().HasMany(p => p.Tags).WithMany(t => t.Posts).UsingEntity("PostTags");
        model.Entity<Rel.Tag>();

        RuntimeModel built = Build(model);

        Assert.Null(built.FindEntityType("PostTag"));
        RuntimeEntityType join = built.FindEntityType("PostTags")!;
        Assert.Equal(("PostTags", "PostTags", "PK_PostTags"), (join.Name, join.Table, join.RequiredKey.Name));
        Assert.Equal(
            ["FK_PostTags_Post_PostsId", "FK_PostTags_Tag_TagsId"],
            join.ForeignKeys.Select(foreignKey => foreignKey.ConstraintName)
        );
        Assert.Same(join, Assert.Single(built.FindEntityType(typeof(Rel.Post))!.SkipNavigations).JoinType);
    }

    [Fact]
    public void Explicit_join_entity()
    {
        RuntimeModel model = new Rel.TaggedContext(Options<Rel.TaggedContext>()).GetModel();
        RuntimeEntityType article = model.FindEntityType(typeof(Rel.Article))!;
        RuntimeEntityType label = model.FindEntityType(typeof(Rel.Label))!;
        RuntimeEntityType join = model.FindEntityType(typeof(Rel.ArticleLabel))!;

        Assert.DoesNotContain(model.EntityTypes, entity => entity.ClrType == typeof(JoinRow));
        Assert.Equal(["ArticleId", "LabelId", "AddedOn"], join.Properties.Select(property => property.Name));
        Assert.Equal(
            ["FK_ArticleLabel_Article_ArticleId", "FK_ArticleLabel_Label_LabelId"],
            join.ForeignKeys.Select(foreignKey => foreignKey.ConstraintName)
        );
        Assert.All(
            join.ForeignKeys,
            foreignKey => Assert.Equal((true, DeleteBehavior.Cascade), (foreignKey.IsRequired, foreignKey.DeleteBehavior))
        );
        Assert.Equal(["IX_ArticleLabel_LabelId"], join.Indexes.Select(index => index.Name));

        RuntimeSkipNavigation labels = Assert.Single(article.SkipNavigations);
        RuntimeSkipNavigation articles = Assert.Single(label.SkipNavigations);
        Assert.Empty(article.Navigations);
        Assert.Same(join, labels.JoinType);
        Assert.Same(join.ForeignKeys[0], labels.ForeignKey);
        Assert.Same(join.ForeignKeys[1], labels.InverseForeignKey);
        Assert.Same(article, labels.ForeignKey.Principal);
        Assert.Same(articles, labels.Inverse);
        Assert.Same(labels, articles.Inverse);

        ModelBuilder half = new();
        half.Entity<Rel.Article>().HasMany(a => a.Labels).WithMany(l => l.Articles).UsingEntity<HalfJoin>();
        half.Entity<Rel.Label>();
        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(half)).Message.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal(
            "- Ctx: HalfJoin: UsingEntity<HalfJoin>() joins Article and Label, but HalfJoin has 0 foreign keys to Label, and a join entity needs exactly one to each side. Fix: give HalfJoin one foreign key to Label: properties named Label and the key's property names, or HasOne<Label>() with HasForeignKey on it.",
            lines[1]
        );
    }

    [Fact]
    public void Two_implicit_relationships_between_one_pair()
    {
        ModelBuilder clash = new();
        clash.Entity<Post>().HasMany(p => p.Tags).WithMany(t => t.Posts);
        clash.Entity<Post>().HasMany(p => p.Pinned).WithMany(t => t.PinnedBy);
        clash.Entity<Tag>();
        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(clash)).Message.Split('\n');
        Assert.Equal(
            "- Ctx: Post.Pinned: the join entity PostTag of the many-to-many relationship with Tag maps the table PostTag, which PostTag also maps. Fix: UsingEntity(\"Name\") on one of the relationships, giving its join entity its own name and table.",
            Assert.Single(lines[1..])
        );

        ModelBuilder named = new();
        named.Entity<Post>().HasMany(p => p.Tags).WithMany(t => t.Posts);
        named.Entity<Post>().HasMany(p => p.Pinned).WithMany(t => t.PinnedBy).UsingEntity("PinnedTags");
        named.Entity<Tag>();
        RuntimeModel built = Build(named);

        string post = typeof(Post).FullName!;
        string tag = typeof(Tag).FullName!;
        Assert.Equal([post, tag, "PinnedTags", "PostTag"], built.EntityTypes.Select(entity => entity.Name));
        string dump = built.ToDebugString();
        Assert.Contains(
            $"  SkipNavigation Pinned {tag} join PinnedTags inverse PinnedBy\n  SkipNavigation Tags {tag} join PostTag inverse Posts\n",
            dump,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "Entity PinnedTags table PinnedTags\n"
                + "  Property PinnedById column PinnedById integer not null kind Int32\n"
                + "  Property PinnedId column PinnedId integer not null kind Int32\n"
                + "  Key PK_PinnedTags (PinnedById, PinnedId)\n"
                + "  Index IX_PinnedTags_PinnedId (PinnedId)\n"
                + $"  ForeignKey FK_PinnedTags_Post_PinnedById (PinnedById) principal {post} (Id) required delete Cascade origin many-to-many\n"
                + $"  ForeignKey FK_PinnedTags_Tag_PinnedId (PinnedId) principal {tag} (Id) required delete Cascade origin many-to-many\n"
                + "Entity PostTag table PostTag\n"
                + "  Property PostsId column PostsId integer not null kind Int32\n"
                + "  Property TagsId column TagsId integer not null kind Int32\n"
                + "  Key PK_PostTag (PostsId, TagsId)\n"
                + "  Index IX_PostTag_TagsId (TagsId)\n"
                + $"  ForeignKey FK_PostTag_Post_PostsId (PostsId) principal {post} (Id) required delete Cascade origin many-to-many\n"
                + $"  ForeignKey FK_PostTag_Tag_TagsId (TagsId) principal {tag} (Id) required delete Cascade origin many-to-many\n",
            dump,
            StringComparison.Ordinal
        );
    }

    private static (string, bool, bool, DeleteBehavior) Facets(RuntimeForeignKey foreignKey) =>
        (foreignKey.ConstraintName, foreignKey.IsRequired, foreignKey.IsUnique, foreignKey.DeleteBehavior);

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(Ctx), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(ConnectionString).Options;
}
