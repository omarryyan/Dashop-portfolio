using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Exceptions;
using Dashop.Api.Services.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dashop.Api.Controllers.Notifications;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/notifications")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationProducer _producer;
    private readonly INotificationStore _store;
    private readonly ILogger<NotificationsController> _logger;

    public NotificationsController(
        INotificationProducer producer,
        INotificationStore store,
        ILogger<NotificationsController> logger)
    {
        _producer = producer;
        _store = store;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<NotificationMessage>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<IReadOnlyList<NotificationMessage>>> GetLatest(CancellationToken cancellationToken)
    {
        try
        {
            var notifications = await _store.GetLatestAsync(cancellationToken);
            return Ok(notifications);
        }
        catch (ApiException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read notifications");
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponse { Message = "Notifications are unavailable." });
        }
    }

    [HttpPost]
    [ProducesResponseType(typeof(NotificationMessage), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<NotificationMessage>> Publish(
        [FromBody] CreateNotificationRequest request,
        CancellationToken cancellationToken)
    {
        var sentBy = SenderName(User);
        if (string.IsNullOrWhiteSpace(sentBy))
        {
            return Unauthorized(new ApiErrorResponse { Message = "Authentication required." });
        }

        var notification = new NotificationMessage
        {
            Id = Guid.NewGuid().ToString(),
            Title = request.Title,
            Body = request.Body,
            Severity = request.Severity,
            CreatedAt = DateTime.UtcNow,
            SentBy = sentBy
        };

        try
        {
            await _producer.ProduceAsync(notification, cancellationToken);
        }
        catch (ApiException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish notification {NotificationId}", notification.Id);
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponse { Message = "Notifications are unavailable." });
        }

        return Accepted(notification);
    }

    /// <summary>
    /// Username from the unique_name claim. Inbound claim mapping is off, so that
    /// claim stays distinct from the display name stored as <see cref="ClaimTypes.Name"/>.
    /// </summary>
    internal static string? SenderName(ClaimsPrincipal user)
    {
        var unique = user.FindFirst(JwtRegisteredClaimNames.UniqueName)?.Value;
        if (!string.IsNullOrWhiteSpace(unique))
        {
            return unique;
        }

        return user.FindAll(ClaimTypes.Name)
            .Select(claim => claim.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }
}
