using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Dashop.Api.Dtos.Auth;
using Dashop.Api.Models;
using Dashop.Api.Options.Auth;
using Dashop.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Dashop.Api.Services.Auth;

public class AuthService
{
    public const string PlaceholderPrefix = "PENDING_PHASE2_HASH:";

    private readonly IDbContextFactory<DashopDbContext> _contexts;
    private readonly PasswordService _passwords;
    private readonly JwtOptions _jwt;

    public AuthService(
        IDbContextFactory<DashopDbContext> contexts,
        PasswordService passwords,
        IOptions<JwtOptions> jwtOptions)
    {
        _contexts = contexts;
        _passwords = passwords;
        _jwt = jwtOptions.Value;
    }

    public async Task EnsureSeedPasswordsHashedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _contexts.CreateDbContextAsync(cancellationToken);
        var pending = await db.Users
            .Where(user => user.PasswordHash.StartsWith(PlaceholderPrefix))
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return;
        }

        foreach (var user in pending)
        {
            var plaintext = user.PasswordHash[PlaceholderPrefix.Length..];
            user.PasswordHash = _passwords.Hash(plaintext);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<LoginResult?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var email = request.Email.Trim();
        await using var db = await _contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users
            .AsNoTracking()
            .Include(candidate => candidate.Roles)
            .FirstOrDefaultAsync(candidate => candidate.Email == email, cancellationToken);

        if (user is null || !_passwords.Verify(user, request.Password))
        {
            return null;
        }

        var expiresAt = DateTime.UtcNow.AddMinutes(_jwt.ExpiresMinutes);
        var token = CreateToken(user, expiresAt);
        return new LoginResult(token, expiresAt, ToCurrentUser(user));
    }

    public static CurrentUserResponse? FromPrincipal(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var roles = principal.FindAll(ClaimTypes.Role)
            .Select(claim => claim.Value)
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Distinct()
            .ToList();
        var username = principal.FindFirst(JwtRegisteredClaimNames.UniqueName)?.Value ?? string.Empty;
        var displayName = principal.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = username;
        }

        var email = principal.FindFirst(ClaimTypes.Email)?.Value
            ?? principal.FindFirst(JwtRegisteredClaimNames.Email)?.Value
            ?? string.Empty;
        var id = UserId(principal) ?? string.Empty;

        return new CurrentUserResponse
        {
            Id = id,
            Username = username,
            Email = email,
            DisplayName = displayName,
            Roles = roles,
            CanReleaseStations = roles.Any(role => role is "Admin" or "Operator"),
        };
    }

    public static string? UserId(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var id = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        return string.IsNullOrWhiteSpace(id) ? null : id;
    }

    public static void ApplyDatabaseUser(ClaimsPrincipal principal, User user)
    {
        var identity = principal.Identities.FirstOrDefault(candidate => candidate.IsAuthenticated);
        if (identity is null)
        {
            return;
        }

        foreach (var claim in identity.FindAll(claim => claim.Type is ClaimTypes.Role or "role").ToList())
        {
            identity.RemoveClaim(claim);
        }

        foreach (var role in user.Roles.OrderBy(role => role.SortOrder))
        {
            if (!string.IsNullOrWhiteSpace(role.RoleName))
            {
                identity.AddClaim(new Claim(ClaimTypes.Role, role.RoleName));
            }
        }

        var displayName = $"{user.FirstName} {user.LastName}".Trim();
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = user.Username;
        }

        ReplaceClaim(identity, ClaimTypes.Name, displayName);
        ReplaceClaim(identity, JwtRegisteredClaimNames.UniqueName, user.Username);
        ReplaceClaim(identity, ClaimTypes.Email, user.Email);
        ReplaceClaim(identity, JwtRegisteredClaimNames.Email, user.Email);
    }

    private static void ReplaceClaim(ClaimsIdentity identity, string type, string value)
    {
        foreach (var claim in identity.FindAll(type).ToList())
        {
            identity.RemoveClaim(claim);
        }

        identity.AddClaim(new Claim(type, value));
    }

    private static CurrentUserResponse ToCurrentUser(User user)
    {
        var displayName = $"{user.FirstName} {user.LastName}".Trim();
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = user.Username;
        }

        var roles = user.Roles
            .OrderBy(role => role.SortOrder)
            .Select(role => role.RoleName)
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .ToList();
        return new CurrentUserResponse
        {
            Id = user.Id,
            Username = user.Username,
            Email = user.Email,
            DisplayName = displayName,
            Roles = roles,
            CanReleaseStations = roles.Any(role => role is "Admin" or "Operator"),
        };
    }

    private string CreateToken(User user, DateTime expiresAt)
    {
        if (string.IsNullOrWhiteSpace(_jwt.Key) || _jwt.Key.Length < 32)
        {
            throw new InvalidOperationException("Jwt:Key must be at least 32 characters.");
        }

        var displayName = $"{user.FirstName} {user.LastName}".Trim();
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = user.Username;
        }

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.UniqueName, user.Username),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, displayName)
        };

        foreach (var role in user.Roles.OrderBy(item => item.SortOrder))
        {
            claims.Add(new Claim(ClaimTypes.Role, role.RoleName));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: expiresAt,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

public sealed record LoginResult(string Token, DateTime ExpiresAt, CurrentUserResponse User);
