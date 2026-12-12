using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// Appends a statement's parameter values in placeholder order. Each value is sent as its kind's default server type;
/// there is no store-type argument.
/// </summary>
/// <remarks>
/// Each driver names its placeholders: PostgreSQL <c>$1</c>, <c>$2</c>, …; MySQL <c>?</c>; SQL Server <c>@p0</c>,
/// <c>@p1</c>, … in the order the values were added.
/// </remarks>
[Experimental("DRDATA001")]
public abstract class ParameterWriter
{
    private protected ParameterWriter() { }

    /// <summary>Appends a <see cref="ScalarKind.Boolean"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(bool value);

    /// <summary>Appends a <see cref="ScalarKind.Int16"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(short value);

    /// <summary>Appends a <see cref="ScalarKind.Int32"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(int value);

    /// <summary>Appends a <see cref="ScalarKind.Int64"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(long value);

    /// <summary>Appends a <see cref="ScalarKind.Single"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(float value);

    /// <summary>Appends a <see cref="ScalarKind.Double"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(double value);

    /// <summary>Appends a <see cref="ScalarKind.Decimal"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(decimal value);

    /// <summary>Appends a <see cref="ScalarKind.String"/> value.</summary>
    /// <param name="value">The value; use <see cref="AddNull(ScalarKind)"/> for NULL.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> holds a character the server cannot store.</exception>
    public abstract void Add(string value);

    /// <summary>Appends a <see cref="ScalarKind.Bytes"/> value.</summary>
    /// <param name="value">The value; use <see cref="AddNull(ScalarKind)"/> for NULL.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public abstract void Add(byte[] value);

    /// <summary>Appends a <see cref="ScalarKind.Guid"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(Guid value);

    /// <summary>Appends a <see cref="ScalarKind.DateOnly"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(DateOnly value);

    /// <summary>Appends a <see cref="ScalarKind.TimeOnly"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(TimeOnly value);

    /// <summary>Appends a <see cref="ScalarKind.DateTime"/> value.</summary>
    /// <param name="value">The value.</param>
    /// <exception cref="ArgumentException">The server cannot store <paramref name="value"/>'s kind as its default type.</exception>
    public abstract void Add(DateTime value);

    /// <summary>Appends a <see cref="ScalarKind.DateTimeOffset"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(DateTimeOffset value);

    /// <summary>Appends a <see cref="ScalarKind.TimeSpan"/> value.</summary>
    /// <param name="value">The value.</param>
    public abstract void Add(TimeSpan value);

    /// <summary>Appends a NULL typed as the given kind's default server type.</summary>
    /// <param name="kind">The kind whose server type the NULL carries.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a <see cref="ScalarKind"/> member.</exception>
    public abstract void AddNull(ScalarKind kind);

    /// <summary>Appends a NULL whose type the server infers from where the parameter is used.</summary>
    /// <remarks>
    /// SQL Server cannot infer a type from a NULL: the parameter is declared <c>nvarchar(4000)</c>, and the server fails
    /// with error 257 where it meets a <c>binary</c>, <c>varbinary</c> or <c>rowversion</c> column.
    /// </remarks>
    public abstract void AddNull();

    /// <summary>
    /// Appends a one-dimensional array. <typeparamref name="T"/> is the CLR type of a <see cref="ScalarKind"/> member
    /// (<see cref="bool"/>, <see cref="short"/>, <see cref="int"/>, <see cref="long"/>, <see cref="float"/>,
    /// <see cref="double"/>, <see cref="decimal"/>, <see cref="string"/>, <see cref="byte"/>[], <see cref="Guid"/>,
    /// <see cref="DateOnly"/>, <see cref="TimeOnly"/>, <see cref="DateTime"/>, <see cref="DateTimeOffset"/>,
    /// <see cref="TimeSpan"/>), or its nullable form for elements that may be NULL; a null <see cref="string"/> or
    /// <see cref="byte"/>[] element is NULL.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="values">The elements, in order.</param>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is not one of the accepted element types, or the server has no array parameters (MySQL
    /// and SQL Server throw for every element type).
    /// </exception>
    public abstract void AddArray<T>(ReadOnlySpan<T> values);
}
