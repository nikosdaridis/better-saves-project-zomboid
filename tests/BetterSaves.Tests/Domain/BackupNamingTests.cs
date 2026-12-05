using BetterSaves.Domain;

namespace BetterSaves.Tests.Domain;

public sealed class BackupNamingTests
{
    private static readonly DateTime CREATED_LOCAL = new(2026, 12, 2, 5, 45, 10);

    [Theory]
    [InlineData(BackupKind.Scheduled, SaveCompleteness.FullSave, "2026-12-02_05-45-10_scheduled_full.zip")]
    [InlineData(BackupKind.GameSave, SaveCompleteness.FullSave, "2026-12-02_05-45-10_gamesave_full.zip")]
    [InlineData(BackupKind.SessionEnd, SaveCompleteness.Closed, "2026-12-02_05-45-10_sessionend_closed.zip")]
    [InlineData(BackupKind.Manual, SaveCompleteness.HotSave, "2026-12-02_05-45-10_manual_hot.zip")]
    [InlineData(BackupKind.PreRestore, SaveCompleteness.Closed, "2026-12-02_05-45-10_prerestore_closed.zip")]
    public void BuildsAndReadsBackTheSameName(BackupKind kind, SaveCompleteness completeness, string expectedFileName)
    {
        string fileName = BackupNaming.BuildFileName(CREATED_LOCAL, kind, completeness);

        Assert.Equal(expectedFileName, fileName);
        Assert.True(BackupNaming.TryParseFileName(fileName, out DateTime createdLocal, out BackupKind parsedKind, out SaveCompleteness parsedCompleteness));
        Assert.Equal(CREATED_LOCAL, createdLocal);
        Assert.Equal(kind, parsedKind);
        Assert.Equal(completeness, parsedCompleteness);
    }

    [Fact]
    public void ReadsANameWithASequenceNumberAndAFolder()
    {
        string fileName = BackupNaming.BuildFileName(CREATED_LOCAL, BackupKind.Scheduled, SaveCompleteness.HotSave, sequenceNumber: 3);

        Assert.Equal("2026-12-02_05-45-10_scheduled_hot_3.zip", fileName);
        Assert.True(BackupNaming.TryParseFileName(Path.Combine("C:", "backups", fileName), out DateTime createdLocal, out _, out SaveCompleteness completeness));
        Assert.Equal(CREATED_LOCAL, createdLocal);
        Assert.Equal(SaveCompleteness.HotSave, completeness);
    }

    [Theory]
    [InlineData("2026-12-02_05-45-10_scheduled_full.zip.partial")]
    [InlineData("2026-12-02_05-45-10_scheduled.zip")]
    [InlineData("2026-12-02_05-45-10_unknown_full.zip")]
    [InlineData("2026-12-02_05-45-10_scheduled_full_x.zip")]
    [InlineData("2026-13-40_05-45-10_scheduled_full.zip")]
    [InlineData("notes.zip")]
    [InlineData("")]
    public void RefusesNamesThatAreNotBackups(string fileName)
    {
        Assert.False(BackupNaming.TryParseFileName(fileName, out _, out _, out _));
    }
}
