using Dashop.Api.Dtos.Messages;
using Dashop.Api.Exceptions;
using Dashop.Api.Models;
using Dashop.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Services.Messages;

public class MessagesService(IDbContextFactory<DashopDbContext> contexts)
{
    public async Task<IReadOnlyList<MessageResponse>> GetMessagesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var messages = await db.Messages
            .AsNoTracking()
            .OrderByDescending(message => message.CreatedAt)
            .ToListAsync(cancellationToken);
        return messages.Select(ToResponse).ToList();
    }

    public async Task<MessageResponse> GetMessageByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var message = await db.Messages
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "Message not found.");
        return ToResponse(message);
    }

    public async Task AppendMessageAsync(string text, string type = "info", CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        Add(db, text, type);
        await db.SaveChangesAsync(cancellationToken);
    }

    public static void Add(DashopDbContext db, string text, string type = "info")
    {
        var normalizedType = string.IsNullOrWhiteSpace(type) ? "info" : type.Trim();
        db.Messages.Add(new Message
        {
            Id = $"m-{Guid.NewGuid():N}"[..14],
            Type = normalizedType,
            Text = text,
            CreatedAt = UtcClock.Now(),
        });
    }

    private static MessageResponse ToResponse(Message message) => new()
    {
        Id = message.Id,
        Type = message.Type,
        Text = message.Text,
        CreatedAt = message.CreatedAt,
    };
}
