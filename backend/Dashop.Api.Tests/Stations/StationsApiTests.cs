using System.Net;
using System.Net.Http.Json;
using System.Text;
using Dashop.Api.Dtos.Messages;
using Dashop.Api.Dtos.Stations;
using Dashop.Api.Tests;

namespace Dashop.Api.Tests.Stations;

public sealed class StationsApiTests(DashopWebApplicationFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task GetStations_Blocked_ReturnsBlockedOnly()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.GetAsync("/api/stations?status=blocked");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stations = await response.Content.ReadFromJsonAsync<List<StationResponse>>();
        Assert.Equal(["s-001"], stations!.Select(s => s.Id));
    }

    [Fact]
    public async Task GetStations_Released_ReturnsReleasedOnly()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.GetAsync("/api/stations?status=released");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stations = await response.Content.ReadFromJsonAsync<List<StationResponse>>();
        Assert.Equal(["s-003"], stations!.Select(s => s.Id));
    }

    [Fact]
    public async Task GetStations_InvalidStatus_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.GetAsync("/api/stations?status=nope");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Release_BadDuration_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 5
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Release_UnknownId_Returns404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-missing"],
            DurationHours = 1
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Release_Valid_MovesStationAndMessages()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var release = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);

        var blocked = await client.GetFromJsonAsync<List<StationResponse>>("/api/stations?status=blocked");
        var released = await client.GetFromJsonAsync<List<StationResponse>>("/api/stations?status=released");
        Assert.DoesNotContain(blocked!, s => s.Id == "s-001");
        Assert.Contains(released!, s => s.Id == "s-001" && s.Status == "TemporarilyReleased");

        var messages = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        Assert.Contains(messages!, m => m.Text == "1 Station released");
    }

    [Fact]
    public async Task Release_IdsContainingNull_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        using var content = new StringContent("""{"ids":[null],"durationHours":1}""", Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/stations/release", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var mixedContent = new StringContent("""{"ids":["s-001",null],"durationHours":1}""", Encoding.UTF8, "application/json");
        var mixedResponse = await client.PostAsync("/api/stations/release", mixedContent);

        Assert.Equal(HttpStatusCode.BadRequest, mixedResponse.StatusCode);
    }

    [Fact]
    public async Task Release_Viewer_Returns403AndNothingChanges()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var blocked = await client.GetFromJsonAsync<List<StationResponse>>("/api/stations?status=blocked");
        Assert.Contains(blocked!, s => s.Id == "s-001");
        var messages = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        Assert.DoesNotContain(messages!, m => m.Text == "1 Station released");
    }

    [Fact]
    public async Task Release_Operator_Returns200()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.OperatorEmail);

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 10
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var released = await client.GetFromJsonAsync<List<StationResponse>>("/api/stations?status=released");
        Assert.Contains(released!, s => s.Id == "s-001" && s.Status == "TemporarilyReleased");
    }

    [Fact]
    public async Task Release_Anonymous_Returns401()
    {
        using var client = Factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateStation_Admin_Returns201BlockedAndWritesBoardLine()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/stations", StationBody("AA:BB:CC:DD:EE:01"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.StartsWith("/api/stations/s-", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var created = await response.Content.ReadFromJsonAsync<StationResponse>();
        Assert.Equal("Blocked", created!.Status);
        Assert.Null(created.ReleasedUntil);
        Assert.Equal("AA:BB:CC:DD:EE:01", created.Mac);

        var fetched = await client.GetFromJsonAsync<StationResponse>($"/api/stations/{created.Id}");
        Assert.Equal(created.Id, fetched!.Id);
        var messages = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        Assert.Contains(messages!, message => message.Text == "Station AA:BB:CC:DD:EE:01 created");
    }

    [Fact]
    public async Task UpdateStation_PreservesReleaseStatusAndExpiry()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var before = await client.GetFromJsonAsync<StationResponse>("/api/stations/s-003");

        var response = await client.PutAsJsonAsync("/api/stations/s-003", StationBody("AA:BB:CC:DD:EE:03"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<StationResponse>();
        Assert.Equal("TemporarilyReleased", updated!.Status);
        Assert.Equal(before!.ReleasedUntil, updated.ReleasedUntil);
        Assert.Equal("AA:BB:CC:DD:EE:03", updated.Mac);
        var messages = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        Assert.Contains(messages!, message => message.Text == "Station AA:BB:CC:DD:EE:03 updated");
    }

    [Fact]
    public async Task DeleteStation_RemovesRowAndWritesBoardLine()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.DeleteAsync("/api/stations/s-001");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/stations/s-001")).StatusCode);
        var messages = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        Assert.Contains(messages!, message => message.Text == "Station 00:1A:2B:3C:4D:5E removed");
    }

    [Fact]
    public async Task StationReads_Missing_Return404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/stations/s-missing")).StatusCode);
    }

    [Fact]
    public async Task StationMutations_Missing_Return404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/stations/s-missing", StationBody())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/stations/s-missing")).StatusCode);
    }

    [Fact]
    public async Task CreateStation_BlankMac_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/stations", StationBody("   "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("viewer@test.local")]
    [InlineData("operator@test.local")]
    public async Task StationMutations_NonAdmin_Return403(string email)
    {
        using var client = await Factory.CreateLoggedInClientAsync(email);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/stations", StationBody())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/stations/s-001", StationBody())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/stations/s-001")).StatusCode);
        var blocked = await client.GetFromJsonAsync<List<StationResponse>>("/api/stations?status=blocked");
        Assert.Contains(blocked!, station => station.Id == "s-001");
    }

    [Fact]
    public async Task GetStation_Viewer_Returns200()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.GetAsync("/api/stations/s-001");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StationEndpoints_Anonymous_Return401()
    {
        using var client = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/stations/s-001")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/stations", StationBody())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/api/stations/s-001", StationBody())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/api/stations/s-001")).StatusCode);
    }

    private static CreateStationRequest StationBody(string mac = "AA:BB:CC:DD:EE:FF") => new()
    {
        Mac = mac,
        Ip = "10.9.9.9",
        SwitchDetails = "sw-new / Gi1/0/1",
        OperatingSystem = "Windows 11",
        Faculty = "Arts",
        BlockType = "Policy violation",
    };
}
