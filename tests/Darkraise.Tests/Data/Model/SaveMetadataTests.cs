using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Model;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class SaveMetadataTests
{
    public sealed class SaveContext;

    public enum Shade : byte
    {
        Light = 1,
        Dark = 2,
    }

    public sealed class SaveForms
    {
        public int Id { get; set; }

        public int Count { get; set; }

        public int? Maybe { get; set; }

        public string? Name { get; set; }

        public byte[]? Data { get; set; }

        public Shade Tone { get; set; }

        public Shade ToneText { get; set; }

        public Shade? NTone { get; set; }

        public Shade? NToneText { get; set; }
    }

    public sealed class ShadeKeyed
    {
        public Shade Id { get; set; }
    }

    public sealed class GuidKeyed
    {
        public Guid Id { get; set; }
    }

    [Fact]
    public void Set_writes_each_binder_form()
    {
        RuntimeEntityType<SaveForms> type = Type<SaveForms>();
        var source = new SaveForms
        {
            Count = 7,
            Maybe = 9,
            Name = "n",
            Data = [1, 2],
            Tone = Shade.Dark,
            ToneText = Shade.Dark,
            NTone = Shade.Light,
            NToneText = Shade.Dark,
        };
        var target = new SaveForms { Maybe = 1, Name = "x" };

        foreach (ColumnBinder<SaveForms> binder in type.Binders)
            binder.Set(target, binder.Snapshot(source));

        Assert.Equal(7, target.Count);
        Assert.Equal(9, target.Maybe);
        Assert.Equal("n", target.Name);
        Assert.Equal([1, 2], target.Data);
        Assert.Equal(Shade.Dark, target.Tone);
        Assert.Equal(Shade.Dark, target.ToneText);
        Assert.Equal(Shade.Light, target.NTone);
        Assert.Equal(Shade.Dark, target.NToneText);

        var nulls = new SaveForms();
        foreach (string name in (string[])["Maybe", "Name", "Data", "NTone", "NToneText"])
            Binder(type, name).Set(target, Binder(type, name).Snapshot(nulls));
        Assert.Null(target.Maybe);
        Assert.Null(target.Name);
        Assert.Null(target.Data);
        Assert.Null(target.NTone);
        Assert.Null(target.NToneText);
    }

    [Fact]
    public void Set_refuses_values_the_property_cannot_hold()
    {
        RuntimeEntityType<SaveForms> type = Type<SaveForms>();
        var entity = new SaveForms();

        InvalidOperationException nullInto = Assert.Throws<InvalidOperationException>(() =>
            Binder(type, "Count").Set(entity, ScalarValue.Null(ScalarKind.Int32))
        );
        InvalidOperationException outOfRange = Assert.Throws<InvalidOperationException>(() =>
            Binder(type, "Tone").Set(entity, ScalarValue.From((short)300))
        );
        InvalidOperationException unknown = Assert.Throws<InvalidOperationException>(() =>
            Binder(type, "ToneText").Set(entity, ScalarValue.From("Nope"))
        );

        Assert.StartsWith("SaveForms.Count:", nullInto.Message, StringComparison.Ordinal);
        Assert.Contains("cannot hold null", nullInto.Message, StringComparison.Ordinal);
        Assert.StartsWith("SaveForms.Tone:", outOfRange.Message, StringComparison.Ordinal);
        Assert.Contains("outside the range", outOfRange.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("300", outOfRange.Message, StringComparison.Ordinal);
        Assert.StartsWith("SaveForms.ToneText:", unknown.Message, StringComparison.Ordinal);
        Assert.Contains("names no member", unknown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Nope", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryConvertKey_checks_the_type()
    {
        ColumnBinder<SaveForms> intKey = Binder(Type<SaveForms>(), "Id");
        ColumnBinder<ShadeKeyed> enumKey = Type<ShadeKeyed>().Binders[0];
        ColumnBinder<GuidKeyed> guidKey = Type<GuidKeyed>().Binders[0];
        var token = Guid.NewGuid();

        Assert.True(intKey.TryConvertKey(5, out ScalarValue converted));
        Assert.Equal(ScalarValue.From(5), converted);
        Assert.False(intKey.TryConvertKey(5L, out _));
        Assert.False(intKey.TryConvertKey("5", out _));
        Assert.False(intKey.TryConvertKey(null, out _));
        Assert.True(enumKey.TryConvertKey(Shade.Dark, out ScalarValue shade));
        Assert.Equal(ScalarValue.From((short)2), shade);
        Assert.False(enumKey.TryConvertKey(2, out _));
        Assert.False(enumKey.TryConvertKey((byte)2, out _));
        Assert.True(guidKey.TryConvertKey(token, out ScalarValue guid));
        Assert.Equal(ScalarValue.From(token), guid);
    }

    [Fact]
    public void WriteTo_writes_the_kind()
    {
        var writer = new RecordingParameterWriter();

        ScalarValue.From(7).WriteTo(writer);
        ScalarValue.Null(ScalarKind.String).WriteTo(writer);
        ScalarValue.From("s").WriteTo(writer);

        Assert.Equal([(ScalarKind.Int32, (object?)7), (ScalarKind.String, null), (ScalarKind.String, "s")], writer.Written);
    }

    private static ColumnBinder<TEntity> Binder<TEntity>(RuntimeEntityType<TEntity> type, string property)
        where TEntity : class => type.Binders.Single(binder => binder.PropertyName == property);

    private static RuntimeEntityType<TEntity> Type<TEntity>()
        where TEntity : class
    {
        ModelBuilder model = new();
        model.Entity<SaveForms>(forms =>
        {
            forms.Property(f => f.ToneText).HasConversion<string>();
            forms.Property(f => f.NTone);
            forms.Property(f => f.NToneText).HasConversion<string>();
        });
        model.Entity<ShadeKeyed>();
        model.Entity<GuidKeyed>();
        RuntimeModel built = model.Build(typeof(SaveContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
        return Assert.IsType<RuntimeEntityType<TEntity>>(built.FindEntityType(typeof(TEntity)));
    }
}
