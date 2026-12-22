namespace Dashop.Api.Persistence;

/// <summary>
/// One row, written with the compiled seed. Later startups see it and do not seed again.
/// </summary>
public sealed class DatabaseInitialization
{
    public const string SeedId = "seed";

    public string Id { get; set; } = SeedId;

    public DateTime CompletedAt { get; set; }
}
