namespace Dashop.Api.Models;

public class User
{
    public string Id { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public List<UserRole> Roles { get; set; } = [];
    public List<UserSegment> Segments { get; set; } = [];

    public void ReplaceRoles(IReadOnlyList<string> names)
    {
        Roles.Clear();
        for (var i = 0; i < names.Count; i++)
        {
            Roles.Add(new UserRole { UserId = Id, RoleName = names[i], SortOrder = i });
        }
    }

    public void ReplaceSegments(IReadOnlyList<string> names)
    {
        Segments.Clear();
        for (var i = 0; i < names.Count; i++)
        {
            Segments.Add(new UserSegment { UserId = Id, SegmentName = names[i], SortOrder = i });
        }
    }
}
