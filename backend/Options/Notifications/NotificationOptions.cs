namespace Dashop.Api.Options.Notifications;

public class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>When false, the API does not open Kafka or Redis connections.</summary>
    public bool Enabled { get; set; }

    public string BootstrapServers { get; set; } = string.Empty;

    public string Topic { get; set; } = "admin-notifications";

    public string ConsumerGroupId { get; set; } = "dashop-api";

    public string RedisConnectionString { get; set; } = string.Empty;

    public string RedisListKey { get; set; } = "admin-notifications";

    public int MaxStoredNotifications { get; set; } = 20;
}
