using System.Text.Json;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Models;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Middleware;

/// <summary>
/// Loads the authenticated user from MySQL and replaces the JWT snapshot
/// before authorization. A missing user is 401. A database outage is left
/// for the exception middleware as 503.
/// </summary>
public sealed class ActiveUserMiddleware(RequestDelegate next)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task InvokeAsync(
        HttpContext context,
        IDbContextFactory<DashopDbContext> contexts,
        AuthCookieWriter cookies)
    {
        if (SkipsUserCheck(context))
        {
            await next(context);
            return;
        }

        var userId = AuthService.UserId(context.User);
        if (string.IsNullOrEmpty(userId))
        {
            await RejectAsync(context, cookies);
            return;
        }

        await using var db = await contexts.CreateDbContextAsync(context.RequestAborted);
        var user = await db.Users
            .AsNoTracking()
            .Include(candidate => candidate.Roles)
            .FirstOrDefaultAsync(candidate => candidate.Id == userId, context.RequestAborted);
        if (user is null)
        {
            await RejectAsync(context, cookies);
            return;
        }

        AuthService.ApplyDatabaseUser(context.User, user);
        await next(context);
    }

    internal static bool SkipsUserCheck(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return true;
        }

        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return false;
        }

        return context.Request.Path.StartsWithSegments("/api/auth/login")
            || context.Request.Path.StartsWithSegments("/api/auth/logout");
    }

    private static async Task RejectAsync(HttpContext context, AuthCookieWriter cookies)
    {
        cookies.Delete(context);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        var payload = JsonSerializer.Serialize(
            new ApiErrorResponse { Message = "Authentication required." },
            JsonOptions);
        await context.Response.WriteAsync(payload);
    }
}
