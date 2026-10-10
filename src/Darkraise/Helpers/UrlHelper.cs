using System;

namespace Darkraise.Helpers;

public static class UrlHelper
{
    public static string? GetHost(string url)
    {
        try
        {
            var uri = new Uri(url);
            return uri.Host;
        }
        catch
        {
            return null;
        }
    }

    public static string? GetHostWithoutWww(string url)
    {
        try
        {
            var uri = new Uri(url);
            var host = uri.Host;
            return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        }
        catch
        {
            return null;
        }
    }
}
