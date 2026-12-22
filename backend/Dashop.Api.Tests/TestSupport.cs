using Dashop.Api.Models;
using Dashop.Api.Services.Auth;

namespace Dashop.Api.Tests;

public static class TestData
{
    public static User MakeUser(PasswordService passwords, string id, string username, string email, string password, string[] roles)
    {
        var user = new User
        {
            Id = id,
            Username = username,
            FirstName = username,
            LastName = "Test",
            Email = email,
            PasswordHash = passwords.Hash(password),
        };
        user.ReplaceRoles(roles);
        user.ReplaceSegments(["All"]);
        return user;
    }

    public static Station BlockedStation(string id) => new()
    {
        Id = id,
        Mac = "00:1A:2B:3C:4D:5E",
        Ip = "10.10.1.21",
        SwitchDetails = "sw-eng-01 / Gi1/0/12",
        OperatingSystem = "Windows 11",
        Faculty = "Engineering",
        BlockType = "Policy violation",
        Status = StationStatus.Blocked,
        ReleasedUntil = null
    };

    public static Station ReleasedStation(string id, DateTime releasedUntil) => new()
    {
        Id = id,
        Mac = "00:1A:2B:3C:4D:60",
        Ip = "10.20.2.11",
        SwitchDetails = "sw-sci-02 / Gi1/0/4",
        OperatingSystem = "Windows 10",
        Faculty = "Science",
        BlockType = "Expired certificate",
        Status = StationStatus.TemporarilyReleased,
        ReleasedUntil = releasedUntil
    };
}
