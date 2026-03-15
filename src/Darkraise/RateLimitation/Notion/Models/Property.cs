using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.RateLimitation.Notion.Models;

public class Property
{
    public string Object { get; set; } = string.Empty;
    public string? Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public decimal? Number { get; set; }
    public IdNameProperty? Select { get; set; }
    public TitleProperty? Title { get; set; }
    public DateTime? LastEditiedTime { get; set; }
    public DateProperty? Date { get; set; }
}

public class IdNameProperty
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class TitleProperty
{
    public string Type { get; set; } = string.Empty;
    public Text? Text { get; set; }
    public string? PlainText { get; set; }
}

public class Text
{
    public string Content { get; set; } = string.Empty;
    public string? Link { get; set; }
}

public class DateProperty
{
    public DateTime Start { get; set; }
    public DateTime? End { get; set; }
    public bool? TimeZone { get; set; }
}
