using Dashop.Api.Dtos.Common;
using Dashop.Api.Dtos.Messages;
using Dashop.Api.Services.Messages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dashop.Api.Controllers.Messages;

[ApiController]
[Authorize]
[Route("api/messages")]
public class MessagesController : ControllerBase
{
    private readonly MessagesService _messages;

    public MessagesController(MessagesService messages)
    {
        _messages = messages;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<MessageResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<MessageResponse>>> GetMessages()
    {
        return Ok(await _messages.GetMessagesAsync());
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MessageResponse>> GetMessage(string id)
    {
        return Ok(await _messages.GetMessageByIdAsync(id));
    }
}
