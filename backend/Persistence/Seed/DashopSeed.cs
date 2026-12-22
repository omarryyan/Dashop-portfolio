using Dashop.Api.Models;

namespace Dashop.Api.Persistence.Seed;

internal sealed record SeedUser(
    string Id,
    string Username,
    string FirstName,
    string LastName,
    string Email,
    string PasswordHash,
    string[] Roles,
    string[] Segments);

internal sealed record SeedStation(
    string Id,
    string Mac,
    string Ip,
    string SwitchDetails,
    string OperatingSystem,
    string Faculty,
    string BlockType,
    string Status);

internal sealed record SeedMessage(string Id, string Type, string Text, DateTime CreatedAt);

internal static class DashopSeed
{
    public static void Apply(DashopDbContext db)
    {
        foreach (var seed in DashopSeedData.Users)
        {
            var user = new User
            {
                Id = seed.Id,
                Username = seed.Username,
                FirstName = seed.FirstName,
                LastName = seed.LastName,
                Email = seed.Email,
                PasswordHash = seed.PasswordHash,
            };
            user.ReplaceRoles(seed.Roles);
            user.ReplaceSegments(seed.Segments);
            db.Users.Add(user);
        }

        db.Stations.AddRange(DashopSeedData.Stations.Select(seed => new Station
        {
            Id = seed.Id,
            Mac = seed.Mac,
            Ip = seed.Ip,
            SwitchDetails = seed.SwitchDetails,
            OperatingSystem = seed.OperatingSystem,
            Faculty = seed.Faculty,
            BlockType = seed.BlockType,
            Status = seed.Status,
        }));

        db.Messages.AddRange(DashopSeedData.Messages.Select(seed => new Message
        {
            Id = seed.Id,
            Type = seed.Type,
            Text = seed.Text,
            CreatedAt = seed.CreatedAt,
        }));
    }
}
