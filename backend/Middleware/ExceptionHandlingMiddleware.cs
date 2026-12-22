using System.Text.Json;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Exceptions;
using Dashop.Api.Services.Auth;

namespace Dashop.Api.Middleware;

public class ExceptionHandlingMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ApiException ex)
        {
            if (context.Response.HasStarted)
            {
                throw;
            }

            if (ex.StatusCode == StatusCodes.Status401Unauthorized)
            {
                context.RequestServices.GetRequiredService<AuthCookieWriter>().Delete(context);
            }

            await WriteErrorAsync(context, ex.StatusCode, ex.Message);
        }
        catch (Exception ex) when (IsDatabaseUnavailable(ex))
        {
            _logger.LogError(ex, "MySQL is unavailable");
            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "Database is unavailable.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception");
            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.");
        }
    }

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        return DatabaseAvailability.IsUnavailable(exception);
    }

    private static Task WriteErrorAsync(HttpContext context, int statusCode, string message)
    {
        var setCookies = context.Response.Headers.SetCookie.ToArray();
        context.Response.Clear();
        foreach (var setCookie in setCookies)
        {
            context.Response.Headers.Append("Set-Cookie", setCookie);
        }

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        var payload = JsonSerializer.Serialize(new ApiErrorResponse { Message = message }, JsonOptions);
        return context.Response.WriteAsync(payload);
    }
}
