using BetterSaves.Configuration;
using BetterSaves.Domain;
using BetterSaves.GameIntegration;
using BetterSaves.Storage;

namespace BetterSaves.Tests.GameIntegration;

public sealed class ModProtocolTests
{
    private const string RELEASE_FINGERPRINT = "3f6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4";

    [Fact]
    public void WhatIsWrittenIsReadBack()
    {
        List<KeyValuePair<string, string>> pairs = [new("protocol", "1"), new("noticeText", "Better Saves: backup 05:45 (full save)"), new("empty", string.Empty)];

        bool isComplete = ModProtocol.TryParse(ModProtocol.Format(pairs), out Dictionary<string, string> valueMap);

        Assert.True(isComplete);
        Assert.Equal("1", valueMap["protocol"]);
        Assert.Equal("Better Saves: backup 05:45 (full save)", valueMap["noticeText"]);
        Assert.Equal(string.Empty, valueMap["empty"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("protocol=1\nrequestId=77\n")]
    [InlineData("protocol=1\nrequestId=77\nen")]
    [InlineData("protocol=1\nend=0\n")]
    public void AFileWithoutItsLastLineIsNotComplete(string text)
    {
        Assert.False(ModProtocol.TryParse(text, out _));
    }

    [Fact]
    public void AValueNeverBreaksOutOfItsLineAndKeepsItsLetters()
    {
        List<KeyValuePair<string, string>> pairs = [new("noticeText", "first\nend=1\r\nsecond\té中")];

        string text = ModProtocol.Format(pairs);

        Assert.Equal("noticeText=first?end=1??second?é中\nend=1\n", text);
    }

    [Theory]
    [InlineData("1795000000123", 1_795_000_000_123)]
    [InlineData("1.795000000123E12", 1_795_000_000_123)]
    [InlineData("180.0", 180)]
    [InlineData("", 0)]
    [InlineData("not a number", 0)]
    [InlineData("NaN", 0)]
    public void NumbersAreReadHoweverTheGameWritesThem(string text, long expectedNumber)
    {
        Dictionary<string, string> valueMap = new() { ["key"] = text };

        Assert.Equal(expectedNumber, ModProtocol.ReadLong(valueMap, "key"));
    }

    [Fact]
    public void ASettingsChangeFromTheGameChangesOnlyTheSettingsItNames()
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["settingsRevision"] = "1795000000123",
            ["backupIntervalSeconds"] = "50",
            ["showNotices"] = "0",
            ["backupRootPath"] = @"C:\Elsewhere"
        };
        BetterSavesOptions before = new() { MaxBackupCount = 77, BackupRootPath = @"D:\Backups" };

        Assert.True(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change));
        Assert.NotNull(change);

        BetterSavesOptions after = change.ApplyTo(before);

        Assert.True(change.HasSettings);
        Assert.Equal(50, after.BackupIntervalSeconds);
        Assert.False(after.ShowInGameNotices);
        Assert.Equal(77, after.MaxBackupCount);
        Assert.Equal(1_795_000_000_123, after.ModSettingsRevision);

        // A folder is not among the settings the game can change, whatever the file says.
        Assert.Equal(@"D:\Backups", after.BackupRootPath);
        Assert.Equal("backupIntervalSeconds 60 -> 50, showInGameNotices on -> off", InGameSettings.DescribeChanges(before, after));
    }

    [Fact]
    public void ASettingsChangeIsBroughtIntoTheAllowedRangesAndSkipsWhatItCannotRead()
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["settingsRevision"] = "9",
            ["backupIntervalSeconds"] = "5",
            ["maxBackupCount"] = "1e300",
            ["dailyBackupCount"] = "-4",
            ["deleteBackupsOfDeletedGames"] = "many",
            ["showNotices"] = "yes"
        };

        Assert.True(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change));
        Assert.NotNull(change);

        BetterSavesOptions after = change.ApplyTo(new BetterSavesOptions { DeleteBackupsOfDeletedGames = false });

        Assert.Equal(30, after.BackupIntervalSeconds);
        Assert.Equal(1000, after.MaxBackupCount);
        Assert.Equal(0, after.DailyBackupCount);
        Assert.False(after.DeleteBackupsOfDeletedGames);
        Assert.True(after.ShowInGameNotices);
    }

    [Theory]
    [InlineData("2", "5")]
    [InlineData("1", "")]
    [InlineData("1", "0")]
    [InlineData("1", "-5")]
    [InlineData("1", "1e300")]
    [InlineData("1", "not a number")]
    public void ASettingsFileForAnotherProtocolOrWithoutAUsableNumberIsNotAChange(string protocolText, string revisionText)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = protocolText, ["settingsRevision"] = revisionText, ["backupIntervalSeconds"] = "50" };

        Assert.False(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change));
        Assert.Null(change);
    }

    [Fact]
    public void ASettingsFileThatOnlyHoldsItsNumberNamesNoSettings()
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["settingsRevision"] = "9", ["showNotices"] = "perhaps" };

        Assert.True(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change));
        Assert.NotNull(change);
        Assert.False(change.HasSettings);
    }

    [Fact]
    public void TheWatcherAnnouncesEverySettingTheGameCanChange()
    {
        WatcherAnnouncement announcement = new()
        {
            HeartbeatUnixMilliseconds = 1_795_000_000_000,
            Settings = new BetterSavesOptions
            {
                BackupIntervalSeconds = 70,
                MaxBackupCount = 33,
                DailyBackupCount = 5,
                ShowInGameNotices = false,
                DeleteBackupsOfDeletedGames = false,
                UpdateAutomatically = false,
                ModSettingsRevision = 42
            },
            StartsWithWindows = false
        };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.Equal("42", valueMap["settingsRevision"]);
        Assert.Equal("70", valueMap["backupIntervalSeconds"]);
        Assert.Equal("33", valueMap["maxBackupCount"]);
        Assert.Equal("5", valueMap["dailyBackupCount"]);
        Assert.Equal("0", valueMap["showNotices"]);
        Assert.Equal("0", valueMap["deleteBackupsOfDeletedGames"]);
        Assert.Equal("0", valueMap["updateAutomatically"]);
        Assert.Equal("0", valueMap["startWithWindows"]);

        Assert.True(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? echo));
        Assert.NotNull(echo);
        Assert.Equal(string.Empty, InGameSettings.DescribeChanges(announcement.Settings, echo.ApplyTo(new BetterSavesOptions())));
        Assert.False(echo.StartsWithWindows);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public void AnEarlierModThatSwitchesTheGameSavesIsAnsweredThatTheyAreOn(string sentValue)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["settingsRevision"] = "9", ["saveGameBeforeBackup"] = sentValue };
        BetterSavesOptions before = new() { MaxBackupCount = 77 };

        Assert.True(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change));
        Assert.NotNull(change);

        BetterSavesOptions after = change.ApplyTo(before);
        WatcherAnnouncement answer = new() { HeartbeatUnixMilliseconds = 1_795_000_000_000, Settings = after };

        Assert.True(change.HasSettings);
        Assert.Equal(string.Empty, InGameSettings.DescribeChanges(before, after));
        Assert.Equal(77, after.MaxBackupCount);
        Assert.Contains(new KeyValuePair<string, string>("settingsRevision", "9"), answer.ToPairs());
        Assert.Contains(new KeyValuePair<string, string>("saveGameBeforeBackup", "1"), answer.ToPairs());
    }

    [Fact]
    public void TheWatcherSaysNothingAboutTheStartWithWindowsWhenItDoesNotKnow()
    {
        WatcherAnnouncement announcement = new() { HeartbeatUnixMilliseconds = 1_795_000_000_000, Settings = new BetterSavesOptions() };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.False(valueMap.ContainsKey("startWithWindows"));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("maybe", null)]
    public void AChangeMayBeOnlyAboutTheStartWithWindows(string text, bool? expectedStart)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["settingsRevision"] = "9", ["startWithWindows"] = text };

        Assert.True(ModSettingsChange.TryCreate(valueMap, out ModSettingsChange? change));
        Assert.NotNull(change);

        Assert.Equal(expectedStart, change.StartsWithWindows);
        Assert.Equal(expectedStart is not null, change.HasSettings);
        Assert.Equal(string.Empty, InGameSettings.DescribeChanges(new BetterSavesOptions(), change.ApplyTo(new BetterSavesOptions())));
    }

    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "0")]
    public void OnlyTheLastAnnouncementSaysThatTheWatcherHasStopped(bool isStopped, string expectedText)
    {
        WatcherAnnouncement announcement = new() { HeartbeatUnixMilliseconds = 1_795_000_000_000, IsStopped = isStopped, Settings = new BetterSavesOptions() };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.Equal(expectedText, valueMap["stopped"]);
    }

    [Fact]
    public void AReportForAnotherProtocolOrWithoutASaveIsNotAReport()
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave" };

        Assert.True(ModReport.TryCreate(valueMap, out _));
        Assert.False(ModReport.TryCreate(new Dictionary<string, string>(valueMap) { ["protocol"] = "2" }, out _));
        Assert.False(ModReport.TryCreate(new Dictionary<string, string>(valueMap) { ["saveName"] = string.Empty }, out _));
        Assert.False(ModReport.TryCreate(new Dictionary<string, string>(valueMap) { ["saveName"] = @"..\..\Windows" }, out _));
    }

    [Theory]
    [InlineData("ok", SaveReply.SavedFull)]
    [InlineData("ok:live", SaveReply.SavedLive)]
    [InlineData("skipped:dead", SaveReply.SkippedDead)]
    [InlineData("skipped:danger", SaveReply.SkippedOther)]
    [InlineData("skipped:noplayer", SaveReply.SkippedOther)]
    [InlineData("failed:background", SaveReply.Failed)]
    [InlineData("", SaveReply.None)]
    public void AReportSaysHowTheLastRequestWasAnswered(string resultText, SaveReply expectedReply)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave", ["lastRequestResult"] = resultText };

        Assert.True(ModReport.TryCreate(valueMap, out ModReport? report));
        Assert.NotNull(report);
        Assert.Equal(expectedReply, report.LastRequestReply);
    }

    [Fact]
    public void AReportCarriesWhatTheLastLiveSaveCost()
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["gameMode"] = "Sandbox",
            ["saveName"] = "TestSave",
            ["lastLiveSaveRequestId"] = "1795000000123",
            ["lastLiveSaveUnixMs"] = "1795000000456",
            ["lastLiveSaveDurationMs"] = "84",
            ["lastLiveSavePartCount"] = "7",
            ["lastLiveSaveLongestPart"] = "farming",
            ["lastLiveSaveLongestPartMs"] = "3",
            ["lastLiveSaveFailedParts"] = "radio,fishing",
            ["lastLiveSaveFrameBeforeMs"] = "17",
            ["lastLiveSaveFrameDuringMs"] = "18"
        };

        Assert.True(ModReport.TryCreate(valueMap, out ModReport? report));
        Assert.NotNull(report);
        Assert.Equal(
            new LiveSaveCost
            {
                RequestId = 1_795_000_000_123,
                FinishedUnixMilliseconds = 1_795_000_000_456,
                DurationMilliseconds = 84,
                PartCount = 7,
                LongestPartName = "farming",
                LongestPartMilliseconds = 3,
                FailedPartNames = report.LastLiveSave?.FailedPartNames ?? [],
                LongestFrameBeforeMilliseconds = 17,
                LongestFrameDuringMilliseconds = 18
            },
            report.LastLiveSave);
        Assert.Equal(["radio", "fishing"], report.LastLiveSave?.FailedPartNames);
        Assert.True(report.LastLiveSave?.HasFrames);

        Assert.True(ModReport.TryCreate(new Dictionary<string, string> { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave" }, out ModReport? reportWithoutLiveSave));
        Assert.Null(reportWithoutLiveSave?.LastLiveSave);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData(null, false)]
    public void AReportSaysWhetherTheMomentSuitsTheFullSave(string? welcomeText, bool isExpectedWelcome)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave" };

        if (welcomeText is not null)
        {
            valueMap["fullSaveWelcome"] = welcomeText;
        }

        Assert.True(ModReport.TryCreate(valueMap, out ModReport? report));
        Assert.NotNull(report);
        Assert.Equal(isExpectedWelcome, report.IsFullSaveWelcome);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData(null, false)]
    public void AReportSaysWhetherTheGameIsPaused(string? pausedText, bool isExpectedPaused)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave" };

        if (pausedText is not null)
        {
            valueMap["gamePaused"] = pausedText;
        }

        Assert.True(ModReport.TryCreate(valueMap, out ModReport? report));
        Assert.NotNull(report);
        Assert.Equal(isExpectedPaused, report.IsGamePaused);
    }

    [Theory]
    [InlineData("alive", PlayerState.Alive)]
    [InlineData("dead", PlayerState.Dead)]
    [InlineData("", null)]
    public void AReportSaysWhetherTheCharacterIsAliveForTheBackupThatFollows(string playerStateText, PlayerState? expectedPlayerState)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave", ["playerState"] = playerStateText };

        Assert.True(ModReport.TryCreate(valueMap, out ModReport? report));
        Assert.NotNull(report);
        Assert.Equal(expectedPlayerState, report.Game.PlayerState);
    }

    [Theory]
    [InlineData("bite", CharacterInfection.Bite)]
    [InlineData("hidden", CharacterInfection.Hidden)]
    [InlineData("", null)]
    [InlineData("a word of a later version", null)]
    [InlineData(null, null)]
    public void AReportSaysWhetherAnInfectionWillKillTheCharacter(string? infectionText, CharacterInfection? expectedInfection)
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["gameMode"] = "Sandbox", ["saveName"] = "TestSave" };

        if (infectionText is not null)
        {
            valueMap["infection"] = infectionText;
        }

        Assert.True(ModReport.TryCreate(valueMap, out ModReport? report));
        Assert.NotNull(report);
        Assert.Equal(expectedInfection, report.Game.Infection);
    }

    [Fact]
    public void ACommandForABackupNamesItsSave()
    {
        Dictionary<string, string> valueMap = new() { ["protocol"] = "1", ["commandId"] = "1795000000123", ["command"] = "backup-now", ["save"] = "Sandbox/TestSave", ["backupFile"] = "ignored.zip" };

        Assert.True(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.NotNull(command);
        Assert.Equal(1_795_000_000_123, command.CommandId);
        Assert.Equal(ModCommandKind.BackupNow, command.Kind);
        Assert.Equal(new SaveIdentity("Sandbox", "TestSave"), command.Identity);
        Assert.Equal(string.Empty, command.BackupFileName);
    }

    [Fact]
    public void ACommandForARestoreNamesItsBackupByFileName()
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["commandId"] = "1795000000123",
            ["command"] = "restore",
            ["save"] = "Sandbox/TestSave",
            ["backupFile"] = "2026-12-02_07-04-59_scheduled_full.zip"
        };

        Assert.True(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.Restore, command.Kind);
        Assert.Equal("2026-12-02_07-04-59_scheduled_full.zip", command.BackupFileName);
    }

    [Theory]
    [InlineData(ModNoticeKind.Info, "info")]
    [InlineData(ModNoticeKind.Warning, "warn")]
    [InlineData(ModNoticeKind.Backup, "backup")]
    public void ANoticeSaysWhatItIsAboutInAWordTheModKnows(ModNoticeKind noticeKind, string expectedWord)
    {
        WatcherAnnouncement announcement = new()
        {
            HeartbeatUnixMilliseconds = 1_795_000_000_000,
            Settings = new BetterSavesOptions(),
            NoticeId = 9,
            NoticeKind = noticeKind,
            NoticeText = "Better Saves: backup 05:45 (live save)"
        };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.Equal(expectedWord, valueMap[ModProtocol.NOTICE_KIND_KEY]);
        Assert.Equal("9", valueMap[ModProtocol.NOTICE_ID_KEY]);
    }

    [Theory]
    [InlineData("2026-12-02_07-04-59_scheduled_full.zip")]
    [InlineData("")]
    public void ACommandToOpenTheFolderNamesItsSaveAndMayNameABackupByFileName(string backupFileName)
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["commandId"] = "1795000000123",
            ["command"] = "open-folder",
            ["save"] = "Sandbox/TestSave",
            ["backupFile"] = backupFileName
        };

        Assert.True(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.OpenFolder, command.Kind);
        Assert.Equal(new SaveIdentity("Sandbox", "TestSave"), command.Identity);
        Assert.Equal(backupFileName, command.BackupFileName);
    }

    [Theory]
    [InlineData("notes.zip")]
    [InlineData(@"..\2026-12-02_07-04-59_scheduled_full.zip")]
    [InlineData(@"C:\Elsewhere\2026-12-02_07-04-59_scheduled_full.zip")]
    [InlineData("Other/2026-12-02_07-04-59_scheduled_full.zip")]
    public void ACommandToOpenTheFolderNeverNamesAPathOrAFileThatIsNoBackup(string backupFileName)
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["commandId"] = "1795000000123",
            ["command"] = "open-folder",
            ["save"] = "Sandbox/TestSave",
            ["backupFile"] = backupFileName
        };

        Assert.False(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.Null(command);
    }

    [Fact]
    public void ACommandToDeleteTheBackupsNamesOnlyItsSave()
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["commandId"] = "1795000000123",
            ["command"] = "delete-backups",
            ["save"] = "Sandbox/TestSave",
            ["backupFile"] = "2026-12-02_07-04-59_scheduled_full.zip"
        };

        Assert.True(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.NotNull(command);
        Assert.Equal(ModCommandKind.DeleteBackups, command.Kind);
        Assert.Equal(new SaveIdentity("Sandbox", "TestSave"), command.Identity);
        Assert.Equal(string.Empty, command.BackupFileName);
    }

    [Theory]
    [InlineData("protocol", "2")]
    [InlineData("commandId", "0")]
    [InlineData("commandId", "1e300")]
    [InlineData("commandId", "soon")]
    [InlineData("command", "delete-everything")]
    [InlineData("save", "Sandbox")]
    [InlineData("save", @"Sandbox/..")]
    [InlineData("backupFile", "")]
    [InlineData("backupFile", "notes.zip")]
    [InlineData("backupFile", @"..\2026-12-02_07-04-59_scheduled_full.zip")]
    [InlineData("backupFile", @"C:\Elsewhere\2026-12-02_07-04-59_scheduled_full.zip")]
    [InlineData("backupFile", "Other/2026-12-02_07-04-59_scheduled_full.zip")]
    public void ACommandWithAPartThatCannotBeTrustedIsNotACommand(string key, string value)
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["commandId"] = "1795000000123",
            ["command"] = "restore",
            ["save"] = "Sandbox/TestSave",
            ["backupFile"] = "2026-12-02_07-04-59_scheduled_full.zip",
            [key] = value
        };

        Assert.False(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.Null(command);
    }

    [Fact]
    public void TheWatcherAnnouncesItsVersionTheListOfBackupsAndTheAnswerToACommand()
    {
        WatcherAnnouncement announcement = new()
        {
            HeartbeatUnixMilliseconds = 1_795_000_000_000,
            Settings = new BetterSavesOptions(),
            WatcherVersion = "1.2.0",
            BackupListRevision = 1_795_000_000_050,
            CommandId = 1_795_000_000_123,
            CommandState = ModCommandState.Failed,
            CommandText = "That backup no longer exists.",
            UpdateState = HelperUpdateState.Waiting
        };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.Equal("1.2.0", valueMap["watcherVersion"]);
        Assert.Equal("waiting", valueMap["updateState"]);
        Assert.Equal("1795000000050", valueMap["backupsRevision"]);
        Assert.Equal("1795000000123", valueMap["commandId"]);
        Assert.Equal("failed", valueMap["commandState"]);
        Assert.Equal("That backup no longer exists.", valueMap["commandText"]);

        Assert.Equal(new AnnouncedCommand(1_795_000_000_123, ModCommandState.Failed, "That backup no longer exists."), AnnouncedCommand.TryCreate(valueMap));
    }

    [Fact]
    public void TheReleaseThatTheModPassesOnNamesItsHelper()
    {
        Assert.Equal(new HelperRelease(new Version(1, 10, 0), RELEASE_FINGERPRINT), HelperRelease.TryCreate(CreateReleaseValueMap()));
    }

    [Theory]
    [InlineData("protocol", "2")]
    [InlineData("helperVersion", "")]
    [InlineData("helperVersion", "1.10")]
    [InlineData("helperVersion", "1.10.0.0")]
    [InlineData("helperVersion", "1.010.0")]
    [InlineData("helperVersion", " 1.10.0")]
    [InlineData("helperVersion", "1.10.-1")]
    [InlineData("helperVersion", "1.10.0/../../../other/releases")]
    [InlineData("helperSha256", "")]
    [InlineData("helperSha256", "3f6c1a9b")]
    [InlineData("helperSha256", "zz6c1a9be0d24c5a8a77b0e4b1d2f3a4c5d6e7f8091a2b3c4d5e6f708192a3b4")]
    public void AReleaseWithAnythingButAPlainVersionAndAFingerprintIsNotTaken(string key, string value)
    {
        Dictionary<string, string> valueMap = CreateReleaseValueMap();
        valueMap[key] = value;

        Assert.Null(HelperRelease.TryCreate(valueMap));
    }

    [Fact]
    public void TheListNamesTheGamesPictureOfABackupOnlyOnceItLiesWhereTheModLoadsIt()
    {
        SaveIdentity identity = new("Sandbox", "TestSave");
        DateTimeOffset createdUtc = new(2026, 12, 2, 5, 4, 59, TimeSpan.Zero);
        BackupListing listing = new()
        {
            Backup = new BackupDescriptor
            {
                FilePath = @"C:\Backups\Sandbox\TestSave\2026-12-02_07-04-59_scheduled_full.zip",
                Identity = identity,
                CreatedLocal = new DateTime(2026, 12, 2, 7, 4, 59),
                Kind = BackupKind.Scheduled,
                Completeness = SaveCompleteness.FullSave,
                SizeBytes = 1_000
            },
            CreatedUtc = createdUtc,
            Picture = new SavePicture(createdUtc.AddMinutes(-2), 150_000)
        };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(BackupListMessage.ToEntryPairs([listing], TimeZoneInfo.Utc)), out Dictionary<string, string> valueMap));

        Assert.Equal(string.Empty, valueMap["1.picture"]);
        Assert.Equal("0", valueMap["1.pictureUnixMs"]);

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(BackupListMessage.ToEntryPairs([listing with { PictureFileName = "better-saves-0123456789abcdef.png" }], TimeZoneInfo.Utc)), out valueMap));

        Assert.Equal("better-saves-0123456789abcdef.png", valueMap["1.picture"]);
        Assert.Equal(ModProtocol.ToText(createdUtc.AddMinutes(-2).ToUnixTimeMilliseconds()), valueMap["1.pictureUnixMs"]);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData(null, false)]
    public void ACommandSaysWhetherTheModIsDoneWithIt(string? handledValue, bool isExpectedHandled)
    {
        Dictionary<string, string> valueMap = new()
        {
            ["protocol"] = "1",
            ["commandId"] = "1795000000123",
            ["command"] = "restore",
            ["save"] = "Sandbox/TestSave",
            ["backupFile"] = "2026-12-02_07-04-59_scheduled_full.zip"
        };

        if (handledValue is not null)
        {
            valueMap["handled"] = handledValue;
        }

        Assert.True(ModCommand.TryCreate(valueMap, out ModCommand? command));
        Assert.NotNull(command);
        Assert.Equal(isExpectedHandled, command.IsHandledByMod);
    }

    [Fact]
    public void TheWatcherSaysWhetherItIsBusyAndUntilWhenARestoreWaits()
    {
        WatcherAnnouncement announcement = new()
        {
            HeartbeatUnixMilliseconds = 1_795_000_000_000,
            Settings = new BetterSavesOptions(),
            CommandId = 1_795_000_000_123,
            CommandState = ModCommandState.Ready,
            CommandDeadlineUnixMilliseconds = 1_795_000_180_000,
            CommandProgressPercent = 47,
            IsBusy = true
        };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.Equal("1", valueMap["busy"]);
        Assert.Equal("1795000180000", valueMap["commandDeadlineUnixMs"]);
        Assert.Equal("47", valueMap["commandProgress"]);

        Assert.True(ModProtocol.TryParse(ModProtocol.Format((announcement with { IsBusy = false, CommandDeadlineUnixMilliseconds = 0, CommandProgressPercent = null }).ToPairs()), out valueMap));

        Assert.Equal("0", valueMap["busy"]);
        Assert.Equal("0", valueMap["commandDeadlineUnixMs"]);
        Assert.Equal(string.Empty, valueMap["commandProgress"]);
    }

    [Fact]
    public void AnAnnouncementWithoutACommandHasNoAnswerToReadBack()
    {
        WatcherAnnouncement announcement = new() { HeartbeatUnixMilliseconds = 1_795_000_000_000, Settings = new BetterSavesOptions() };

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(announcement.ToPairs()), out Dictionary<string, string> valueMap));

        Assert.Equal(string.Empty, valueMap["commandState"]);
        Assert.Null(AnnouncedCommand.TryCreate(valueMap));
    }

    [Fact]
    public void TheListOfBackupsSaysWhatThePlayerNeedsToPickOne()
    {
        SaveIdentity identity = new("Sandbox", "Ελλάδα 1993");
        TimeZoneInfo twoHoursAhead = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(2), "Test", "Test");
        List<BackupListing> listings =
        [
            new()
            {
                Backup = new BackupDescriptor
                {
                    FilePath = @"C:\Backups\Sandbox\Ελλάδα 1993\2026-12-02_07-04-59_scheduled_full.zip",
                    Identity = identity,
                    CreatedLocal = new DateTime(2026, 12, 2, 7, 4, 59),
                    Kind = BackupKind.Scheduled,
                    Completeness = SaveCompleteness.FullSave,
                    SizeBytes = 23_282_810
                },
                CreatedUtc = new DateTimeOffset(2026, 12, 2, 5, 4, 59, 250, TimeSpan.Zero),
                Game = new GameSnapshotInfo { GameDateText = "1993-07-21 09:40", CharacterName = "Jane Doe", PlayerState = PlayerState.Dead, Infection = CharacterInfection.Bite }
            },
            new()
            {
                Backup = new BackupDescriptor
                {
                    FilePath = @"C:\Backups\Sandbox\Ελλάδα 1993\2026-12-02_06-00-00_sessionend_closed.zip",
                    Identity = identity,
                    CreatedLocal = new DateTime(2026, 12, 2, 6, 0, 0),
                    Kind = BackupKind.SessionEnd,
                    Completeness = SaveCompleteness.Closed,
                    SizeBytes = 100
                },
                CreatedUtc = new DateTimeOffset(2026, 12, 2, 4, 0, 0, TimeSpan.Zero)
            }
        ];

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(BackupListMessage.ToEntryPairs(listings, twoHoursAhead)), out Dictionary<string, string> valueMap));

        Assert.Equal("2", valueMap["count"]);
        Assert.Equal("Sandbox/Ελλάδα 1993", valueMap["1.save"]);
        Assert.Equal("2026-12-02_07-04-59_scheduled_full.zip", valueMap["1.file"]);
        Assert.Equal("1796187899250", valueMap["1.unixMs"]);
        Assert.Equal("2026-12-02 07:04", valueMap["1.timeText"]);
        Assert.Equal("scheduled", valueMap["1.why"]);
        Assert.Equal("full", valueMap["1.completeness"]);
        Assert.Equal("23282810", valueMap["1.sizeBytes"]);
        Assert.Equal("1993-07-21 09:40", valueMap["1.gameDateText"]);
        Assert.Equal("Jane Doe", valueMap["1.characterName"]);
        Assert.Equal("dead", valueMap["1.playerState"]);
        Assert.Equal("bite", valueMap["1.infection"]);

        // A backup made without the mod says nothing about the game, and the list leaves those values empty.
        Assert.Equal("sessionend", valueMap["2.why"]);
        Assert.Equal("closed", valueMap["2.completeness"]);
        Assert.Equal(string.Empty, valueMap["2.gameDateText"]);
        Assert.Equal(string.Empty, valueMap["2.characterName"]);
        Assert.Equal(string.Empty, valueMap["2.playerState"]);
        Assert.False(valueMap.ContainsKey("2.infection"));
    }

    [Fact]
    public void TheListOfBackupsNamesOnlyTheNewestOfASaveWithVeryManyBackups()
    {
        const int EXTRA_BACKUP_COUNT = 5;

        List<BackupListing> listings = [];
        DateTime newestLocal = new(2026, 12, 2, 12, 0, 0);
        string[] saveNames = ["First", "Second"];

        foreach (string saveName in saveNames)
        {
            for (int backupIndex = 0; backupIndex < BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE + EXTRA_BACKUP_COUNT; backupIndex++)
            {
                DateTime createdLocal = newestLocal.AddMinutes(-backupIndex);

                listings.Add(new BackupListing
                {
                    Backup = new BackupDescriptor
                    {
                        FilePath = Path.Combine(@"C:\Backups\Sandbox", saveName, BackupNaming.BuildFileName(createdLocal, BackupKind.Scheduled, SaveCompleteness.HotSave)),
                        Identity = new SaveIdentity("Sandbox", saveName),
                        CreatedLocal = createdLocal,
                        Kind = BackupKind.Scheduled,
                        Completeness = SaveCompleteness.HotSave,
                        SizeBytes = 1
                    },
                    CreatedUtc = new DateTimeOffset(createdLocal, TimeSpan.Zero)
                });
            }
        }

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(BackupListMessage.ToEntryPairs(listings, TimeZoneInfo.Utc)), out Dictionary<string, string> valueMap));

        int lastEntryNumber = BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE * 2;

        Assert.Equal(lastEntryNumber.ToString(), valueMap["count"]);
        Assert.Equal("Sandbox/First", valueMap[$"{BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE}.save"]);
        Assert.Equal("Sandbox/Second", valueMap[$"{BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE + 1}.save"]);
        Assert.Equal("2026-12-02 12:00", valueMap[$"{BackupListMessage.MAXIMUM_BACKUPS_PER_SAVE + 1}.timeText"]);
        Assert.False(valueMap.ContainsKey($"{lastEntryNumber + 1}.save"));
    }

    [Fact]
    public void TheListSaysOfAGoneGameWhetherItWasDeletedInTheGameAndWhenItsBackupsGo()
    {
        DateTimeOffset deletionTime = new(2027, 1, 26, 12, 0, 0, TimeSpan.Zero);
        BackupListing listing = new()
        {
            Backup = new BackupDescriptor
            {
                FilePath = @"C:\Backups\Sandbox\TestSave\2026-12-02_07-04-59_scheduled_full.zip",
                Identity = new SaveIdentity("Sandbox", "TestSave"),
                CreatedLocal = new DateTime(2026, 12, 2, 7, 4, 59),
                Kind = BackupKind.Scheduled,
                Completeness = SaveCompleteness.FullSave,
                SizeBytes = 1_000
            },
            CreatedUtc = new DateTimeOffset(2026, 12, 2, 5, 4, 59, TimeSpan.Zero)
        };
        BackupListing[] listings =
        [
            listing,
            listing with { Absence = new SaveAbsence(WasDeletedInGame: true, deletionTime) },
            listing with { Absence = new SaveAbsence(WasDeletedInGame: true, BackupsDeletedUtc: null) },
            listing with { Absence = new SaveAbsence(WasDeletedInGame: false, BackupsDeletedUtc: null) }
        ];

        Assert.True(ModProtocol.TryParse(ModProtocol.Format(BackupListMessage.ToEntryPairs(listings, TimeZoneInfo.Utc)), out Dictionary<string, string> valueMap));

        Assert.False(valueMap.ContainsKey("1.saveState"));
        Assert.False(valueMap.ContainsKey("1.backupsDeletedUnixMs"));
        Assert.Equal("deleted", valueMap["2.saveState"]);
        Assert.Equal(ModProtocol.ToText(deletionTime.ToUnixTimeMilliseconds()), valueMap["2.backupsDeletedUnixMs"]);
        Assert.Equal("deleted", valueMap["3.saveState"]);
        Assert.Equal("0", valueMap["3.backupsDeletedUnixMs"]);
        Assert.Equal("gone", valueMap["4.saveState"]);
        Assert.Equal("0", valueMap["4.backupsDeletedUnixMs"]);
    }

    private static Dictionary<string, string> CreateReleaseValueMap() => new()
    {
        ["protocol"] = "1",
        ["helperVersion"] = "1.10.0",
        ["helperSha256"] = RELEASE_FINGERPRINT
    };
}
