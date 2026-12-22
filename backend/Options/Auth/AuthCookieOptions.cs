namespace Dashop.Api.Options.Auth;

public class AuthCookieOptions
{
    public const string SectionName = "Auth";

    public string CookieName { get; set; } = "dashop_auth";
    public string CookiePath { get; set; } = "/api";
    public string SameSite { get; set; } = "Lax";
    public string CsrfCookieName { get; set; } = "dashop_csrf";
    public string CsrfHeaderName { get; set; } = "X-CSRF-TOKEN";
}
