using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Net.Http.Serialization;

public interface IContentSerializer
{
    string ContentType { get; }

    [RequiresUnreferencedCode(
        "Content serialization uses reflection over arbitrary types; supply source-generated metadata for trimming/AOT."
    )]
    [RequiresDynamicCode("Content serialization uses reflection over arbitrary types which requires runtime code generation.")]
    string Serialize<T>(T value);

    [RequiresUnreferencedCode(
        "Content deserialization uses reflection over arbitrary types; supply source-generated metadata for trimming/AOT."
    )]
    [RequiresDynamicCode("Content deserialization uses reflection over arbitrary types which requires runtime code generation.")]
    T? Deserialize<T>(string content);

    [RequiresUnreferencedCode(
        "Content serialization uses reflection over arbitrary types; supply source-generated metadata for trimming/AOT."
    )]
    [RequiresDynamicCode("Content serialization uses reflection over arbitrary types which requires runtime code generation.")]
    HttpContent ToHttpContent<T>(T value);
}
