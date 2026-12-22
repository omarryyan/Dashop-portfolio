using System.ComponentModel.DataAnnotations;

namespace Dashop.Api.Dtos.Stations;

public class UpdateStationRequest
{
    [Required(ErrorMessage = "Mac is required."), MaxLength(64)]
    public string Mac { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ip is required."), MaxLength(64)]
    public string Ip { get; set; } = string.Empty;

    [Required(ErrorMessage = "Switch details are required."), MaxLength(256)]
    public string SwitchDetails { get; set; } = string.Empty;

    [Required(ErrorMessage = "Operating system is required."), MaxLength(128)]
    public string OperatingSystem { get; set; } = string.Empty;

    [Required(ErrorMessage = "Faculty is required."), MaxLength(128)]
    public string Faculty { get; set; } = string.Empty;

    [Required(ErrorMessage = "Block type is required."), MaxLength(128)]
    public string BlockType { get; set; } = string.Empty;
}
