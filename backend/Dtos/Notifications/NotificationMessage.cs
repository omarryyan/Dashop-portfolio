using System.Text.Json;

namespace Dashop.Api.Dtos.Notifications;

/// <summary>
/// The JSON record published to Kafka, stored in Redis, and returned by /api/notifications.
/// Severity stays a string so it is "Info", not a number.
/// </summary>
public class NotificationMessage
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly HashSet<string> ValidSeverities =
        new(StringComparer.Ordinal) { "Info", "Warning", "Critical" };

    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string SentBy { get; set; } = string.Empty;

    public string ToKafkaJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static bool TryParseKafkaJson(string? json, out NotificationMessage? message)
    {
        message = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<NotificationMessage>(json, JsonOptions);
            if (parsed == null || !IsValid(parsed))
            {
                return false;
            }

            message = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsValid(NotificationMessage message) =>
        !string.IsNullOrWhiteSpace(message.Id)
        && !string.IsNullOrWhiteSpace(message.Title)
        && !string.IsNullOrWhiteSpace(message.Body)
        && !string.IsNullOrWhiteSpace(message.SentBy)
        && message.CreatedAt != default
        && ValidSeverities.Contains(message.Severity);
}
