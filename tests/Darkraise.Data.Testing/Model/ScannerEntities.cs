using System.ComponentModel.DataAnnotations.Schema;

namespace Darkraise.Data.Testing.Model;

/// <summary>The entities of the member-read checks, shared by the JIT tests and the data test app.</summary>
public static class ScannerEntities
{
    public class Shapes
    {
        private int _written;

        public int Plain { get; set; }

        public int PrivateSet { get; private set; }

        public int ProtectedSet { get; protected set; }

        public int InitOnly { get; init; }

        public int GetOnly { get; }

        public int Computed => _written + 1;

        public int SetOnly
        {
            set => _written = value;
        }

        public int HiddenGetter { private get; set; }

        public int this[int index] => index + HiddenGetter;

        [NotMapped]
        public int Ignored { get; set; }
    }

    public abstract class KeyedBase<TKey>
    {
        public TKey Id { get; private set; } = default!;

        public string Code { get; private set; } = "";
    }

    public sealed class Derived : KeyedBase<int>
    {
        public string Label { get; set; } = "";
    }

    public class Base
    {
        public virtual string Name { get; set; } = "";
    }

    public sealed class Over : Base
    {
        public override string Name => base.Name;
    }

    public class Named
    {
        public string Value { get; set; } = "";
    }

    public sealed class Hiding : Named
    {
        public new int Value => base.Value.Length;
    }

    public sealed class Annotated
    {
        public string Required { get; set; } = "";

        public string? Optional { get; set; }

        public int? Count { get; set; }

#nullable disable
        public string Oblivious { get; set; }
#nullable restore
    }
}
