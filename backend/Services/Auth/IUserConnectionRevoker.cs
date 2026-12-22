namespace Dashop.Api.Services.Auth;

public interface IUserConnectionRevoker
{
    Task RevokeAsync(string userId, CancellationToken cancellationToken = default);
}
