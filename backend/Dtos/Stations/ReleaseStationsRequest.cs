using System.ComponentModel.DataAnnotations;

namespace Dashop.Api.Dtos.Stations;

public class ReleaseStationsRequest
{
    [Required, MinLength(1)]
    public List<string> Ids { get; set; } = [];

    [Required]
    public int DurationHours { get; set; }
}
