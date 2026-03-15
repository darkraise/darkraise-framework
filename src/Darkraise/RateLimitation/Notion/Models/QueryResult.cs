using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.RateLimitation.Notion.Models;

public class QueryResult
{
    public string Object { get; set; } = string.Empty;
    public List<Page> Results { get; set; } = [];
    public bool HasMore { get; set; }
    public string? NextCursor { get; set; }
}
