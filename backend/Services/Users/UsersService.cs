using System.Data;
using Dashop.Api.Dtos.Users;
using Dashop.Api.Exceptions;
using Dashop.Api.Models;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Dashop.Api.Services.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Dashop.Api.Services.Users;

public class UsersService(
    IDbContextFactory<DashopDbContext> contexts,
    PasswordService passwords,
    IUserConnectionRevoker revoker)
{
    public async Task<IReadOnlyList<UserResponse>> GetUsersAsync(
        string? search,
        string? sortBy,
        string? sortDir,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var users = await db.Users
            .AsNoTracking()
            .Include(user => user.Roles)
            .Include(user => user.Segments)
            .ToListAsync(cancellationToken);

        IEnumerable<User> filtered = users;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = users.Where(user =>
                Contains(user.Username, term)
                || Contains(user.FirstName, term)
                || Contains(user.LastName, term)
                || Contains(user.Email, term)
                || user.Roles.Any(role => Contains(role.RoleName, term))
                || user.Segments.Any(segment => Contains(segment.SegmentName, term)));
        }

        return ApplySort(filtered, sortBy, sortDir).Select(ToResponse).ToList();
    }

    public async Task<UserResponse> GetUserByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users
            .AsNoTracking()
            .Include(candidate => candidate.Roles)
            .Include(candidate => candidate.Segments)
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "User not found.");
        return ToResponse(user);
    }

    public async Task<UserResponse> CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim();
        var passwordHash = passwords.Hash(request.Password);
        var roles = NormalizeList(request.Roles);
        var segments = NormalizeList(request.Segments);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureUniqueAsync(db, username, email, excludingId: null, cancellationToken);

        var user = new User
        {
            Id = $"u-{Guid.NewGuid():N}"[..14],
            Username = username,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            Email = email,
            PasswordHash = passwordHash,
        };
        user.ReplaceRoles(roles);
        user.ReplaceSegments(segments);
        db.Users.Add(user);
        MessagesService.Add(db, $"User {user.Username} created");
        await DuplicateKey.SaveAsync(db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(user);
    }

    public async Task<UserResponse> UpdateUserAsync(
        string id,
        UpdateUserRequest request,
        string callerId,
        CancellationToken cancellationToken = default)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim();
        var roles = NormalizeList(request.Roles);
        var segments = NormalizeList(request.Segments);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var adminIds = await LockAdminsAsync(db, cancellationToken);
        await LockUsersAsync(db, LockOrder(id, callerId), cancellationToken);
        await EnsureCallerIsAdminAsync(db, callerId, adminIds, cancellationToken);
        var user = await db.Users
            .Include(candidate => candidate.Roles)
            .Include(candidate => candidate.Segments)
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "User not found.");

        if (string.Equals(id, callerId, StringComparison.Ordinal) && !roles.Contains("Admin"))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "You cannot remove your own Admin role.");
        }

        if (RemainingAdmins(adminIds, id, roles.Contains("Admin")).Count == 0)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "At least one Admin must remain.");
        }

        await EnsureUniqueAsync(db, username, email, excludingId: id, cancellationToken);
        user.Username = username;
        user.FirstName = request.FirstName.Trim();
        user.LastName = request.LastName.Trim();
        user.Email = email;
        db.UserRoles.RemoveRange(user.Roles.ToList());
        db.UserSegments.RemoveRange(user.Segments.ToList());
        user.Roles.Clear();
        user.Segments.Clear();
        await db.SaveChangesAsync(cancellationToken);
        user.ReplaceRoles(roles);
        user.ReplaceSegments(segments);
        MessagesService.Add(db, $"User {user.Username} updated");
        await DuplicateKey.SaveAsync(db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(user);
    }

    public async Task DeleteUserAsync(string id, string callerId, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var adminIds = await LockAdminsAsync(db, cancellationToken);
        await LockUsersAsync(db, LockOrder(id, callerId), cancellationToken);
        await EnsureCallerIsAdminAsync(db, callerId, adminIds, cancellationToken);
        if (string.Equals(id, callerId, StringComparison.Ordinal))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "You cannot delete your own account.");
        }

        var user = await db.Users.FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "User not found.");
        if (RemainingAdmins(adminIds, id, targetRemainsAdmin: false).Count == 0)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "At least one Admin must remain.");
        }

        var username = user.Username;
        db.Users.Remove(user);
        MessagesService.Add(db, $"User {username} removed");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await revoker.RevokeAsync(id, cancellationToken);
    }

    /// <summary>
    /// Admin role rows first, ordered by user id, then the caller and target user rows
    /// in the same order. Both replicas take these locks the same way.
    /// </summary>
    private static async Task<List<string>> LockAdminsAsync(DashopDbContext db, CancellationToken cancellationToken)
    {
        return await ReadStringsAsync(
            db,
            "SELECT user_id FROM user_roles WHERE role_name = 'Admin' ORDER BY user_id FOR UPDATE",
            cancellationToken);
    }

    private static async Task LockUsersAsync(
        DashopDbContext db,
        IReadOnlyList<string> userIds,
        CancellationToken cancellationToken)
    {
        foreach (var userId in userIds)
        {
            await ReadStringsAsync(
                db,
                "SELECT id FROM users WHERE id = @id FOR UPDATE",
                cancellationToken,
                userId);
        }
    }

    private static IReadOnlyList<string> LockOrder(string targetId, string callerId)
    {
        if (string.IsNullOrWhiteSpace(callerId))
        {
            throw new ApiException(StatusCodes.Status401Unauthorized, "Authentication required.");
        }

        if (string.Equals(targetId, callerId, StringComparison.Ordinal))
        {
            return [targetId];
        }

        return string.CompareOrdinal(callerId, targetId) < 0
            ? [callerId, targetId]
            : [targetId, callerId];
    }

    private static async Task EnsureCallerIsAdminAsync(
        DashopDbContext db,
        string callerId,
        IReadOnlyCollection<string> adminIds,
        CancellationToken cancellationToken)
    {
        if (adminIds.Contains(callerId))
        {
            return;
        }

        var exists = await db.Users.AsNoTracking().AnyAsync(user => user.Id == callerId, cancellationToken);
        if (!exists)
        {
            throw new ApiException(StatusCodes.Status401Unauthorized, "Authentication required.");
        }

        throw new ApiException(
            StatusCodes.Status403Forbidden,
            "You do not have permission to perform this action.");
    }

    internal static HashSet<string> RemainingAdmins(
        IEnumerable<string> adminIds,
        string targetId,
        bool targetRemainsAdmin)
    {
        var remaining = adminIds.ToHashSet(StringComparer.Ordinal);
        if (targetRemainsAdmin)
        {
            remaining.Add(targetId);
        }
        else
        {
            remaining.Remove(targetId);
        }

        return remaining;
    }

    private static async Task<List<string>> ReadStringsAsync(
        DashopDbContext db,
        string sql,
        CancellationToken cancellationToken,
        string? id = null)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        if (id is not null)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "id";
            parameter.Value = id;
            command.Parameters.Add(parameter);
        }

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(0))
            {
                values.Add(reader.GetString(0));
            }
        }

        return values;
    }

    private static async Task EnsureUniqueAsync(
        DashopDbContext db,
        string username,
        string email,
        string? excludingId,
        CancellationToken cancellationToken)
    {
        var usernameTaken = excludingId is null
            ? await db.Users.AnyAsync(user => user.Username == username, cancellationToken)
            : await db.Users.AnyAsync(user => user.Id != excludingId && user.Username == username, cancellationToken);
        if (usernameTaken)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Username is already in use.");
        }

        var emailTaken = excludingId is null
            ? await db.Users.AnyAsync(user => user.Email == email, cancellationToken)
            : await db.Users.AnyAsync(user => user.Id != excludingId && user.Email == email, cancellationToken);
        if (emailTaken)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Email is already in use.");
        }
    }

    private static IEnumerable<User> ApplySort(IEnumerable<User> users, string? sortBy, string? sortDir)
    {
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        return (sortBy?.Trim().ToLowerInvariant()) switch
        {
            "firstname" => Order(users, user => user.FirstName, descending),
            "lastname" => Order(users, user => user.LastName, descending),
            "email" => Order(users, user => user.Email, descending),
            "username" or _ => Order(users, user => user.Username, descending)
        };
    }

    private static IEnumerable<User> Order<TKey>(IEnumerable<User> users, Func<User, TKey> key, bool descending) =>
        descending ? users.OrderByDescending(key) : users.OrderBy(key);

    private static bool Contains(string value, string term) =>
        value.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static List<string> NormalizeList(IEnumerable<string> values) =>
        values.Select(value => value.Trim()).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static UserResponse ToResponse(User user) => new()
    {
        Id = user.Id,
        Username = user.Username,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Email = user.Email,
        Roles = user.Roles.OrderBy(role => role.SortOrder).Select(role => role.RoleName).ToList(),
        Segments = user.Segments.OrderBy(segment => segment.SortOrder).Select(segment => segment.SegmentName).ToList(),
    };
}
