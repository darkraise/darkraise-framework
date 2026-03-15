namespace Darkraise.RateLimitation;

public class LimitTrackingObject
{
    public string ServiceId { get; set; } = string.Empty;
    public int Limit { get; set; }
    public int CurrentUsage { get; set; }
    public DateTime ResetDate { get; set; }
    public DateTime LastUse { get; set; }
}
