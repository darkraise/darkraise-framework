using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// ImageData (HTML §8.10.1): pixels for a script, without a canvas to draw them.
internal sealed partial class DomBindings
{
    private void AddImageData()
    {
        JsObject p = new(Realm.ObjectPrototype);
        Interface("ImageData", p, null, (_, arguments, newTarget) => NewImageData(p, arguments, newTarget).AsValue(), 2);
        Getter(p, "width", static (_, self, _) => ImageThis(self).Width);
        Getter(p, "height", static (_, self, _) => ImageThis(self).Height);
        Getter(p, "colorSpace", static (_, self, _) => ImageThis(self).ColorSpace);
        Getter(p, "pixelFormat", static (_, self, _) => ImageThis(self) is null ? "" : "rgba-unorm8");
    }

    private DomImageData NewImageData(JsObject prototype, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        if (arguments.Length < 2)
            throw JsException.Type(
                $"Failed to construct 'ImageData': 2 arguments required, but only {arguments.Length} present."
            );
        if (arguments[0].ObjectOrNull is not JsTypedArray { Kind: ElementKind.Uint8Clamped } data)
        {
            uint wide = Size(arguments[0]);
            uint high = Size(arguments[1]);
            string space = SpaceOf(Argument(arguments, 2));
            if (wide == 0 || high == 0)
                throw Refused("IndexSizeError", $"The source {(wide == 0 ? "width" : "height")} is zero or not a number.");
            if ((UInt128)wide * high * 4 > int.MaxValue)
                throw Refused("IndexSizeError", "The requested image size exceeds the supported range.");
            return new DomImageData(
                Realm.PrototypeFor(newTarget, prototype),
                Realm.NewClamped((int)(wide * high * 4)),
                wide,
                high,
                space
            );
        }
        uint width = Size(arguments[1]);
        uint? height = Argument(arguments, 2) is { IsUndefined: false } given ? Size(given) : null;
        string colors = SpaceOf(Argument(arguments, 3));
        if (data.Length == 0)
            throw Refused("InvalidStateError", "The input data has zero elements.");
        if (data.Length % 4 != 0)
            throw Refused("InvalidStateError", "The input data length is not a multiple of 4.");
        if (width == 0)
            throw Refused("IndexSizeError", "The source width is zero or not a number.");
        if (data.Length / 4 % width != 0)
            throw Refused("IndexSizeError", "The input data length is not a multiple of (4 * width).");
        uint lines = (uint)(data.Length / 4) / width;
        if (height is { } asked && asked != lines)
            throw Refused("IndexSizeError", "The input data length is not equal to (4 * width * height).");
        return new DomImageData(Realm.PrototypeFor(newTarget, prototype), data, width, lines, colors);

        uint Size(JsValue given) => Operations.ToUint32(Operations.ToNumber(Realm, given));

        JsException Refused(string name, string message) =>
            Realm.DomException(name, $"Failed to construct 'ImageData': {message}");

        string SpaceOf(JsValue given)
        {
            JsObject? settings = Options(
                given,
                "Failed to construct 'ImageData': The provided value is not of type 'ImageDataSettings'."
            );
            if (settings?.Get("colorSpace") is not { IsUndefined: false } value)
                return "srgb";
            string name = Text(Realm, value);
            return name is "srgb" or "display-p3"
                ? name
                : throw JsException.Type(
                    $"Failed to construct 'ImageData': Failed to read the 'colorSpace' property from 'ImageDataSettings': The provided value '{RuntimeIssues.Cut(name)}' is not a valid enum value of type PredefinedColorSpace."
                );
        }
    }

    private static DomImageData ImageThis(JsValue self) =>
        self.ObjectOrNull as DomImageData ?? throw JsException.Type("Illegal invocation");
}

/// <summary>The pixels of an <c>ImageData</c>, four bytes each.</summary>
internal sealed class DomImageData : JsObject
{
    public DomImageData(JsObject prototype, JsTypedArray data, uint width, uint height, string colorSpace)
        : base(prototype)
    {
        (Width, Height, ColorSpace) = (width, height, colorSpace);
        Add("data", data.AsValue(), PropertyFlags.Enumerable);
    }

    public uint Width { get; }

    public uint Height { get; }

    public string ColorSpace { get; }
}
