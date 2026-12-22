using Dashop.Api.Options.Auth;
using Microsoft.Extensions.Options;

namespace Dashop.Api.Services.Auth;

public sealed class AuthCookieWriter(IOptions<AuthCookieOptions> options, IHostEnvironment environment)
{
    private readonly AuthCookieOptions _options = options.Value;
    private readonly IHostEnvironment _environment = environment;

    public void Append(HttpContext http, string token, DateTime expiresAt)
    {
        http.Response.Cookies.Append(_options.CookieName, token, Build(http.Request, expiresAt));
    }

    public void Delete(HttpContext http)
    {
        http.Response.Cookies.Delete(_options.CookieName, Build(http.Request, expires: null));
    }

    public string? Read(HttpRequest request)
    {
        return request.Cookies.TryGetValue(_options.CookieName, out var token) && !string.IsNullOrWhiteSpace(token)
            ? token
            : null;
    }

    private CookieOptions Build(HttpRequest request, DateTime? expires)
    {
        var sameSite = ParseSameSite(_options.SameSite);
        var path = string.IsNullOrWhiteSpace(_options.CookiePath) ? "/api" : _options.CookiePath;
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = RequiresSecure(sameSite, _environment.IsDevelopment(), request.IsHttps),
            SameSite = sameSite,
            Path = path,
            Expires = expires.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(expires.Value, DateTimeKind.Utc))
                : null,
            IsEssential = true,
        };
    }

    public static bool RequiresSecure(SameSiteMode sameSite, bool isDevelopment, bool requestIsHttps) =>
        sameSite == SameSiteMode.None || !isDevelopment || requestIsHttps;

    public static SameSiteMode ParseSameSite(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("Lax", StringComparison.OrdinalIgnoreCase))
        {
            return SameSiteMode.Lax;
        }

        if (value.Equals("Strict", StringComparison.OrdinalIgnoreCase))
        {
            return SameSiteMode.Strict;
        }

        if (value.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return SameSiteMode.None;
        }

        throw new InvalidOperationException("Auth:SameSite must be Lax, Strict, or None.");
    }
}
