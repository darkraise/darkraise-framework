using System;

namespace Darkraise.Extensions.Helpers;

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
            return uri.Host.Replace("www.", "");
        }
        catch
        {
            return null;
        }
    }
}
