using System.ComponentModel.DataAnnotations;

namespace Dashop.Api.Dtos.Users;

public class CreateUserRequest
{
    [Required, MinLength(1)]
    public string Username { get; set; } = string.Empty;

    [Required, MinLength(1)]
    public string FirstName { get; set; } = string.Empty;

    [Required, MinLength(1)]
    public string LastName { get; set; } = string.Empty;

    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required, MinLength(1)]
    public string Password { get; set; } = string.Empty;

    [Required, MinLength(1)]
    public List<string> Roles { get; set; } = [];

    [Required]
    public List<string> Segments { get; set; } = [];
}
