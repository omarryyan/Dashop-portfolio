using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Net.Http.Json;
using System.Text.Json;
using Dashop.Api.Dtos.Auth;
using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Dtos.Users;
using Dashop.Api.Hubs.Notifications;
using Dashop.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Dashop.Api.Options.Auth;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dashop.Api.Tests.Notifications;

public sealed class NotificationHubTests(DashopWebApplicationFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Negotiate_Anonymous_Returns401()
    {
        using var client = await Factory.CreateApiClientAsync();

        var response = await client.PostAsync(NegotiateUrl, null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Operator")]
    [InlineData("Viewer")]
    public async Task Negotiate_EachRole_Returns200(string role)
    {
        var email = role switch
        {
            "Admin" => Factory.AdminEmail,
            "Operator" => Factory.OperatorEmail,
            "Viewer" => Factory.ViewerEmail,
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        using var client = await Factory.CreateLoggedInClientAsync(email);

        var response = await client.PostAsync(NegotiateUrl, null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("connectionId").GetString()));
    }

    [Fact]
    public async Task Negotiate_AuthenticatedWithoutCsrf_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");

        var response = await client.PostAsync(NegotiateUrl, null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Invalid CSRF token.", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Negotiate_ExpiredBeyondClockSkew_Returns401()
    {
        using var client = Factory.CreateAuthenticatedClient(Factory.CreateToken(TimeSpan.FromMinutes(-5), "Admin"));

        var response = await client.PostAsync(NegotiateUrl, null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Negotiate_ExpiredInsideClockSkew_IsRejectedWithoutChangingStationAuth()
    {
        var token = Factory.CreateToken(TimeSpan.FromSeconds(-30), "Viewer");
        using var client = Factory.CreateAuthenticatedClient(token);

        var stations = await client.GetAsync("/api/stations?status=blocked");
        var negotiate = await client.PostAsync(NegotiateUrl, null);

        Assert.Equal(HttpStatusCode.OK, stations.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, negotiate.StatusCode);
    }

    [Theory]
    [InlineData("http://localhost:4200")]
    [InlineData("http://127.0.0.1:4200")]
    public async Task WebSocket_TrustedOrigin_IsNotRejected(string origin)
    {
        var token = Factory.CreateToken(TimeSpan.FromHours(1), "Operator");
        using var response = await SendUpgradeAsync(origin, AuthCookie(token));

        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WebSocket_AuthenticatedUntrustedOrigin_IsRejected()
    {
        var token = Factory.CreateToken(TimeSpan.FromHours(1), "Operator");
        using var response = await SendUpgradeAsync("https://evil.example", AuthCookie(token));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("This origin is not allowed to open a notification connection.", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task WebSocket_MissingOrigin_IsRejected()
    {
        var token = Factory.CreateToken(TimeSpan.FromHours(1), "Admin");
        using var response = await SendUpgradeAsync(origin: null, AuthCookie(token));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WebSocket_Anonymous_Returns401()
    {
        using var response = await SendUpgradeAsync("http://localhost:4200", cookie: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(response.Headers.GetValues("X-Dashop-Replica").Single()));
    }

    [Fact]
    public async Task WebSocket_ExpiredInsideClockSkew_Returns401()
    {
        var token = Factory.CreateToken(TimeSpan.FromSeconds(-30), "Viewer");
        using var response = await SendUpgradeAsync("http://127.0.0.1:4200", AuthCookie(token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task HubGet_ExpiredInsideClockSkew_Returns401()
    {
        var token = Factory.CreateToken(TimeSpan.FromSeconds(-30), "Viewer");
        using var client = Factory.CreateAuthenticatedClient(token);

        var response = await client.GetAsync(NotificationHub.Path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task HubGet_Authenticated_IsNotAnAuthFailure()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.GetAsync(NotificationHub.Path);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Instance_Anonymous_ReturnsReplicaNameOnly()
    {
        using var client = await Factory.CreateApiClientAsync();

        var response = await client.GetAsync("/api/instance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var only = Assert.Single(json.RootElement.EnumerateObject());
        Assert.Equal("replica", only.Name);
        var replica = only.Value.GetString();
        Assert.False(string.IsNullOrWhiteSpace(replica));
        Assert.Equal(replica, response.Headers.GetValues("X-Dashop-Replica").Single());
    }

    [Fact]
    public async Task AuthMe_Anonymous_NamesTheReplica()
    {
        using var client = await Factory.CreateApiClientAsync();

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(response.Headers.GetValues("X-Dashop-Replica").Single()));
    }

    [Fact]
    public async Task ConnectedClient_ReceivesCamelCasePayloadWithStringSeverity()
    {
        var (cookie, csrf) = await SignInAsync(Factory.AdminEmail);
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = BuildConnection(cookie, csrf, "http://localhost:4200");
        connection.On<JsonElement>(NotificationHub.ClientMethod, payload => received.TrySetResult(payload));
        await connection.StartAsync();

        var message = new NotificationMessage
        {
            Id = "22222222-2222-2222-2222-222222222222",
            Title = "Disk almost full",
            Body = "The log disk is over 90 percent full.",
            Severity = "Critical",
            CreatedAt = new DateTime(2026, 12, 10, 8, 30, 0, DateTimeKind.Utc),
            SentBy = "admin"
        };
        var hub = Factory.Services.GetRequiredService<IHubContext<NotificationHub>>();
        await hub.Clients.All.SendAsync(NotificationHub.ClientMethod, message);

        var completed = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(received.Task, completed);
        var payload = await received.Task;
        Assert.Equal(JsonValueKind.String, payload.GetProperty("severity").ValueKind);
        Assert.Equal("Critical", payload.GetProperty("severity").GetString());
        Assert.Equal(message.Id, payload.GetProperty("id").GetString());
        Assert.Equal(message.Title, payload.GetProperty("title").GetString());
        Assert.Equal(message.Body, payload.GetProperty("body").GetString());
        Assert.Equal(message.SentBy, payload.GetProperty("sentBy").GetString());
        Assert.Equal(JsonValueKind.String, payload.GetProperty("createdAt").ValueKind);
        var createdAt = DateTime.Parse(
            payload.GetProperty("createdAt").GetString()!,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        Assert.Equal(message.CreatedAt, createdAt.ToUniversalTime());
        Assert.False(payload.TryGetProperty("Severity", out _));

        var publish = await Record.ExceptionAsync(() => connection.InvokeAsync("Publish", message));
        Assert.NotNull(publish);

        await connection.StopAsync();
    }

    [Fact]
    public async Task WebSocketOnly_Authenticated_ConnectsWithoutNegotiate()
    {
        var (cookie, csrf) = await SignInAsync(Factory.OperatorEmail);
        await using var connection = BuildConnection(cookie, csrf, "http://localhost:4200", skipNegotiation: true);

        await connection.StartAsync();

        Assert.Equal(HubConnectionState.Connected, connection.State);
        await connection.StopAsync();
    }

    [Fact]
    public async Task WebSocketOnly_Anonymous_FailsToConnect()
    {
        await using var connection = BuildConnection("", "", "http://localhost:4200", skipNegotiation: true);

        var error = await Record.ExceptionAsync(() => connection.StartAsync());

        Assert.NotNull(error);
    }

    [Fact]
    public async Task ConnectedClient_ClosesWhenTheAuthenticationTicketExpires()
    {
        var token = Factory.CreateToken(TimeSpan.FromSeconds(4), "Viewer");
        var (cookie, csrf) = await SessionForTokenAsync(token);
        var closed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = BuildConnection(cookie, csrf, "http://127.0.0.1:4200");
        connection.Closed += error =>
        {
            closed.TrySetResult(error);
            return Task.CompletedTask;
        };

        await connection.StartAsync();
        Assert.Equal(HubConnectionState.Connected, connection.State);

        var finished = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(15)));
        Assert.Same(closed.Task, finished);
        Assert.Equal(HubConnectionState.Disconnected, connection.State);

        var reconnect = await Record.ExceptionAsync(() => connection.StartAsync());
        Assert.NotNull(reconnect);
        Assert.Contains("401", reconnect.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectedClient_ClosesWhenThatUserIsDeleted_AndAnotherUserStays()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var created = await CreateUserAsync(admin, "socket", ["Operator"]);
        var (adminCookie, adminCsrf) = await SignInAsync(Factory.AdminEmail);
        var (otherCookie, otherCsrf) = await SignInAsync("socket@test.local");
        var adminClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var adminConnection = BuildConnection(adminCookie, adminCsrf, "http://localhost:4200", skipNegotiation: true);
        await using var otherConnection = BuildConnection(otherCookie, otherCsrf, "http://localhost:4200", skipNegotiation: true);
        adminConnection.Closed += _ =>
        {
            adminClosed.TrySetResult();
            return Task.CompletedTask;
        };
        otherConnection.Closed += _ =>
        {
            otherClosed.TrySetResult();
            return Task.CompletedTask;
        };
        await adminConnection.StartAsync();
        await otherConnection.StartAsync();

        var deleted = await admin.DeleteAsync($"/api/users/{created}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var finished = await Task.WhenAny(otherClosed.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(otherClosed.Task, finished);
        Assert.Equal(HubConnectionState.Disconnected, otherConnection.State);
        Assert.Equal(HubConnectionState.Connected, adminConnection.State);

        var reconnect = await Record.ExceptionAsync(() => otherConnection.StartAsync());
        Assert.NotNull(reconnect);
        await adminConnection.StopAsync();
    }

    [Fact]
    public async Task ConnectedClient_ClosesOnTheSweepWhenRedisDidNotRevoke()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var created = await CreateUserAsync(admin, "sweep", ["Viewer"]);
        var (cookie, csrf) = await SignInAsync("sweep@test.local");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = BuildConnection(cookie, csrf, "http://127.0.0.1:4200", skipNegotiation: true);
        connection.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        await connection.StartAsync();

        await using var db = Factory.Services.GetRequiredService<IDbContextFactory<DashopDbContext>>().CreateDbContext();
        var user = await db.Users.FirstAsync(candidate => candidate.Id == created);
        db.Users.Remove(user);
        await db.SaveChangesAsync();
        await Factory.Services.GetRequiredService<NotificationConnectionValidator>().ValidateOnceAsync(CancellationToken.None);

        var finished = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(closed.Task, finished);
        Assert.Equal(HubConnectionState.Disconnected, connection.State);
    }

    [Fact]
    public async Task ConnectedClient_ClosesWhenTheSweepSeesNoHubRole()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var created = await CreateUserAsync(admin, "guest", ["Operator"]);
        var (cookie, csrf) = await SignInAsync("guest@test.local");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = BuildConnection(cookie, csrf, "http://localhost:4200", skipNegotiation: true);
        connection.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        await connection.StartAsync();

        var updated = await admin.PutAsJsonAsync($"/api/users/{created}", new UpdateUserRequest
        {
            Username = "guest",
            FirstName = "guest",
            LastName = "Test",
            Email = "guest@test.local",
            Roles = ["Guest"],
            Segments = ["All"]
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HubConnectionState.Connected, connection.State);
        await Factory.Services.GetRequiredService<NotificationConnectionValidator>().ValidateOnceAsync(CancellationToken.None);

        var finished = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(closed.Task, finished);
    }

    [Fact]
    public async Task ConnectedClient_StaysOpenWhenTheSweepCannotReachMySql()
    {
        var (cookie, csrf) = await SignInAsync(Factory.AdminEmail);
        await using var connection = BuildConnection(cookie, csrf, "http://localhost:4200", skipNegotiation: true);
        await connection.StartAsync();
        var registry = Factory.Services.GetRequiredService<NotificationConnectionRegistry>();
        var validator = new NotificationConnectionValidator(
            new UnreachableFactory(),
            registry,
            NullLogger<NotificationConnectionValidator>.Instance);

        await validator.ValidateOnceAsync(CancellationToken.None);

        Assert.Equal(HubConnectionState.Connected, connection.State);
        await connection.StopAsync();
    }

    private async Task<string> CreateUserAsync(HttpClient admin, string name, List<string> roles)
    {
        var response = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest
        {
            Username = name,
            FirstName = name,
            LastName = "Test",
            Email = $"{name}@test.local",
            Password = Factory.Password,
            Roles = roles,
            Segments = ["All"]
        });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<UserResponse>();
        return created!.Id;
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

    private HubConnection BuildConnection(string cookie, string csrf, string origin, bool skipNegotiation = false)
    {
        return new HubConnectionBuilder()
            .WithUrl(new Uri(Factory.Server.BaseAddress, NotificationHub.Path.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                options.Headers["Cookie"] = cookie;
                options.Headers["X-CSRF-TOKEN"] = csrf;
                options.Headers["Origin"] = origin;
                options.SkipNegotiation = skipNegotiation;
                options.Transports = HttpTransportType.WebSockets;
                options.WebSocketFactory = (context, cancellationToken) =>
                {
                    var sockets = Factory.Server.CreateWebSocketClient();
                    sockets.ConfigureRequest = request =>
                    {
                        request.Headers["Cookie"] = cookie;
                        request.Headers["Origin"] = origin;
                    };
                    return new ValueTask<WebSocket>(sockets.ConnectAsync(context.Uri, cancellationToken));
                };
            })
            .Build();
    }

    private async Task<HttpResponseMessage> SendUpgradeAsync(string? origin, string? cookie)
    {
        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        client.Timeout = TimeSpan.FromSeconds(5);
        var request = new HttpRequestMessage(HttpMethod.Get, $"{NotificationHub.Path}?id=origin-check");
        request.Headers.TryAddWithoutValidation("Connection", "Upgrade");
        request.Headers.TryAddWithoutValidation("Upgrade", "websocket");
        request.Headers.TryAddWithoutValidation("Sec-WebSocket-Version", "13");
        request.Headers.TryAddWithoutValidation("Sec-WebSocket-Key", Convert.ToBase64String(Guid.NewGuid().ToByteArray()));
        if (!string.IsNullOrEmpty(origin))
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (!string.IsNullOrEmpty(cookie))
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private string AuthCookie(string token)
    {
        var name = Factory.Services.GetRequiredService<IOptions<AuthCookieOptions>>().Value.CookieName;
        return $"{name}={token}";
    }

    private async Task<(string Cookie, string Csrf)> SignInAsync(string email)
    {
        using var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        var jar = new Dictionary<string, string>(StringComparer.Ordinal);

        using var probe = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        var anonymous = await client.SendAsync(probe);
        CaptureCookies(jar, anonymous);
        var csrf = Header(anonymous, "X-CSRF-TOKEN");

        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest
            {
                Email = email,
                Password = Factory.Password,
            }),
        };
        login.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf);
        login.Headers.TryAddWithoutValidation("Cookie", CookieHeader(jar));
        var loggedIn = await client.SendAsync(login);
        loggedIn.EnsureSuccessStatusCode();
        CaptureCookies(jar, loggedIn);

        using var again = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        again.Headers.TryAddWithoutValidation("Cookie", CookieHeader(jar));
        var session = await client.SendAsync(again);
        session.EnsureSuccessStatusCode();
        CaptureCookies(jar, session);
        return (CookieHeader(jar), Header(session, "X-CSRF-TOKEN"));
    }

    private async Task<(string Cookie, string Csrf)> SessionForTokenAsync(string token)
    {
        using var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.TryAddWithoutValidation("Cookie", AuthCookie(token));
        var response = await client.SendAsync(me);
        response.EnsureSuccessStatusCode();
        var jar = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CookieName()] = token,
        };
        CaptureCookies(jar, response);
        return (CookieHeader(jar), Header(response, "X-CSRF-TOKEN"));
    }

    private string CookieName() =>
        Factory.Services.GetRequiredService<IOptions<AuthCookieOptions>>().Value.CookieName;

    private static void CaptureCookies(Dictionary<string, string> jar, HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var value in values)
        {
            var pair = value.Split(';', 2)[0];
            var separator = pair.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            jar[pair[..separator]] = pair[(separator + 1)..];
        }
    }

    private static string CookieHeader(Dictionary<string, string> jar) =>
        string.Join("; ", jar.Select(pair => $"{pair.Key}={pair.Value}"));

    private static string Header(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values));
        var value = values.Single();
        Assert.False(string.IsNullOrWhiteSpace(value));
        return value;
    }

    private static string NegotiateUrl => $"{NotificationHub.Path}/negotiate?negotiateVersion=1";
}
