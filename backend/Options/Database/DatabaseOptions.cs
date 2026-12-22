namespace Dashop.Api.Options.Database;

public class DatabaseOptions
{
    public const string SectionName = "Database";

    public bool Seed { get; set; } = true;
}
