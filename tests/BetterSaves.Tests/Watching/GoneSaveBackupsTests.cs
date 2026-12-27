using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.Restore;
using BetterSaves.Storage;
using BetterSaves.Watching;

namespace BetterSaves.Tests.Watching;

public sealed class GoneSaveBackupsTests : IDisposable
{
    private static readonly DateTimeOffset START = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan KEPT_TIME = TimeSpan.FromDays(30);
    private static readonly TimeSpan ONE_SECOND = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OVER_A_YEAR = TimeSpan.FromDays(400);
    private static readonly TimeSpan BACKUP_SPACING = TimeSpan.FromMinutes(1);

    private readonly TestWorkspace _workspace = new();
    private readonly SettableClock _clock = new() { UtcNow = START };
    private readonly RecordingLog _log = new();
    private readonly RecordingRecycleBin _recycleBin = new();
    private readonly SaveRestorer _restorer;
    private readonly SaveIdentity _otherIdentity = new(TestWorkspace.GAME_MODE, "AnotherSave");

    public GoneSaveBackupsTests() => _restorer = new SaveRestorer(_workspace.Paths, _workspace.Repository, _log);

    private SaveIdentity Identity => _workspace.Identity;

    private string BackupDirectoryPath => _workspace.Paths.GetBackupDirectoryPath(Identity);

    private string MarkFilePath => Path.Combine(BackupDirectoryPath, GoneSaveBackups.MARK_FILE_NAME);

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void AGameDeletedInTheGameLosesItsBackupsAfterThirtyDaysAndNotASecondSooner()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 3);
        DeleteSave(Identity);

        Assert.True(goneSaves.NoteDeletedInGame(Identity));
        Assert.False(goneSaves.LookAfter());
        Assert.Contains("Its 3 backup(s) are deleted on 2027-02-09 14:00.", _log.ToString(), StringComparison.Ordinal);

        _clock.UtcNow = START + KEPT_TIME - ONE_SECOND;

        Assert.False(goneSaves.LookAfter());
        Assert.Equal(3, CountBackups(Identity));

        _clock.UtcNow = START + KEPT_TIME;

        Assert.True(goneSaves.LookAfter());
        Assert.False(Directory.Exists(BackupDirectoryPath));
        Assert.Contains($"Deleted 3 backup(s) of {Identity}, 30 days after the game was deleted.", _log.ToString(), StringComparison.Ordinal);
        Assert.Empty(_recycleBin.TakenPaths);
        Assert.False(goneSaves.LookAfter());
    }

    [Fact]
    public void OnlyASaveThatIsGoneAndHasBackupsIsNotedAsDeleted()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 1);

        Assert.False(goneSaves.NoteDeletedInGame(Identity));
        Assert.False(goneSaves.NoteDeletedInGame(_otherIdentity));

        Assert.False(File.Exists(MarkFilePath));
        Assert.False(Directory.Exists(_workspace.Paths.GetBackupDirectoryPath(_otherIdentity)));
    }

    [Fact]
    public void AGameThatIsGoneWithoutBeingDeletedInTheGameKeepsItsBackups()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);

        _clock.UtcNow = START + OVER_A_YEAR;

        Assert.False(goneSaves.LookAfter());
        Assert.Equal(2, CountBackups(Identity));
        Assert.Equal(new SaveAbsence(WasDeletedInGame: false, BackupsDeletedUtc: null), DescribeNewest(goneSaves));
    }

    [Fact]
    public void WhileTheOptionIsOffTheBackupsStayAndTurningItOnGivesThemTheWholeTime()
    {
        GoneSaveBackups withoutDeletion = Create(deletesBackups: false);
        GoneSaveBackups withDeletion = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);

        Assert.True(withoutDeletion.NoteDeletedInGame(Identity));

        _clock.UtcNow = START + OVER_A_YEAR;

        Assert.False(withoutDeletion.LookAfter());
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, BackupsDeletedUtc: null), DescribeNewest(withoutDeletion));

        Assert.True(withDeletion.LookAfter());
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, START + OVER_A_YEAR + KEPT_TIME), DescribeNewest(withDeletion));

        // Turned off and on again long after the end of that countdown.
        Assert.True(withoutDeletion.LookAfter());
        _clock.UtcNow += OVER_A_YEAR;

        Assert.True(withDeletion.LookAfter());
        Assert.Equal(2, CountBackups(Identity));
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, _clock.UtcNow + KEPT_TIME), DescribeNewest(withDeletion));
    }

    [Fact]
    public void AGameThatIsBackKeepsItsBackupsAlsoWhenItsFolderIsRemovedLater()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);

        Directory.CreateDirectory(_workspace.SaveDirectoryPath);

        Assert.Null(DescribeNewest(goneSaves));
        Assert.True(goneSaves.LookAfter());
        Assert.False(File.Exists(MarkFilePath));

        DeleteSave(Identity);
        _clock.UtcNow = START + OVER_A_YEAR;

        Assert.False(goneSaves.LookAfter());
        Assert.Equal(2, CountBackups(Identity));
    }

    [Fact]
    public void AGameThatIsDeletedAgainGetsTheWholeTimeAnew()
    {
        DateTimeOffset secondDeletion = START + TimeSpan.FromDays(20);
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 1);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);

        // Brought back and deleted between two looks, so nobody saw that it was there.
        _clock.UtcNow = secondDeletion;

        Assert.True(goneSaves.NoteDeletedInGame(Identity));
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, secondDeletion + KEPT_TIME), DescribeNewest(goneSaves));

        _clock.UtcNow = START + KEPT_TIME;

        Assert.False(goneSaves.LookAfter());
        Assert.Equal(1, CountBackups(Identity));
    }

    [Fact]
    public void ADeletionNotedWhileTheClockWasSlowIsCountedFromTheNewestBackup()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);
        _clock.UtcNow = START - OVER_A_YEAR;
        goneSaves.NoteDeletedInGame(Identity);

        _clock.UtcNow = START;

        Assert.False(goneSaves.LookAfter());
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, START - BACKUP_SPACING + KEPT_TIME), DescribeNewest(goneSaves));
    }

    [Theory]
    [InlineData("2031-01-01T00:00:00.0000000+00:00")]
    [InlineData("a month ago")]
    [InlineData("")]
    public void AMarkWithoutATimeThatCanBeTrueStartsTheCountdownAnew(string markText)
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);
        File.WriteAllText(MarkFilePath, markText);

        Assert.True(goneSaves.LookAfter());
        Assert.Equal(2, CountBackups(Identity));
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, START + KEPT_TIME), DescribeNewest(goneSaves));
    }

    [Fact]
    public void WithoutTheFolderOfTheSavesNoGameCountsAsGone()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);

        // As when the folder lies on a disk that is not connected.
        Directory.Delete(_workspace.Paths.SavesRootPath, recursive: true);
        _clock.UtcNow = START + OVER_A_YEAR;

        Assert.False(goneSaves.LookAfter());
        Assert.Null(DescribeNewest(goneSaves));
        Assert.Equal(BackupRemoval.SaveExists, goneSaves.MoveToRecycleBin(Identity));
        Assert.Equal(2, CountBackups(Identity));
    }

    [Fact]
    public void WhileAGameIsBroughtBackItsBackupsAreLeftAlone()
    {
        GoneSaveBackups goneSaves = Create();
        _workspace.WriteSampleSave();
        BackupDescriptor backup = _workspace.Repository.CreateBackup(Identity, BackupKind.Manual, SaveCompleteness.Closed, null, CancellationToken.None);
        File.SetLastWriteTimeUtc(backup.FilePath, START.UtcDateTime);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);
        _clock.UtcNow = START + KEPT_TIME;
        StagedRestore stagedRestore = _restorer.Stage(backup, CancellationToken.None);

        Assert.False(goneSaves.LookAfter());
        Assert.Null(DescribeNewest(goneSaves));
        Assert.Equal(BackupRemoval.SaveExists, goneSaves.MoveToRecycleBin(Identity));
        Assert.True(File.Exists(backup.FilePath));

        _restorer.Discard(stagedRestore);

        Assert.True(goneSaves.LookAfter());
        Assert.False(File.Exists(backup.FilePath));
    }

    [Fact]
    public void ABackupThatAProgramHasOpenIsDeletedAtALaterLook()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 3);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);
        _clock.UtcNow = START + KEPT_TIME;
        string openFilePath = _workspace.Repository.ListBackups(Identity)[1].FilePath;

        using (new FileStream(openFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(goneSaves.LookAfter());
            Assert.Equal([openFilePath], _workspace.Repository.ListBackups(Identity).ConvertAll(static backup => backup.FilePath));
        }

        Assert.True(goneSaves.LookAfter());
        Assert.False(Directory.Exists(BackupDirectoryPath));
    }

    [Fact]
    public void WhatThePlayerPutBesideTheBackupsStays()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);
        string notesFilePath = Path.Combine(BackupDirectoryPath, "my notes.txt");
        File.WriteAllText(notesFilePath, "Riverside, day 12.");
        _clock.UtcNow = START + KEPT_TIME;

        Assert.True(goneSaves.LookAfter());

        Assert.Equal([notesFilePath], Directory.EnumerateFileSystemEntries(BackupDirectoryPath));
    }

    [Fact]
    public void OneGameThatCannotBeLookedAfterDoesNotKeepTheOthersFromIt()
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 1);
        WriteBackups(_otherIdentity, 1);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);
        goneSaves.NoteDeletedInGame(_otherIdentity);
        _clock.UtcNow = START + KEPT_TIME;

        // The other save comes first in name order, so its error must not end the look.
        using (new FileStream(Path.Combine(_workspace.Paths.GetBackupDirectoryPath(_otherIdentity), GoneSaveBackups.MARK_FILE_NAME), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(goneSaves.LookAfter());
            Assert.Equal(new SaveAbsence(WasDeletedInGame: true, BackupsDeletedUtc: null), DescribeNewest(goneSaves));
        }

        Assert.Equal(0, CountBackups(Identity));
        Assert.Equal(1, CountBackups(_otherIdentity));
        Assert.Contains($"The backups of the deleted game {_otherIdentity} could not be looked after", _log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheNewestBackupOfEachGoneGameSaysThatItIsGone()
    {
        SaveIdentity goneIdentity = new("Survivor", "MovedAway");
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 2);
        WriteBackups(_otherIdentity, 2);
        WriteBackups(goneIdentity, 2);
        goneSaves.NoteDeletedInGame(_otherIdentity);

        List<BackupListing> listings = ListBackups();
        goneSaves.Describe(listings);

        // In name order the deleted game comes first, then the one that is there, then the one that is only gone.
        Assert.Equal(
            [new SaveAbsence(WasDeletedInGame: true, START + KEPT_TIME), null, null, null, new SaveAbsence(WasDeletedInGame: false, BackupsDeletedUtc: null), null],
            listings.ConvertAll(static listing => listing.Absence));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeleteNowMovesEveryBackupOfAGoneGameToTheRecycleBin(bool wasDeletedInGame)
    {
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 3);
        WriteBackups(_otherIdentity, 1);
        DeleteSave(Identity);

        if (wasDeletedInGame)
        {
            goneSaves.NoteDeletedInGame(Identity);
        }

        List<string> backupFilePaths = _workspace.Repository.ListBackups(Identity).ConvertAll(static backup => backup.FilePath);

        Assert.Equal(BackupRemoval.Done, goneSaves.MoveToRecycleBin(Identity));

        Assert.Equal(backupFilePaths, _recycleBin.TakenPaths);
        Assert.False(Directory.Exists(BackupDirectoryPath));
        Assert.Equal(1, CountBackups(_otherIdentity));
        Assert.Equal(BackupRemoval.NoBackups, goneSaves.MoveToRecycleBin(Identity));
    }

    [Theory]
    [InlineData(0, BackupRemoval.Refused)]
    [InlineData(1, BackupRemoval.Partial)]
    internal void WhatTheRecycleBinDoesNotTakeStaysWhereItIs(int binCapacity, BackupRemoval expectedRemoval)
    {
        _recycleBin.Capacity = binCapacity;
        GoneSaveBackups goneSaves = Create();
        WriteBackups(Identity, 3);
        DeleteSave(Identity);
        goneSaves.NoteDeletedInGame(Identity);

        Assert.Equal(expectedRemoval, goneSaves.MoveToRecycleBin(Identity));

        Assert.Equal(3 - binCapacity, CountBackups(Identity));
        Assert.Equal(new SaveAbsence(WasDeletedInGame: true, START + KEPT_TIME), DescribeNewest(goneSaves));
        Assert.Contains(RecordingRecycleBin.FULL_TEXT, _log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void DeleteNowLeavesTheBackupsOfAGameThatIsThere()
    {
        WriteBackups(Identity, 2);

        Assert.Equal(BackupRemoval.SaveExists, Create().MoveToRecycleBin(Identity));

        Assert.Equal(2, CountBackups(Identity));
        Assert.Empty(_recycleBin.TakenPaths);
    }

    private GoneSaveBackups Create(bool deletesBackups = true) => new(
        _workspace.Paths,
        _workspace.Options with { DeleteBackupsOfDeletedGames = deletesBackups },
        new WatcherTimings(),
        _workspace.Repository,
        _restorer,
        _recycleBin,
        _clock,
        _log);

    private void DeleteSave(SaveIdentity identity) => Directory.Delete(_workspace.Paths.GetSaveDirectoryPath(identity), recursive: true);

    /// <summary>
    /// The newest is written shortly before the start of the clock.
    /// </summary>
    private void WriteBackups(SaveIdentity identity, int count)
    {
        string backupDirectoryPath = _workspace.Paths.GetBackupDirectoryPath(identity);
        Directory.CreateDirectory(backupDirectoryPath);

        for (int backupIndex = 0; backupIndex < count; backupIndex++)
        {
            DateTimeOffset writtenUtc = START - (BACKUP_SPACING * (backupIndex + 1));
            string backupFilePath = Path.Combine(backupDirectoryPath, BackupNaming.BuildFileName(writtenUtc.DateTime, BackupKind.Scheduled, SaveCompleteness.Live));
            File.WriteAllBytes(backupFilePath, [1, 2, 3]);
            File.SetLastWriteTimeUtc(backupFilePath, writtenUtc.UtcDateTime);
        }
    }

    private int CountBackups(SaveIdentity identity) => _workspace.Repository.ListBackups(identity).Count;

    private List<BackupListing> ListBackups() =>
        _workspace.Repository.ListAllBackups().ConvertAll(static backup => new BackupListing { Backup = backup, CreatedUtc = backup.WrittenUtc });

    private SaveAbsence? DescribeNewest(GoneSaveBackups goneSaves)
    {
        List<BackupListing> listings = ListBackups();
        goneSaves.Describe(listings);
        return listings[0].Absence;
    }

    private sealed class SettableClock : TimeProvider
    {
        private static readonly TimeSpan LOCAL_OFFSET = TimeSpan.FromHours(2);

        public DateTimeOffset UtcNow { get; set; }

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("Test", LOCAL_OFFSET, "Test", "Test");

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
