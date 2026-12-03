using static Darkraise.Data.Testing.Model.BinderChecks;

namespace Darkraise.Data.Testing.Model;

/// <summary>The entities and contexts of the server-less model checks.</summary>
public static class Entities
{
    /// <summary>Every R19 kind, plain and nullable.</summary>
    public sealed class Kinds
    {
        public int Id { get; set; }

        public bool Flag { get; set; }

        public short Small { get; set; }

        public long Large { get; set; }

        public float Real { get; set; }

        public double Wide { get; set; }

        public decimal Money { get; set; }

        public Guid Token { get; set; }

        public DateOnly Day { get; set; }

        public TimeOnly Clock { get; set; }

        public DateTime Stamp { get; set; }

        public DateTimeOffset Offset { get; set; }

        public TimeSpan Span { get; set; }

        public string Text { get; set; } = "";

        public byte[] Blob { get; set; } = [];

        public bool? NFlag { get; set; }

        public short? NSmall { get; set; }

        public int? NNumber { get; set; }

        public long? NLarge { get; set; }

        public float? NReal { get; set; }

        public double? NWide { get; set; }

        public decimal? NMoney { get; set; }

        public Guid? NToken { get; set; }

        public DateOnly? NDay { get; set; }

        public TimeOnly? NClock { get; set; }

        public DateTime? NStamp { get; set; }

        public DateTimeOffset? NOffset { get; set; }

        public TimeSpan? NSpan { get; set; }

        public string? NText { get; set; }

        public byte[]? NBlob { get; set; }
    }

    /// <summary>An enum over each supported width, plain and named nullable, and an enum stored as text.</summary>
    public sealed class Enums
    {
        public int Id { get; set; }

        public ByteBacked EByte { get; set; }

        public SByteBacked ESByte { get; set; }

        public ShortBacked EShort { get; set; }

        public UShortBacked EUShort { get; set; }

        public IntBacked EInt { get; set; }

        public UIntBacked EUInt { get; set; }

        public LongBacked ELong { get; set; }

        public ByteBacked? NEByte { get; set; }

        public SByteBacked? NESByte { get; set; }

        public ShortBacked? NEShort { get; set; }

        public UShortBacked? NEUShort { get; set; }

        public IntBacked? NEInt { get; set; }

        public UIntBacked? NEUInt { get; set; }

        public LongBacked? NELong { get; set; }

        public Colour EText { get; set; }
    }

    /// <summary>Seventy properties: more than one change word.</summary>
    public sealed class Seventy
    {
        public int Id { get; set; }

        public int P01 { get; set; }

        public int P02 { get; set; }

        public int P03 { get; set; }

        public int P04 { get; set; }

        public int P05 { get; set; }

        public int P06 { get; set; }

        public int P07 { get; set; }

        public int P08 { get; set; }

        public int P09 { get; set; }

        public int P10 { get; set; }

        public int P11 { get; set; }

        public int P12 { get; set; }

        public int P13 { get; set; }

        public int P14 { get; set; }

        public int P15 { get; set; }

        public int P16 { get; set; }

        public int P17 { get; set; }

        public int P18 { get; set; }

        public int P19 { get; set; }

        public int P20 { get; set; }

        public int P21 { get; set; }

        public int P22 { get; set; }

        public int P23 { get; set; }

        public int P24 { get; set; }

        public int P25 { get; set; }

        public int P26 { get; set; }

        public int P27 { get; set; }

        public int P28 { get; set; }

        public int P29 { get; set; }

        public int P30 { get; set; }

        public int P31 { get; set; }

        public int P32 { get; set; }

        public int P33 { get; set; }

        public int P34 { get; set; }

        public int P35 { get; set; }

        public int P36 { get; set; }

        public int P37 { get; set; }

        public int P38 { get; set; }

        public int P39 { get; set; }

        public int P40 { get; set; }

        public int P41 { get; set; }

        public int P42 { get; set; }

        public int P43 { get; set; }

        public int P44 { get; set; }

        public int P45 { get; set; }

        public int P46 { get; set; }

        public int P47 { get; set; }

        public int P48 { get; set; }

        public int P49 { get; set; }

        public int P50 { get; set; }

        public int P51 { get; set; }

        public int P52 { get; set; }

        public int P53 { get; set; }

        public int P54 { get; set; }

        public int P55 { get; set; }

        public int P56 { get; set; }

        public int P57 { get; set; }

        public int P58 { get; set; }

        public int P59 { get; set; }

        public int P60 { get; set; }

        public int P61 { get; set; }

        public int P62 { get; set; }

        public int P63 { get; set; }

        public int P64 { get; set; }

        public int P65 { get; set; }

        public int P66 { get; set; }

        public int P67 { get; set; }

        public int P68 { get; set; }

        public int P69 { get; set; }
    }

    /// <summary>A generic base class over the key type, whose properties have private setters.</summary>
    public abstract class KeyedBase<TKey>
        where TKey : struct
    {
        public TKey Id { get; private set; }

        public string Code { get; private set; } = "";
    }

    public sealed class Derived : KeyedBase<int>
    {
        public string Name { get; set; } = "";
    }

    public sealed class EveryKindContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Kinds> KindRows => Set<Kinds>();

        public DbSet<Enums> EnumRows => Set<Enums>();

        public DbSet<Seventy> SeventyRows => Set<Seventy>();

        public DbSet<Derived> DerivedRows => Set<Derived>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Enums>(enums =>
            {
                enums.Property(e => e.NEByte);
                enums.Property(e => e.NESByte);
                enums.Property(e => e.NEShort);
                enums.Property(e => e.NEUShort);
                enums.Property(e => e.NEInt);
                enums.Property(e => e.NEUInt);
                enums.Property(e => e.NELong);
                enums.Property(e => e.EText).HasConversion<string>();
            });
        }
    }

    public sealed class GetOnly
    {
        public int Id { get; set; }

        public int Count { get; } = 1;
    }

    public sealed class UnnamedShade
    {
        public int Id { get; set; }

        public Colour? Shade { get; set; }
    }

    public sealed class FlagsText
    {
        public int Id { get; set; }

        public Options Choice { get; set; }
    }

    public sealed class GetOnlyContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<GetOnly> Items => Set<GetOnly>();
    }

    public sealed class UnnamedShadeContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<UnnamedShade> Items => Set<UnnamedShade>();
    }

    public sealed class FlagsTextContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<FlagsText> Items => Set<FlagsText>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<FlagsText>().Property(e => e.Choice).HasConversion<string>();
    }

    public sealed class PrivateSetContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Derived> DerivedRows => Set<Derived>();
    }

    public sealed class NullSetContext(DbContextOptions options) : DbContext(options)
    {
        // An auto-property nobody assigns: architecture decision 7's bug.
        public DbSet<Kinds>? KindRows { get; }
    }

    /// <summary>A composite key, configured by the names form or the anonymous-type form.</summary>
    public sealed class Pair
    {
        public int A { get; set; }

        public int B { get; set; }

        public string Text { get; set; } = "";
    }
}
