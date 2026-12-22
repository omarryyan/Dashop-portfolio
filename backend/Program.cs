using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Filters;
using Dashop.Api.Hubs.Notifications;
using Dashop.Api.Middleware;
using Dashop.Api.Options.Auth;
using Dashop.Api.Options.Database;
using Dashop.Api.Options.Notifications;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Dashop.Api.Services.Messages;
using Dashop.Api.Services.Notifications;
using Dashop.Api.Services.Stations;
using Dashop.Api.Services.Users;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("Jwt configuration section is missing.");

if (string.IsNullOrWhiteSpace(jwt.Key) || jwt.Key.Length < 32)
{
    throw new InvalidOperationException("Jwt:Key must be configured and at least 32 characters.");
}

builder.Services.Configure<AuthCookieOptions>(builder.Configuration.GetSection(AuthCookieOptions.SectionName));
var authCookies = builder.Configuration.GetSection(AuthCookieOptions.SectionName).Get<AuthCookieOptions>()
    ?? new AuthCookieOptions();
if (string.IsNullOrWhiteSpace(authCookies.CookieName))
{
    throw new InvalidOperationException("Auth:CookieName is required.");
}

var sameSite = AuthCookieWriter.ParseSameSite(authCookies.SameSite);
var cookiePath = string.IsNullOrWhiteSpace(authCookies.CookiePath) ? "/api" : authCookies.CookiePath;
var csrfHeaderName = string.IsNullOrWhiteSpace(authCookies.CsrfHeaderName) ? "X-CSRF-TOKEN" : authCookies.CsrfHeaderName;
var csrfCookieName = string.IsNullOrWhiteSpace(authCookies.CsrfCookieName) ? "dashop_csrf" : authCookies.CsrfCookieName;

// Set only in Compose. The named volume keeps these keys, so a recreated API
// still accepts the CSRF cookie. Local `dotnet run` keeps the framework default.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    Directory.CreateDirectory(keysPath);
    builder.Services.AddDataProtection()
        .SetApplicationName("Dashop")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = csrfHeaderName;
    options.Cookie.Name = csrfCookieName;
    options.Cookie.HttpOnly = true;
    options.Cookie.Path = cookiePath;
    options.Cookie.SameSite = sameSite;
    // Always rejects a non-HTTPS request before the CSRF cookie can be issued.
    // Nginx forwards plain HTTP, so the cookie is Secure only when the request is HTTPS.
    // SameSite=None still requires Secure. The auth cookie keeps its own rule.
    options.Cookie.SecurePolicy = sameSite == SameSiteMode.None
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
});

builder.Services.AddControllers(options =>
{
    options.Filters.Add<ValidateCsrfFilter>();
});
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var message = context.ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? e.Exception?.Message : e.ErrorMessage)
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))
            ?? "Validation failed.";

        return new BadRequestObjectResult(new ApiErrorResponse { Message = message! });
    };
});

builder.Services.AddOpenApi();
var redisConnectionString = builder.Configuration["Notifications:RedisConnectionString"];
var signalr = builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        // Same camelCase contract as the notification JSON API. Severity stays a string.
        options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });
// Pub/sub for live toasts. The notification list keeps its own connection and key.
// An empty connection string leaves SignalR in-process. Tests clear the string.
if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    signalr.AddStackExchangeRedis(redisConnectionString, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("DashopSignalR");
        options.Configuration.AbortOnConnectFail = false;
        options.Configuration.ConnectTimeout = 5000;
        options.Configuration.SyncTimeout = 5000;
        options.Configuration.AsyncTimeout = 5000;
    });
}
builder.Services.Configure<NotificationOptions>(builder.Configuration.GetSection(NotificationOptions.SectionName));
builder.Services.AddSingleton<INotificationProducer, KafkaNotificationProducer>();
builder.Services.AddSingleton<INotificationStore, RedisNotificationStore>();
builder.Services.AddSingleton<ILiveNotificationPublisher, SignalRLiveNotificationPublisher>();
builder.Services.AddHostedService<NotificationConsumer>();

var dashopConnectionString = builder.Configuration.GetConnectionString("Dashop");
if (string.IsNullOrWhiteSpace(dashopConnectionString))
{
    throw new InvalidOperationException("ConnectionStrings:Dashop is required.");
}

builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection(DatabaseOptions.SectionName));
builder.Services.AddDbContextFactory<DashopDbContext>(options =>
    options.UseMySql(dashopConnectionString, DashopDbContext.ServerVersion));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<AuthCookieWriter>();
builder.Services.AddSingleton<NotificationConnectionRegistry>();
builder.Services.AddSingleton<NotificationAccess>();
builder.Services.AddSingleton<SessionRevocationBus>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SessionRevocationBus>());
builder.Services.AddSingleton<IUserConnectionRevoker, UserConnectionRevoker>();
builder.Services.AddSingleton<NotificationConnectionValidator>();
builder.Services.AddHostedService<NotificationConnectionSweep>();
builder.Services.AddSingleton<MessagesService>();
builder.Services.AddSingleton<UsersService>();
builder.Services.AddSingleton<StationsService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.Name,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        options.MapInboundClaims = false;

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // The cookie is the only credential. A bearer header is ignored.
                context.Request.Headers.Remove("Authorization");
                var cookies = context.HttpContext.RequestServices.GetRequiredService<AuthCookieWriter>();
                var token = cookies.Read(context.Request);
                if (!string.IsNullOrWhiteSpace(token))
                {
                    context.Token = token;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = context =>
            {
                // CloseOnAuthenticationExpiration closes the hub when this timestamp passes.
                var expires = context.SecurityToken.ValidTo;
                if (expires > DateTime.MinValue)
                {
                    context.Properties.ExpiresUtc = new DateTimeOffset(DateTime.SpecifyKind(expires, DateTimeKind.Utc));
                }

                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                var cookies = context.HttpContext.RequestServices.GetRequiredService<AuthCookieWriter>();
                if (cookies.Read(context.Request) is not null)
                {
                    cookies.Delete(context.HttpContext);
                }

                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(SerializeError("Authentication required."));
            },
            OnForbidden = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(SerializeError("You do not have permission to perform this action."));
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
if (corsOrigins.Length == 0 && builder.Environment.IsDevelopment())
{
    corsOrigins = ["http://localhost:4200", "http://127.0.0.1:4200"];
}

if (corsOrigins.Any(origin => string.IsNullOrWhiteSpace(origin) || origin.Trim() == "*"))
{
    throw new InvalidOperationException(
        "Cors:Origins must list explicit origins. Wildcard origins cannot be used with credentials.");
}

if (corsOrigins.Length > 0)
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("FrontendCors", policy =>
        {
            policy.WithOrigins(corsOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
                .WithExposedHeaders(csrfHeaderName);
        });
    });
}

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo { Title = "DASHOP API", Version = "v1" });
    });
}

var app = builder.Build();

var replicaName = Environment.MachineName;
app.Logger.LogInformation("API replica {Replica} is serving requests.", replicaName);
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Dashop-Replica"] = replicaName;
        return Task.CompletedTask;
    });
    await next();
});

app.UseMiddleware<ExceptionHandlingMiddleware>();

await app.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync(app.Lifetime.ApplicationStopping);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "DASHOP API");
    });
}

app.UseHttpsRedirection();

if (corsOrigins.Length > 0)
{
    app.UseCors("FrontendCors");
}

app.UseAuthentication();

app.Use(async (context, next) =>
{
    // The request token is bound to the current user, so it is issued only after
    // authentication and only for safe methods. Login and logout refresh it with
    // a following GET /api/auth/me.
    var method = context.Request.Method;
    if ((HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
        && !NotificationHubOrigin.IsWebSocketUpgrade(context.Request))
    {
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        var tokens = antiforgery.GetAndStoreTokens(context);
        if (!string.IsNullOrEmpty(tokens.RequestToken))
        {
            context.Response.Headers[csrfHeaderName] = tokens.RequestToken;
        }
    }

    await next();
});

app.UseMiddleware<ActiveUserMiddleware>();

app.UseAuthorization();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments(NotificationHub.Path))
    {
        if (!NotificationHubOrigin.IsAllowed(context.Request, corsOrigins))
        {
            var origin = context.Request.Headers.Origin.ToString();
            app.Logger.LogWarning(
                "Rejected a notification WebSocket from origin {Origin}.",
                string.IsNullOrWhiteSpace(origin) ? "(missing)" : origin);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(SerializeError("This origin is not allowed to open a notification connection."));
            return;
        }

        if (context.User.Identity?.IsAuthenticated == true
            && NotificationHubOrigin.AuthenticationExpired(context))
        {
            var cookies = context.RequestServices.GetRequiredService<AuthCookieWriter>();
            if (cookies.Read(context.Request) is not null)
            {
                cookies.Delete(context);
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(SerializeError("Authentication required."));
            return;
        }

        if (NotificationHubOrigin.IsNegotiatePost(context.Request)
            && context.User.Identity?.IsAuthenticated == true)
        {
            try
            {
                var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(SerializeError("Invalid CSRF token."));
                return;
            }
        }
    }

    await next();
});

app.MapGet("/api/instance", () => new { replica = replicaName }).AllowAnonymous();
app.MapControllers();

var notificationsHub = app.MapHub<NotificationHub>(NotificationHub.Path, options =>
{
    options.CloseOnAuthenticationExpiration = true;
});
if (corsOrigins.Length > 0)
{
    notificationsHub.RequireCors("FrontendCors");
}

app.Run();

static string SerializeError(string message) =>
    JsonSerializer.Serialize(
        new ApiErrorResponse { Message = message },
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
