using Dashop.Api.Dtos.Users;
using Dashop.Api.Exceptions;
using Dashop.Api.Services.Auth;
using Dashop.Api.Services.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Tests.Users;

public sealed class UsersServiceTests : IAsyncLifetime
{
    private readonly ServiceDb _db = new();
    private readonly RecordingRevoker _revoker = new();
    private UsersService _users = null!;

    public async Task InitializeAsync()
    {
        await _db.InitializeAsync();
        _users = new UsersService(_db.Factory, _db.Passwords, _revoker);
        await using var db = _db.Open();
        db.Users.Add(TestData.MakeUser(_db.Passwords, "u-1", "alice", "alice@example.com", "Secret123@", ["Admin"]));
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task CreateUser_Valid_CreatesAndMessages()
    {
        var created = await _users.CreateUserAsync(NewCreateRequest("bob", "bob@example.com"));

        Assert.NotEqual("u-1", created.Id);
        Assert.Equal("bob", created.Username);
        Assert.Equal("bob@example.com", created.Email);
        await using var db = _db.Open();
        Assert.Equal("User bob created", Assert.Single(await db.Messages.ToListAsync()).Text);
    }

    [Fact]
    public async Task CreateUser_DuplicateUsername_Throws409()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.CreateUserAsync(NewCreateRequest("alice", "other@example.com")));
        Assert.Equal(StatusCodes.Status409Conflict, ex.StatusCode);
    }

    [Fact]
    public async Task CreateUser_DuplicateEmail_Throws409()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.CreateUserAsync(NewCreateRequest("bob", "alice@example.com")));
        Assert.Equal(StatusCodes.Status409Conflict, ex.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_DuplicateEmail_Throws409()
    {
        await _users.CreateUserAsync(NewCreateRequest("bob", "bob@example.com"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.UpdateUserAsync("u-1", new UpdateUserRequest
        {
            Username = "alice",
            FirstName = "Alice",
            LastName = "Test",
            Email = "bob@example.com",
            Roles = ["Admin"],
            Segments = ["All"]
        }, "u-1"));

        Assert.Equal(StatusCodes.Status409Conflict, ex.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_ReplacesRolesInOrder()
    {
        var updated = await _users.UpdateUserAsync("u-1", new UpdateUserRequest
        {
            Username = "alice",
            FirstName = "Alice",
            LastName = "Test",
            Email = "alice@example.com",
            Roles = ["Viewer", "Admin"],
            Segments = ["Science", "Arts"]
        }, "u-1");

        Assert.Equal(["Viewer", "Admin"], updated.Roles);
        Assert.Equal(["Science", "Arts"], updated.Segments);
    }

    [Fact]
    public async Task UpdateUser_Missing_Throws404()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.UpdateUserAsync("u-missing", new UpdateUserRequest
        {
            Username = "x",
            FirstName = "X",
            LastName = "Test",
            Email = "x@example.com",
            Roles = ["Viewer"],
            Segments = ["All"]
        }, "u-1"));

        Assert.Equal(StatusCodes.Status404NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_RemovingOwnAdmin_Throws403()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.UpdateUserAsync("u-1", new UpdateUserRequest
        {
            Username = "alice",
            FirstName = "Alice",
            LastName = "Test",
            Email = "alice@example.com",
            Roles = ["Viewer"],
            Segments = ["All"]
        }, "u-1"));

        Assert.Equal(StatusCodes.Status403Forbidden, ex.StatusCode);
        Assert.Equal("You cannot remove your own Admin role.", ex.Message);
        await using var db = _db.Open();
        var roles = await db.UserRoles.Where(role => role.UserId == "u-1").Select(role => role.RoleName).ToListAsync();
        Assert.Equal(["Admin"], roles);
    }

    [Fact]
    public async Task DeleteUser_Self_Throws403()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.DeleteUserAsync("u-1", "u-1"));

        Assert.Equal(StatusCodes.Status403Forbidden, ex.StatusCode);
        Assert.Equal("You cannot delete your own account.", ex.Message);
        Assert.Empty(_revoker.Revoked);
    }

    [Fact]
    public async Task DeleteUser_Missing_Throws404()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _users.DeleteUserAsync("u-missing", "u-1"));
        Assert.Equal(StatusCodes.Status404NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_Valid_RemovesAndMessages()
    {
        var created = await _users.CreateUserAsync(NewCreateRequest("bob", "bob@example.com"));
        await _users.DeleteUserAsync(created.Id, "u-1");

        await using var db = _db.Open();
        Assert.Equal(["u-1"], await db.Users.Select(user => user.Id).ToListAsync());
        Assert.Equal("User bob removed", (await db.Messages.OrderBy(message => message.CreatedAt).ToListAsync())[^1].Text);
        Assert.Equal([created.Id], _revoker.Revoked);
    }

    [Fact]
    public async Task DeleteUser_ParallelAdmins_LeavesOneAdmin()
    {
        var second = await _users.CreateUserAsync(new CreateUserRequest
        {
            Username = "bob",
            FirstName = "Bob",
            LastName = "Test",
            Email = "bob@example.com",
            Password = "Secret123@",
            Roles = ["Admin"],
            Segments = ["All"]
        });

        var first = Capture(() => _users.DeleteUserAsync(second.Id, "u-1"));
        var other = Capture(() => _users.DeleteUserAsync("u-1", second.Id));
        var results = await Task.WhenAll(first, other);

        Assert.Equal(1, results.Count(status => status == StatusCodes.Status204NoContent));
        Assert.All(
            results.Where(status => status != StatusCodes.Status204NoContent),
            status => Assert.Contains(status, new[] { StatusCodes.Status401Unauthorized, StatusCodes.Status403Forbidden, StatusCodes.Status409Conflict }));
        await using var db = _db.Open();
        Assert.Equal(1, await db.UserRoles.CountAsync(role => role.RoleName == "Admin"));
    }

    [Fact]
    public void RemainingAdmins_DropsTheRemovedAdmin()
    {
        Assert.Equal(["u-1"], UsersService.RemainingAdmins(["u-1", "u-2"], "u-2", targetRemainsAdmin: false));
        Assert.Empty(UsersService.RemainingAdmins(["u-1"], "u-1", targetRemainsAdmin: false));
    }

    [Fact]
    public async Task GetUsers_Search_FiltersByUsernameEmailAndRoles()
    {
        await _users.CreateUserAsync(NewCreateRequest("bob", "bob@example.com"));

        Assert.Single(await _users.GetUsersAsync("bob", null, null));
        Assert.Single(await _users.GetUsersAsync("alice@example", null, null));
        Assert.Single(await _users.GetUsersAsync("admin", null, null));
    }

    [Fact]
    public async Task CreateUser_ConcurrentRequests_RetainsAllUsersAndMessages()
    {
        const int count = 20;
        var tasks = Enumerable.Range(1, count)
            .Select(i => _users.CreateUserAsync(NewCreateRequest($"user{i:D2}", $"user{i:D2}@example.com")))
            .ToArray();

        await Task.WhenAll(tasks);

        await using var db = _db.Open();
        Assert.Equal(1 + count, await db.Users.CountAsync());
        Assert.Equal(count, await db.Messages.CountAsync());
    }

    private static CreateUserRequest NewCreateRequest(string username, string email) => new()
    {
        Username = username,
        FirstName = username,
        LastName = "Test",
        Email = email,
        Password = "Secret123@",
        Roles = ["Viewer"],
        Segments = ["All"]
    };

    private static async Task<int> Capture(Func<Task> action)
    {
        try
        {
            await action();
            return StatusCodes.Status204NoContent;
        }
        catch (ApiException ex)
        {
            return ex.StatusCode;
        }
    }

    private sealed class RecordingRevoker : IUserConnectionRevoker
    {
        public List<string> Revoked { get; } = [];

        public Task RevokeAsync(string userId, CancellationToken cancellationToken = default)
        {
            Revoked.Add(userId);
            return Task.CompletedTask;
        }
    }
}
