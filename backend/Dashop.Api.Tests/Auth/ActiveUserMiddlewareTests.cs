using System.Security.Claims;
using System.Text.Json;
using Dashop.Api.Middleware;
using Dashop.Api.Options.Auth;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dashop.Api.Tests.Auth;

public sealed class ActiveUserMiddlewareTests
{
    [Fact]
    public async Task DatabaseOutage_Returns503AndKeepsTheCookie()
    {
        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "u-admin")],
            authenticationType: "Bearer"));
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/api/stations";
        context.Response.Body = new MemoryStream();
        var cookies = new AuthCookieWriter(
            Microsoft.Extensions.Options.Options.Create(new AuthCookieOptions()),
            new TestEnvironment());

        var pipeline = new ExceptionHandlingMiddleware(
            async http =>
            {
                var active = new ActiveUserMiddleware(_ => Task.CompletedTask);
                await active.InvokeAsync(http, new UnreachableFactory(), cookies);
            },
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await pipeline.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.DoesNotContain("dashop_auth", context.Response.Headers.SetCookie.ToString(), StringComparison.Ordinal);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("Database is unavailable.", json.RootElement.GetProperty("message").GetString());
    }

    private sealed class UnreachableFactory : IDbContextFactory<DashopDbContext>
    {
        private const string ConnectionString =
            "Server=127.0.0.1;Port=1;User=x;Password=x;Database=x;Connection Timeout=1;Pooling=false";

        public DashopDbContext CreateDbContext() =>
            new(DashopDbContext.CreateOptions(ConnectionString));

        public Task<DashopDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Dashop";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
