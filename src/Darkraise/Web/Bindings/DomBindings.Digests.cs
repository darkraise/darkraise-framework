using System.Security.Cryptography;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// crypto.subtle (Web Cryptography §14) of a secure page: digest, and a refusal for all that needs a key.
internal sealed partial class DomBindings
{
    private JsObject? _subtle;

    private void AddDigests(JsObject crypto)
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("SubtleCrypto", p, null, null);
        _subtle = new JsObject(p);
        Getter(crypto, "subtle", static (realm, _, _) => Of(realm)._subtle!.AsValue());
        Method(p, "digest", 2, static (realm, _, arguments) => Of(realm).Digest(arguments));
        foreach (
            (string name, int length) in new[]
            {
                ("encrypt", 3),
                ("decrypt", 3),
                ("sign", 3),
                ("verify", 4),
                ("generateKey", 3),
                ("deriveKey", 5),
                ("deriveBits", 2),
                ("importKey", 5),
                ("exportKey", 2),
                ("wrapKey", 4),
                ("unwrapKey", 7),
            }
        )
            Method(
                p,
                name,
                length,
                (realm, _, _) =>
                    Settled(
                        realm,
                        () => throw Of(realm).Error("NotSupportedError", name, "SubtleCrypto", "Keys are not supported here.")
                    )
            );
    }

    // A promise of a value, or of what making it threw.
    private static JsValue Settled(Realm realm, Func<JsValue> make)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        try
        {
            realm.ResolvePromise(promise, make());
        }
        catch (JsException e)
        {
            realm.RejectPromise(promise, realm.Materialize(e));
        }
        return promise.AsValue();
    }

    private JsValue Digest(ReadOnlySpan<JsValue> arguments)
    {
        JsValue[] given = arguments.ToArray();
        return Settled(
            Realm,
            () =>
            {
                const string Doing = "Failed to execute 'digest' on 'SubtleCrypto': ";
                RequireArguments(given, 2, "digest", "SubtleCrypto");
                JsValue algorithm = given[0];
                if (algorithm.ObjectOrNull is { } options)
                {
                    algorithm = options.Get("name");
                    if (algorithm.IsUndefined)
                        throw JsException.Type(Doing + "Algorithm: name: Missing or not a string");
                }
                string name = Text(Realm, algorithm).ToUpperInvariant();
                if (!Realm.TryGetBytes(given[1], out ReadOnlySpan<byte> bytes))
                    throw JsException.Type(Doing + "The provided value is not of type '(ArrayBuffer or ArrayBufferView)'.");
                Heap.StepText(bytes.Length);
                byte[] digest = name switch
                {
#pragma warning disable CA5350 // The algorithm is the page's choice, and digest is not used to trust anything here.
                    "SHA-1" => SHA1.HashData(bytes),
#pragma warning restore CA5350
                    "SHA-256" => SHA256.HashData(bytes),
                    "SHA-384" => SHA384.HashData(bytes),
                    "SHA-512" => SHA512.HashData(bytes),
                    _ => throw Realm.DomException("NotSupportedError", Doing + "Algorithm: Unrecognized name"),
                };
                return Realm.NewBuffer(digest).AsValue();
            }
        );
    }
}
