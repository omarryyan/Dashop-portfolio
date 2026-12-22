using System.Net;
using System.Net.Http.Json;
using Dashop.Api.Dtos.Auth;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Dtos.Stations;
using Dashop.Api.Dtos.Users;
using Dashop.Api.Tests;

namespace Dashop.Api.Tests.Users;

public sealed class UsersApiTests(DashopWebApplicationFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task GetUsers_Admin_ReturnsUsers()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var users = await response.Content.ReadFromJsonAsync<List<UserResponse>>();
        Assert.Contains(users!, u => u.Email == Factory.AdminEmail);
    }

    [Fact]
    public async Task GetUsers_Viewer_Returns403()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("viewer")]
    [InlineData("operator")]
    public async Task UsersApi_NonAdmin_Returns403ForAllOperations(string who)
    {
        var email = who == "viewer" ? Factory.ViewerEmail : Factory.OperatorEmail;
        using var client = await Factory.CreateLoggedInClientAsync(email);

        var create = new CreateUserRequest
        {
            Username = "blocked",
            FirstName = "Blocked",
            LastName = "Test",
            Email = "blocked@test.local",
            Password = "Secret123@",
            Roles = ["Viewer"],
            Segments = ["All"]
        };
        var update = new UpdateUserRequest
        {
            Username = "changed",
            FirstName = "Changed",
            LastName = "Test",
            Email = "changed@test.local",
            Roles = ["Admin"],
            Segments = ["All"]
        };

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users/u-admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/users", create)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/users/u-viewer", update)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/users/u-viewer")).StatusCode);

        // The rejected calls must not have changed anything.
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var users = await admin.GetFromJsonAsync<List<UserResponse>>("/api/users");
        Assert.Contains(users!, u => u.Id == "u-viewer" && u.Email == Factory.ViewerEmail);
        Assert.DoesNotContain(users!, u => u.Email == "blocked@test.local" || u.Email == "changed@test.local");
    }

    [Fact]
    public async Task UsersApi_Anonymous_Returns401ForAllOperations()
    {
        using var client = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users/u-admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/api/users/u-viewer")).StatusCode);
    }

    [Fact]
    public async Task CreateUser_DuplicateEmail_Returns409()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/users", new CreateUserRequest
        {
            Username = "other",
            FirstName = "Other",
            LastName = "Test",
            Email = Factory.AdminEmail,
            Password = "Secret123@",
            Roles = ["Viewer"],
            Segments = ["All"]
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task GetUser_Admin_ReturnsUserWithoutPasswordHash()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.GetAsync("/api/users/u-admin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Factory.Password, body, StringComparison.Ordinal);
        var user = await response.Content.ReadFromJsonAsync<UserResponse>();
        Assert.Equal("u-admin", user!.Id);
        Assert.Equal(["Admin"], user.Roles);
        Assert.Equal(["All"], user.Segments);
    }

    [Fact]
    public async Task GetUser_Missing_Returns404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.GetAsync("/api/users/u-missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_Missing_Returns404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PutAsJsonAsync("/api/users/u-missing", new UpdateUserRequest
        {
            Username = "x",
            FirstName = "X",
            LastName = "Test",
            Email = "x@test.local",
            Roles = ["Viewer"],
            Segments = ["All"]
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_Missing_Returns404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.DeleteAsync("/api/users/u-missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_Self_Returns403()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.DeleteAsync("/api/users/u-admin");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("You cannot delete your own account.", error!.Message);
        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_RemovingOwnAdmin_Returns403()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PutAsJsonAsync("/api/users/u-admin", AdminUpdate(roles: ["Operator"]));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("You cannot remove your own Admin role.", error!.Message);
    }

    [Fact]
    public async Task UpdateUser_OwnName_KeepsAdmin()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PutAsJsonAsync("/api/users/u-admin", AdminUpdate(firstName: "Ada"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");
        Assert.Equal("Ada Test", me!.DisplayName);
        Assert.Equal(["Admin"], me.Roles);
        await client.PutAsJsonAsync("/api/users/u-admin", AdminUpdate());
    }

    [Fact]
    public async Task DeleteUser_OtherSession_Returns401()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var created = await CreateOperatorAsync(admin, "gone");
        using var other = await Factory.CreateLoggedInClientAsync("gone@test.local");

        var deleted = await admin.DeleteAsync($"/api/users/{created}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var me = await other.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Contains("dashop_auth=", me.Headers.GetValues("Set-Cookie").First());
        var stations = await other.GetAsync("/api/stations?status=blocked");
        Assert.Equal(HttpStatusCode.Unauthorized, stations.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_RoleChange_AppliesWithoutLogout()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var created = await CreateOperatorAsync(admin, "shift");
        using var other = await Factory.CreateLoggedInClientAsync("shift@test.local");

        var updated = await admin.PutAsJsonAsync($"/api/users/{created}", new UpdateUserRequest
        {
            Username = "shift",
            FirstName = "shift",
            LastName = "Test",
            Email = "shift@test.local",
            Roles = ["Viewer"],
            Segments = ["All"]
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var release = await other.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });
        Assert.Equal(HttpStatusCode.Forbidden, release.StatusCode);
        var me = await other.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");
        Assert.Equal(["Viewer"], me!.Roles);
        Assert.False(me.CanReleaseStations);
        var stations = await other.GetAsync("/api/stations?status=blocked");
        Assert.Equal(HttpStatusCode.OK, stations.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_ParallelAdmins_LeavesAnAdmin()
    {
        using var seed = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var firstId = await CreateAdminAsync(seed, "left");
        var secondId = await CreateAdminAsync(seed, "right");
        using var left = await Factory.CreateLoggedInClientAsync("left@test.local");
        using var right = await Factory.CreateLoggedInClientAsync("right@test.local");

        var deletes = await Task.WhenAll(
            left.DeleteAsync($"/api/users/{secondId}"),
            right.DeleteAsync($"/api/users/{firstId}"));
        Assert.Equal(1, deletes.Count(response => response.StatusCode == HttpStatusCode.NoContent));

        var users = await seed.GetFromJsonAsync<List<UserResponse>>("/api/users");
        Assert.Contains(users!, user => user.Id == "u-admin" && user.Roles.Contains("Admin"));
        Assert.Equal(2, users!.Count(user => user.Roles.Contains("Admin")));
    }

    private async Task<string> CreateOperatorAsync(HttpClient admin, string name) =>
        await CreateUserAsync(admin, name, ["Operator"]);

    private async Task<string> CreateAdminAsync(HttpClient admin, string name) =>
        await CreateUserAsync(admin, name, ["Admin"]);

    private async Task<string> CreateUserAsync(HttpClient admin, string name, List<string> roles)
    {
        var response = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest
        {
            Username = name,
            FirstName = name,
            LastName = "Test",
            Email = $"{name}@test.local",
            Password = Factory.Password,
            Roles = roles,
            Segments = ["All"]
        });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<UserResponse>();
        return created!.Id;
    }

    private UpdateUserRequest AdminUpdate(string firstName = "admin", List<string>? roles = null) => new()
    {
        Username = "admin",
        FirstName = firstName,
        LastName = "Test",
        Email = Factory.AdminEmail,
        Roles = roles ?? ["Admin"],
        Segments = ["All"]
    };
}
