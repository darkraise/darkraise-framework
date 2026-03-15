using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.RateLimitation.Notion.Models;

public class Parent
{
    public string Type { get; set; } = "database_id";
    public string? DatabaseId { get; set; }
}
