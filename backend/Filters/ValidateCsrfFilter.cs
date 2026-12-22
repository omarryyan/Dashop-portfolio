using Dashop.Api.Dtos.Common;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Dashop.Api.Filters;

/// <summary>
/// Rejects cookie-authenticated state changes that do not echo the CSRF request token.
/// Runs as an action filter so a missing login still returns 401 from authorization.
/// </summary>
public sealed class ValidateCsrfFilter(IAntiforgery antiforgery) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method)
            || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method)
            || HttpMethods.IsTrace(method))
        {
            await next();
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new BadRequestObjectResult(new ApiErrorResponse { Message = "Invalid CSRF token." });
            return;
        }

        await next();
    }
}
