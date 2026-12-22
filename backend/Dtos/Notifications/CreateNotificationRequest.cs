using System.ComponentModel.DataAnnotations;

namespace Dashop.Api.Dtos.Notifications;

public class CreateNotificationRequest
{
    private string _title = string.Empty;
    private string _body = string.Empty;
    private string _severity = string.Empty;

    [Required(ErrorMessage = "Title is required.")]
    [MaxLength(120, ErrorMessage = "Title must be at most 120 characters.")]
    public string Title
    {
        get => _title;
        set => _title = value?.Trim() ?? string.Empty;
    }

    [Required(ErrorMessage = "Body is required.")]
    [MaxLength(1000, ErrorMessage = "Body must be at most 1000 characters.")]
    public string Body
    {
        get => _body;
        set => _body = value?.Trim() ?? string.Empty;
    }

    [Required(ErrorMessage = "Severity is required.")]
    [RegularExpression("^(Info|Warning|Critical)$", ErrorMessage = "Severity must be Info, Warning, or Critical.")]
    public string Severity
    {
        get => _severity;
        set => _severity = value?.Trim() ?? string.Empty;
    }
}
