using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>The retry options of <c>EnableRetryOnFailure</c>.</summary>
[Experimental("DRDATA001")]
internal readonly record struct RetrySettings(int MaxRetryCount, TimeSpan MaxRetryDelay);
