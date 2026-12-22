namespace Dashop.Api.Models;

public class Station
{
    public string Id { get; set; } = string.Empty;
    public string Mac { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
    public string SwitchDetails { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string Faculty { get; set; } = string.Empty;
    public string BlockType { get; set; } = string.Empty;
    public string Status { get; set; } = StationStatus.Blocked;
    public DateTime? ReleasedUntil { get; set; }
}
