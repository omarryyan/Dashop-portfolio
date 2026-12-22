using System.Net;
using System.Net.Http.Json;
using Dashop.Api.Dtos.Messages;
using Dashop.Api.Dtos.Stations;
using Dashop.Api.Tests;

namespace Dashop.Api.Tests.Messages;

public sealed class MessagesApiTests(DashopWebApplicationFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task GetMessages_ReturnsNewestFirst()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.GetAsync("/api/messages");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var messages = await response.Content.ReadFromJsonAsync<List<MessageResponse>>();
        Assert.NotNull(messages);
        Assert.Equal(messages, messages.OrderByDescending(m => m.CreatedAt).ToList());
    }

    [Fact]
    public async Task GetMessages_AfterRelease_ContainsReleaseEvent()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        await client.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 10
        });

        var messages = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        Assert.Contains(messages!, m => m.Text == "1 Station released");
    }

    [Fact]
    public async Task GetMessage_ReturnsThatEntry()
    {
        using var admin = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var release = await admin.PostAsJsonAsync("/api/stations/release", new ReleaseStationsRequest
        {
            Ids = ["s-001"],
            DurationHours = 1
        });
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);

        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);
        var list = await client.GetFromJsonAsync<List<MessageResponse>>("/api/messages");
        var id = list!.Single(message => message.Text == "1 Station released").Id;

        var response = await client.GetAsync($"/api/messages/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var message = await response.Content.ReadFromJsonAsync<MessageResponse>();
        Assert.Equal(id, message!.Id);
        Assert.Equal("1 Station released", message.Text);
    }

    [Fact]
    public async Task GetMessage_Missing_Returns404()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.ViewerEmail);

        var response = await client.GetAsync("/api/messages/m-missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetMessage_Anonymous_Returns401()
    {
        using var client = Factory.CreateClient();

        var response = await client.GetAsync("/api/messages/m-missing");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.MethodNotAllowed, "POST")]
    [InlineData(HttpStatusCode.MethodNotAllowed, "PUT")]
    [InlineData(HttpStatusCode.MethodNotAllowed, "DELETE")]
    public async Task MessageWrites_AreNotPublic(HttpStatusCode expected, string method)
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/messages/m-seed");

        var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }
}
