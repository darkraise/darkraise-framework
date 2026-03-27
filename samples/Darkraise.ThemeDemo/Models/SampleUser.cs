namespace Darkraise.ThemeDemo.Models;

public class SampleUser
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool Active { get; set; }
    public string Role { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public DateTime? JoinDate { get; set; }
    public int Progress { get; set; }
}
