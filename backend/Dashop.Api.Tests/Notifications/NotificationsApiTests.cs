using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dashop.Api.Dtos.Common;
using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Tests;

namespace Dashop.Api.Tests.Notifications;

public sealed class NotificationsApiTests(DashopWebApplicationFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public void KafkaJson_UsesCamelCaseAndStringSeverity()
    {
        var message = new NotificationMessage
        {
            Id = "11111111-1111-1111-1111-111111111111",
            Title = "Disk almost full",
            Body = "The log disk is over 90 percent full.",
            Severity = "Warning",
            CreatedAt = new DateTime(2026, 12, 9, 7, 0, 0, DateTimeKind.Utc),
            SentBy = "admin"
        };

        using var json = JsonDocument.Parse(message.ToKafkaJson());
        var root = json.RootElement;
        Assert.Equal("11111111-1111-1111-1111-111111111111", root.GetProperty("id").GetString());
        Assert.Equal("Disk almost full", root.GetProperty("title").GetString());
        Assert.Equal("The log disk is over 90 percent full.", root.GetProperty("body").GetString());
        Assert.Equal("Warning", root.GetProperty("severity").GetString());
        Assert.Equal("admin", root.GetProperty("sentBy").GetString());
        Assert.EndsWith("Z", root.GetProperty("createdAt").GetString());
        Assert.False(root.TryGetProperty("Severity", out _));
    }

    [Fact]
    public async Task Publish_Admin_Returns202AndRecordsTheMessage()
    {
        Factory.Notifications.Failure = null;
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/notifications", new
        {
            title = "  Disk almost full  ",
            body = "  Check the log disk.  ",
            severity = " Warning "
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<NotificationMessage>();
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body!.Id));
        Assert.Equal("Disk almost full", body.Title);
        Assert.Equal("Check the log disk.", body.Body);
        Assert.Equal("Warning", body.Severity);
        Assert.Equal("admin", body.SentBy);
        Assert.Equal(DateTimeKind.Utc, body.CreatedAt.Kind);

        var recorded = Factory.Notifications.Last;
        Assert.NotNull(recorded);
        Assert.Equal(body.Id, recorded!.Id);
        Assert.Equal(body.Title, recorded.Title);
        Assert.Equal(body.Body, recorded.Body);
        Assert.Equal(body.Severity, recorded.Severity);
        Assert.Equal(body.SentBy, recorded.SentBy);
        Assert.Equal(body.CreatedAt, recorded.CreatedAt);
    }

    [Theory]
    [InlineData("", "Body", "Info", "Title is required.")]
    [InlineData("   ", "Body", "Info", "Title is required.")]
    [InlineData("Title", "", "Info", "Body is required.")]
    [InlineData("Title", "   ", "Info", "Body is required.")]
    [InlineData("Title", "Body", "info", "Severity must be Info, Warning, or Critical.")]
    [InlineData("Title", "Body", "", "Severity is required.")]
    public async Task Publish_InvalidFields_Returns400(string title, string body, string severity, string expected)
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/notifications", new { title, body, severity });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal(expected, error!.Message);
    }

    [Fact]
    public async Task Publish_TitleTooLong_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/notifications", new
        {
            title = new string('a', 121),
            body = "Body",
            severity = "Info"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("Title must be at most 120 characters.", error!.Message);
    }

    [Fact]
    public async Task Publish_BodyTooLong_Returns400()
    {
        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

        var response = await client.PostAsJsonAsync("/api/notifications", new
        {
            title = "Title",
            body = new string('b', 1001),
            severity = "Critical"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("Body must be at most 1000 characters.", error!.Message);
    }

    [Fact]
    public async Task Publish_Anonymous_Returns401()
    {
        using var client = Factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/notifications", new
        {
            title = "Title",
            body = "Body",
            severity = "Info"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("viewer")]
    [InlineData("operator")]
    public async Task Publish_NonAdmin_Returns403(string who)
    {
        var email = who == "viewer" ? Factory.ViewerEmail : Factory.OperatorEmail;
        using var client = await Factory.CreateLoggedInClientAsync(email);
        var before = Factory.Notifications.Last;

        var response = await client.PostAsJsonAsync("/api/notifications", new
        {
            title = "Title",
            body = "Body",
            severity = "Info"
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Same(before, Factory.Notifications.Last);
    }

    [Fact]
    public async Task Publish_ProducerFailure_Returns503WithoutInternalDetails()
    {
        Factory.Notifications.Failure = new InvalidOperationException("broker secret endpoint leaked");
        try
        {
            using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

            var response = await client.PostAsJsonAsync("/api/notifications", new
            {
                title = "Title",
                body = "Body",
                severity = "Critical"
            });

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("leaked", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret", raw, StringComparison.OrdinalIgnoreCase);
            var error = JsonSerializer.Deserialize<ApiErrorResponse>(raw, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            Assert.Equal("Notifications are unavailable.", error!.Message);

            var stations = await client.GetAsync("/api/stations?status=blocked");
            Assert.Equal(HttpStatusCode.OK, stations.StatusCode);
        }
        finally
        {
            Factory.Notifications.Failure = null;
        }
    }

    [Fact]
    public void TryParseKafkaJson_ValidPayload_ReturnsTrue()
    {
        var original = new NotificationMessage
        {
            Id = "22222222-2222-2222-2222-222222222222",
            Title = "Service restored",
            Body = "Redis is back online.",
            Severity = "Info",
            CreatedAt = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc),
            SentBy = "admin"
        };

        var ok = NotificationMessage.TryParseKafkaJson(original.ToKafkaJson(), out var parsed);

        Assert.True(ok);
        Assert.NotNull(parsed);
        Assert.Equal(original.Id, parsed!.Id);
        Assert.Equal(original.Title, parsed.Title);
        Assert.Equal(original.Body, parsed.Body);
        Assert.Equal(original.Severity, parsed.Severity);
        Assert.Equal(original.SentBy, parsed.SentBy);
        Assert.Equal(original.CreatedAt, parsed.CreatedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("""{"id":"1","title":"T","body":"B","severity":"Unknown","createdAt":"2026-12-09T10:00:00Z","sentBy":"admin"}""")]
    [InlineData("""{"id":"","title":"T","body":"B","severity":"Info","createdAt":"2026-12-09T10:00:00Z","sentBy":"admin"}""")]
    [InlineData("""{"id":"1","title":"T","body":"B","severity":"Info","sentBy":"admin"}""")]
    public void TryParseKafkaJson_MalformedOrIncomplete_ReturnsFalse(string? raw)
    {
        var ok = NotificationMessage.TryParseKafkaJson(raw, out var parsed);

        Assert.False(ok);
        Assert.Null(parsed);
    }

    [Fact]
    public async Task GetLatest_Admin_ReturnsNotificationsInOrder()
    {
        Factory.NotificationStore.Failure = null;
        var newest = new NotificationMessage
        {
            Id = "n-2",
            Title = "Second",
            Body = "Newest message",
            Severity = "Critical",
            CreatedAt = new DateTime(2026, 12, 9, 10, 5, 0, DateTimeKind.Utc),
            SentBy = "admin"
        };
        var older = new NotificationMessage
        {
            Id = "n-1",
            Title = "First",
            Body = "Older message",
            Severity = "Info",
            CreatedAt = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc),
            SentBy = "admin"
        };
        Factory.NotificationStore.SetItems([newest, older]);

        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var response = await client.GetAsync("/api/notifications");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = await response.Content.ReadFromJsonAsync<List<NotificationMessage>>();
        Assert.NotNull(items);
        Assert.Equal(2, items!.Count);
        Assert.Equal("n-2", items[0].Id);
        Assert.Equal("n-1", items[1].Id);
    }

    [Fact]
    public async Task GetLatest_EmptyStore_ReturnsEmptyArray()
    {
        Factory.NotificationStore.Failure = null;
        Factory.NotificationStore.Clear();

        using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);
        var response = await client.GetAsync("/api/notifications");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Equal("[]", raw.Trim());
    }

    [Fact]
    public async Task GetLatest_Anonymous_Returns401()
    {
        using var client = Factory.CreateClient();

        var response = await client.GetAsync("/api/notifications");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("viewer")]
    [InlineData("operator")]
    public async Task GetLatest_NonAdmin_Returns403(string who)
    {
        var email = who == "viewer" ? Factory.ViewerEmail : Factory.OperatorEmail;
        using var client = await Factory.CreateLoggedInClientAsync(email);

        var response = await client.GetAsync("/api/notifications");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetLatest_StoreFailure_Returns503WithoutInternalDetails()
    {
        Factory.NotificationStore.Failure = new InvalidOperationException("redis secret endpoint leaked");
        try
        {
            using var client = await Factory.CreateLoggedInClientAsync(Factory.AdminEmail);

            var response = await client.GetAsync("/api/notifications");

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("leaked", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret", raw, StringComparison.OrdinalIgnoreCase);
            var error = JsonSerializer.Deserialize<ApiErrorResponse>(raw, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            Assert.Equal("Notifications are unavailable.", error!.Message);

            var stations = await client.GetAsync("/api/stations?status=blocked");
            Assert.Equal(HttpStatusCode.OK, stations.StatusCode);
        }
        finally
        {
            Factory.NotificationStore.Failure = null;
        }
    }
}
