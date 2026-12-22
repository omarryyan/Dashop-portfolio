using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Dashop.Api.Dtos.Auth;
using Dashop.Api.Models;
using Dashop.Api.Options.Auth;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Dashop.Api.Services.Notifications;
using Dashop.Api.Tests.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dashop.Api.Tests;

public sealed class DashopWebApplicationFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly string _connectionString;
    private readonly string _database;
    private readonly PasswordService _passwords = new();

    public string AdminEmail => "admin@test.local";
    public string ViewerEmail => "viewer@test.local";
    public string OperatorEmail => "operator@test.local";
    public string Password => "Secret123@";

    public RecordingNotificationProducer Notifications { get; } = new();
    public InMemoryNotificationStore NotificationStore { get; } = new();

    public DashopWebApplicationFactory()
    {
        (_connectionString, _database) = MySqlTestDatabase.CreateDatabaseAsync().GetAwaiter().GetResult();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development");
        builder.UseSetting("ConnectionStrings:Dashop", _connectionString);
        builder.UseSetting("Database:Seed", "false");
        builder.UseSetting("Notifications:Enabled", "false");
        builder.UseSetting("Notifications:RedisConnectionString", "");
        builder.ConfigureAppConfiguration(config =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Dashop"] = _connectionString,
                ["Database:Seed"] = "false",
                ["Notifications:Enabled"] = "false",
                ["Notifications:RedisConnectionString"] = "",
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<INotificationProducer>();
            services.AddSingleton<INotificationProducer>(Notifications);
            services.RemoveAll<INotificationStore>();
            services.AddSingleton<INotificationStore>(NotificationStore);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            MySqlTestDatabase.DropDatabaseAsync(_database).GetAwaiter().GetResult();
        }
    }

    public async Task<HttpClient> CreateApiClientAsync()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false,
        });
        var probe = await client.GetAsync("/api/auth/me");
        CopyCsrf(client, probe);
        return client;
    }

    public async Task<HttpClient> CreateLoggedInClientAsync(string email, string password = "Secret123@")
    {
        var client = await CreateApiClientAsync();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = email,
            Password = password,
        });
        response.EnsureSuccessStatusCode();
        await RefreshCsrfAsync(client);
        return client;
    }

    public async Task RefreshCsrfAsync(HttpClient client)
    {
        var me = await client.GetAsync("/api/auth/me");
        CopyCsrf(client, me);
    }

    private void CopyCsrf(HttpClient client, HttpResponseMessage response)
    {
        var header = Services.GetRequiredService<IOptions<AuthCookieOptions>>().Value.CsrfHeaderName;
        if (!response.Headers.TryGetValues(header, out var values))
        {
            return;
        }

        var token = values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        client.DefaultRequestHeaders.Remove(header);
        client.DefaultRequestHeaders.TryAddWithoutValidation(header, token);
    }

    public string CreateToken(TimeSpan expiresIn, string role = "Admin", string? signingKey = null, string? userId = null)
    {
        userId ??= role switch
        {
            "Operator" => "u-operator",
            "Viewer" => "u-viewer",
            _ => "u-admin"
        };
        var jwt = Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? jwt.Key));
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: jwt.Issuer,
            audience: jwt.Audience,
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(JwtRegisteredClaimNames.Sub, userId),
                new Claim(ClaimTypes.Role, role)
            ],
            notBefore: now.AddHours(-2),
            expires: now.Add(expiresIn),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public HttpClient CreateAuthenticatedClient(string token)
    {
        var name = Services.GetRequiredService<IOptions<AuthCookieOptions>>().Value.CookieName;
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", $"{name}={token}");
        return client;
    }

    internal void SeedData()
    {
        using var db = Services.GetRequiredService<IDbContextFactory<DashopDbContext>>().CreateDbContext();
        db.Messages.ExecuteDelete();
        db.Stations.ExecuteDelete();
        db.UserRoles.ExecuteDelete();
        db.UserSegments.ExecuteDelete();
        db.Users.ExecuteDelete();
        db.Users.Add(TestData.MakeUser(_passwords, "u-admin", "admin", AdminEmail, Password, ["Admin"]));
        db.Users.Add(TestData.MakeUser(_passwords, "u-viewer", "viewer", ViewerEmail, Password, ["Viewer"]));
        db.Users.Add(TestData.MakeUser(_passwords, "u-operator", "operator", OperatorEmail, Password, ["Operator"]));
        db.Stations.Add(TestData.BlockedStation("s-001"));
        db.Stations.Add(TestData.ReleasedStation("s-003", DateTime.UtcNow.AddHours(2)));
        db.SaveChanges();
    }
}

public abstract class ApiTestBase : IClassFixture<DashopWebApplicationFactory>
{
    protected ApiTestBase(DashopWebApplicationFactory factory)
    {
        factory.SeedData();
        Factory = factory;
    }

    protected DashopWebApplicationFactory Factory { get; }
}
