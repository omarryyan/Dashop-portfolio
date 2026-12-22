using Dashop.Api.Exceptions;
using Dashop.Api.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Tests.Messages;

public sealed class MessagesServiceTests : IAsyncLifetime
{
    private readonly ServiceDb _db = new();

    public Task InitializeAsync() => _db.InitializeAsync();

    public Task DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task GetMessages_ReturnsNewestFirst()
    {
        await using (var db = _db.Open())
        {
            db.Messages.AddRange(
                new Message { Id = "m-1", Type = "info", Text = "old", CreatedAt = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc) },
                new Message { Id = "m-2", Type = "info", Text = "new", CreatedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc) });
            await db.SaveChangesAsync();
        }

        var result = await _db.Messages.GetMessagesAsync();

        Assert.Equal(["new", "old"], result.Select(message => message.Text));
    }

    [Fact]
    public async Task AppendMessage_PrependsWithInfoType()
    {
        await _db.Messages.AppendMessageAsync("1 Station released");

        await using var db = _db.Open();
        var stored = Assert.Single(await db.Messages.ToListAsync());
        Assert.Equal("info", stored.Type);
        Assert.Equal("1 Station released", stored.Text);
        Assert.NotEqual(default, stored.CreatedAt);
        Assert.Equal("1 Station released", Assert.Single(await _db.Messages.GetMessagesAsync()).Text);
    }

    [Fact]
    public async Task AppendMessage_ConcurrentRequests_RetainsAllMessages()
    {
        const int count = 30;
        var tasks = Enumerable.Range(1, count)
            .Select(i => _db.Messages.AppendMessageAsync($"Message {i}"))
            .ToArray();

        await Task.WhenAll(tasks);

        await using var db = _db.Open();
        Assert.Equal(count, await db.Messages.CountAsync());
    }

    [Fact]
    public async Task GetMessageById_ReturnsTheEntry()
    {
        await _db.Messages.AppendMessageAsync("Board line");
        await using var db = _db.Open();
        var id = Assert.Single(await db.Messages.Select(message => message.Id).ToListAsync());

        var message = await _db.Messages.GetMessageByIdAsync(id);

        Assert.Equal("Board line", message.Text);
        Assert.Equal("info", message.Type);
    }

    [Fact]
    public async Task GetMessageById_Missing_Throws404()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _db.Messages.GetMessageByIdAsync("m-missing"));
        Assert.Equal(StatusCodes.Status404NotFound, ex.StatusCode);
    }
}
