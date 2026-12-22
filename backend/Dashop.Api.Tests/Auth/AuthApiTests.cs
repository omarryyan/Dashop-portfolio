using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dashop.Api.Dtos.Auth;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Dtos.Stations;
using Dashop.Api.Dtos.Users;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Dashop.Api.Tests;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Dashop.Api.Tests.Auth;

public sealed class AuthApiTests(DashopWebApplicationFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Login_Valid_SetsHttpOnlyCookieAndDoesNotReturnToken()
    {
        using var client = await Factory.CreateApiClientAsync();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = Factory.AdminEmail,
            Password = Factory.Password
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var setCookie = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("dashop_auth=", StringComparison.Ordinal));
        var cookie = ParseSetCookie(setCookie);
        Assert.False(string.IsNullOrWhiteSpace(cookie["value"]));
        Assert.True(cookie.ContainsKey("httponly"));
        Assert.Equal("/api", cookie["path"]);
        Assert.Equal("lax", cookie["samesite"]);
        Assert.False(cookie.ContainsKey("secure"));
        Assert.True(cookie.ContainsKey("expires"));

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(cookie["value"], body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"token\"", body, StringComparison.OrdinalIgnoreCase);

        var user = JsonSerializer.Deserialize<CurrentUserResponse>(body, JsonOptions);
        Assert.Equal("admin", user!.Username);
        Assert.Equal("admin Test", user.DisplayName);
        Assert.Equal(["Admin"], user.Roles);
        Assert.True(user.CanReleaseStations);
    }

    [Fact]
    public async Task Login_Invalid_Returns401()
    {
        using var client = await Factory.CreateApiClientAsync();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = Factory.AdminEmail,
            Password = "Wrong123@"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("Invalid email or password.", error!.Message);
    }

    [Fact]
    public async Task Login_WithoutCsrf_Returns400()
    {
        using var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = Factory.AdminEmail,
            Password = Factory.Password
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("Invalid CSRF token.", error!.Message);
    }

    [Fact]
    public async Task Me_WithoutSession_Returns401()
    {
        using var client = Factory.CreateClient();

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.Contains("X-CSRF-TOKEN"));
    }

    [Fact]
    public async Task Me_AfterLogin_ReturnsIdentityWithoutToken()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("eyJ", body, StringComparison.Ordinal);
        var user = JsonSerializer.Deserialize<CurrentUserResponse>(body, JsonOptions);
        Assert.Equal("viewer", user!.Username);
        Assert.Equal(["Viewer"], user.Roles);
        Assert.False(user.CanReleaseStations);
    }

    [Fact]
    public async Task Logout_ClearsTheAuthCookie()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var logout = await client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var setCookie = logout.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("dashop_auth=", StringComparison.Ordinal));
        var cookie = ParseSetCookie(setCookie);
        Assert.True(cookie.ContainsKey("httponly"));
        Assert.Equal("/api", cookie["path"]);
        Assert.True(string.IsNullOrEmpty(cookie["value"]));

        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Logout_ThenLogin_AcceptsTheNewCsrfToken()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var logout = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        await Factory.RefreshCsrfAsync(client);
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = Factory.OperatorEmail,
            Password = Factory.Password
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        await Factory.RefreshCsrfAsync(client);
        var release = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithoutToken_Returns401()
    {
        using var client = Factory.CreateClient();

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_BearerHeaderIsIgnored()
    {
        using var client = Factory.CreateClient();
        var token = Factory.CreateToken(TimeSpan.FromHours(1));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_TokenExpiredBeyondClockSkew_Returns401()
    {
        // ClockSkew is 1 minute; 5 minutes past expiry must be rejected.
        using var client = Factory.CreateAuthenticatedClient(Factory.CreateToken(TimeSpan.FromMinutes(-5)));

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_TokenExpiredWithinClockSkew_IsAccepted()
    {
        using var client = Factory.CreateAuthenticatedClient(Factory.CreateToken(TimeSpan.FromSeconds(-20)));

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_TokenSignedWithWrongKey_Returns401()
    {
        var forged = Factory.CreateToken(TimeSpan.FromHours(1), signingKey: "A_Different_Signing_Key_That_Is_Long_Enough_123");
        using var client = Factory.CreateAuthenticatedClient(forged);

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_MalformedToken_Returns401()
    {
        using var client = Factory.CreateAuthenticatedClient("not.a.jwt");

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AdminOnlyEndpoint_ExpiredAdminToken_Returns401()
    {
        using var client = Factory.CreateAuthenticatedClient(Factory.CreateToken(TimeSpan.FromMinutes(-5), "Admin"));

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_UnknownUser_Returns401AndClearsTheCookie()
    {
        using var client = Factory.CreateAuthenticatedClient(
            Factory.CreateToken(TimeSpan.FromHours(1), "Admin", userId: "u-forged"));

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var setCookie = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("dashop_auth=", StringComparison.Ordinal));
        Assert.True(string.IsNullOrEmpty(ParseSetCookie(setCookie)["value"]));
    }

    [Fact]
    public async Task ProtectedEndpoint_DatabaseRolesReplaceTheToken()
    {
        using var client = Factory.CreateAuthenticatedClient(
            Factory.CreateToken(TimeSpan.FromHours(1), "Admin", userId: "u-viewer"));

        var users = await client.GetAsync("/api/users");
        var me = await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        Assert.Equal(["Viewer"], me!.Roles);
        Assert.False(me.CanReleaseStations);
        Assert.Equal("viewer", me.Username);
    }

    [Fact]
    public async Task Login_ReplacesACookieForADeletedUser()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var created = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest
        {
            Username = "stale",
            FirstName = "stale",
            LastName = "Test",
            Email = "stale@test.local",
            Password = Factory.Password,
            Roles = ["Viewer"],
            Segments = ["All"]
        });
        created.EnsureSuccessStatusCode();
        var createdUser = await created.Content.ReadFromJsonAsync<UserResponse>();
        using var client = await Factory.CreateLoggedInClientAsync("stale@test.local");
        await using var db = Factory.Services.GetRequiredService<IDbContextFactory<DashopDbContext>>().CreateDbContext();
        var stale = await db.Users.FirstAsync(user => user.Id == createdUser!.Id);
        db.Users.Remove(stale);
        await db.SaveChangesAsync();

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = Factory.AdminEmail,
            Password = Factory.Password
        });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await Factory.RefreshCsrfAsync(client);
        var me = await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");
        Assert.Equal("admin", me!.Username);
    }

    [Fact]
    public async Task StateChange_WithoutCsrf_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("Invalid CSRF token.", error!.Message);
    }

    [Fact]
    public async Task StateChange_WithWrongCsrf_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-CSRF-TOKEN", "not-the-token");

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Cors_AllowsTheConfiguredOriginWithCredentials()
    {
        using var client = Factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/me");
        request.Headers.Add("Origin", "http://localhost:4200");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,x-csrf-token");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://localhost:4200", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("POST", response.Headers.GetValues("Access-Control-Allow-Methods").Single(), StringComparison.OrdinalIgnoreCase);

        using var actual = Factory.CreateClient();
        var get = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        get.Headers.Add("Origin", "http://localhost:4200");
        var actualResponse = await actual.SendAsync(get);
        Assert.Contains(
            actualResponse.Headers.GetValues("Access-Control-Expose-Headers").SelectMany(value => value.Split(',')),
            value => value.Trim().Equals("X-CSRF-TOKEN", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Cors_DoesNotReflectAnUnknownOrigin()
    {
        using var client = Factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await client.SendAsync(request);

        Assert.False(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins) && origins.Contains("https://evil.example"));
        Assert.False(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var wildcard) && wildcard.Contains("*"));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    public void SecureCookie_FollowsEnvironmentAndHttps(bool isDevelopment, bool isHttps, bool secure)
    {
        Assert.Equal(secure, AuthCookieWriter.RequiresSecure(SameSiteMode.Lax, isDevelopment, isHttps));
    }

    [Fact]
    public void SecureCookie_SameSiteNoneIsAlwaysSecure()
    {
        Assert.True(AuthCookieWriter.RequiresSecure(SameSiteMode.None, isDevelopment: true, requestIsHttps: false));
    }

    [Fact]
    public void SameSite_RejectsUnknownValues()
    {
        Assert.Throws<InvalidOperationException>(() => AuthCookieWriter.ParseSameSite("Maybe"));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static Dictionary<string, string> ParseSetCookie(string setCookie)
    {
        var parts = setCookie.Split(';').Select(part => part.Trim()).ToList();
        var first = parts[0];
        var split = first.IndexOf('=');
        var cookie = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = split < 0 ? string.Empty : first[(split + 1)..]
        };

        foreach (var part in parts.Skip(1))
        {
            var index = part.IndexOf('=');
            if (index < 0)
            {
                cookie[part] = string.Empty;
            }
            else
            {
                cookie[part[..index]] = part[(index + 1)..];
            }
        }

        return cookie;
    }
}
