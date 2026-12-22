namespace Dashop.Api.Models;

public class UserRole
{
    public string UserId { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public User? User { get; set; }
}
