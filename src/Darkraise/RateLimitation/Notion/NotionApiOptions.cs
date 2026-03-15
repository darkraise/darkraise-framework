using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.RateLimitation.Notion;

public class NotionApiOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.notion.com/v1/";
    public string DatabaseId { get; set; } = string.Empty;
}
