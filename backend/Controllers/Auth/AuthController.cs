using Dashop.Api.Dtos.Auth;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dashop.Api.Controllers.Auth;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly AuthCookieWriter _cookies;

    public AuthController(AuthService auth, AuthCookieWriter cookies)
    {
        _auth = auth;
        _cookies = cookies;
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType(typeof(CurrentUserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CurrentUserResponse>> Login([FromBody] LoginRequest request)
    {
        var result = await _auth.LoginAsync(request);
        if (result is null)
        {
            return Unauthorized(new ApiErrorResponse { Message = "Invalid email or password." });
        }

        _cookies.Append(HttpContext, result.Token, result.ExpiresAt);
        return Ok(result.User);
    }

    [AllowAnonymous]
    [HttpGet("me")]
    [ProducesResponseType(typeof(CurrentUserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public ActionResult<CurrentUserResponse> Me()
    {
        var user = AuthService.FromPrincipal(User);
        if (user is null)
        {
            return Unauthorized(new ApiErrorResponse { Message = "Authentication required." });
        }

        return Ok(user);
    }

    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public IActionResult Logout()
    {
        _cookies.Delete(HttpContext);
        return NoContent();
    }
}
