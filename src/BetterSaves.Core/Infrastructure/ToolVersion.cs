namespace BetterSaves.Infrastructure;

public static class ToolVersion
{
    private const int VERSION_FIELD_COUNT = 3;

    private static readonly Version UNKNOWN_VERSION = new(0, 0, 0);

    public static Version Current { get; } = ToThreeFields(typeof(ToolVersion).Assembly.GetName().Version ?? UNKNOWN_VERSION);

    public static string Text { get; } = Current.ToString(VERSION_FIELD_COUNT);

    private static Version ToThreeFields(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
