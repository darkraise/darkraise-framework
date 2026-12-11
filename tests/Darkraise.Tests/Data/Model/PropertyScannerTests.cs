using System.Reflection;
using Darkraise.Data.Metadata;
using Xunit;
using static Darkraise.Data.Testing.Model.ScannerEntities;

namespace Darkraise.Tests.Data.Model;

public sealed class PropertyScannerTests
{
    [Fact]
    public void Shapes_follow_the_getter_and_setter()
    {
        IReadOnlyList<ScannedProperty> scanned = PropertyScanner.Scan(typeof(Shapes), NullabilityReaders.Create());

        Assert.Equal(
            [
                ("Plain", PropertyShape.Settable),
                ("PrivateSet", PropertyShape.Settable),
                ("ProtectedSet", PropertyShape.Settable),
                ("InitOnly", PropertyShape.Settable),
                ("GetOnly", PropertyShape.GetOnlyAuto),
                ("Computed", PropertyShape.Computed),
                ("Ignored", PropertyShape.NotMapped),
            ],
            scanned.Select(property => (property.Name, property.Shape))
        );
        Assert.All(scanned, property => Assert.Equal(typeof(Shapes), property.DeclaringType));
        Assert.All(
            scanned.Where(property => property.Shape == PropertyShape.Settable),
            property => Assert.NotNull(property.Setter)
        );
        Assert.Null(scanned.Single(property => property.Name == "GetOnly").Setter);
        Assert.DoesNotContain(scanned, property => property.Name is "SetOnly" or "HiddenGetter" or "Item");
    }

    [Fact]
    public void Base_class_private_setters_are_found()
    {
        IReadOnlyList<ScannedProperty> derived = PropertyScanner.Scan(typeof(Derived), NullabilityReaders.Create());

        Assert.Equal(["Label", "Id", "Code"], derived.Select(property => property.Name));
        foreach (string name in new[] { "Id", "Code" })
        {
            ScannedProperty property = derived.Single(property => property.Name == name);
            Assert.Equal(PropertyShape.Settable, property.Shape);
            Assert.NotNull(property.Setter);
            Assert.False(property.Setter.IsPublic);
            Assert.Equal(typeof(KeyedBase<int>), property.DeclaringType);
        }

        ScannedProperty over = Assert.Single(PropertyScanner.Scan(typeof(Over), NullabilityReaders.Create()));
        Assert.Equal(("Name", PropertyShape.Settable, typeof(Over)), (over.Name, over.Shape, over.DeclaringType));
        Assert.Equal(typeof(Base).GetProperty(nameof(Base.Name))!.GetSetMethod(), over.Setter);
        Assert.Equal(typeof(Over), over.Getter.DeclaringType);

        ScannedProperty hidden = Assert.Single(PropertyScanner.Scan(typeof(Hiding), NullabilityReaders.Create()));
        Assert.Equal(
            ("Value", typeof(int), PropertyShape.Computed, typeof(Hiding)),
            (hidden.Name, hidden.PropertyType, hidden.Shape, hidden.DeclaringType)
        );
    }

    [Fact]
    public void Nullability_follows_annotations()
    {
        IReadOnlyList<ScannedProperty> scanned = PropertyScanner.Scan(typeof(Annotated), NullabilityReaders.Create());

        Assert.Equal(
            [
                ("Required", (NullabilityState?)NullabilityState.NotNull),
                ("Optional", NullabilityState.Nullable),
                ("Count", NullabilityState.Nullable),
                ("Oblivious", NullabilityState.Unknown),
            ],
            scanned.Select(property => (property.Name, property.Nullability))
        );
        Assert.All(PropertyScanner.Scan(typeof(Annotated), _ => null), property => Assert.Null(property.Nullability));
    }
}
