using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.RateLimitation.Notion.Models;

public class Page
{
    public string? Object { get; set; }
    public string? Id { get; set; }
    public string? Url { get; set; }
    public Parent? Parent { get; set; }
    public Dictionary<string, Property> Properties { get; set; } = [];
}
