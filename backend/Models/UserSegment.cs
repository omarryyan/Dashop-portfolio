namespace Dashop.Api.Models;

public class UserSegment
{
    public string UserId { get; set; } = string.Empty;
    public string SegmentName { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public User? User { get; set; }
}
