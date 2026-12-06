using System.ComponentModel.DataAnnotations;

namespace Darkraise.Data.Sample;

public sealed class Member
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    public string Name { get; set; } = "";

    public string? Email { get; set; }

    public DateOnly JoinedOn { get; set; }
}
