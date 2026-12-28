using System.Xml.Linq;
using BetterSaves.Installation;

namespace BetterSaves.Tests.Installation;

public sealed class InstallerPackageTests
{
    private const string PACKAGE_ELEMENT = "Package";
    private const string COMPONENT_ELEMENT = "Component";
    private const string PROPERTY_ELEMENT = "Property";
    private const string ICON_ELEMENT = "Icon";
    private const string FILE_ELEMENT = "File";
    private const string REGISTRY_VALUE_ELEMENT = "RegistryValue";
    private const string CUSTOM_ACTION_ELEMENT = "CustomAction";
    private const string MAJOR_UPGRADE_ELEMENT = "MajorUpgrade";
    private const string ID_ATTRIBUTE = "Id";
    private const string NAME_ATTRIBUTE = "Name";
    private const string GUID_ATTRIBUTE = "Guid";
    private const string UPGRADE_CODE_ATTRIBUTE = "UpgradeCode";
    private const string SCOPE_ATTRIBUTE = "Scope";
    private const string SOURCE_ATTRIBUTE = "Source";
    private const string SOURCE_FILE_ATTRIBUTE = "SourceFile";
    private const string FILE_REFERENCE_ATTRIBUTE = "FileRef";
    private const string COMMAND_ATTRIBUTE = "ExeCommand";
    private const string ARGUMENTS_ATTRIBUTE = "Arguments";
    private const string ROOT_ATTRIBUTE = "Root";
    private const string KEY_ATTRIBUTE = "Key";
    private const string VALUE_ATTRIBUTE = "Value";
    private const string SCHEDULE_ATTRIBUTE = "Schedule";
    private const string ALLOW_DOWNGRADES_ATTRIBUTE = "AllowDowngrades";
    private const string DIRECTORY_ATTRIBUTE = "Directory";
    private const string AFTER_ATTRIBUTE = "After";
    private const string EXECUTE_ATTRIBUTE = "Execute";
    private const string RETURN_ATTRIBUTE = "Return";
    private const string CURRENT_USER_ROOT = "HKCU";
    private const string CURRENT_USER_SCOPE = "perUser";
    private const string STOP_ACTION_ID = "StopWatcher";
    private const string START_ACTION_ID = "StartWatcher";
    private const string RESTART_ACTION_ID = "RestartWatcherOnRollback";
    private const string FAIL_ACTION_ID = "FailOnPurpose";
    private const string SCHEDULED_ACTION_ELEMENT = "Custom";
    private const string SET_PROPERTY_ELEMENT = "SetProperty";
    private const string ACTION_ATTRIBUTE = "Action";
    private const string CONDITION_ATTRIBUTE = "Condition";
    private const string SEQUENCE_ATTRIBUTE = "Sequence";
    private const string WHEN_A_VERSION_IS_INSTALLED = "Installed OR WIX_UPGRADE_DETECTED";
    private const string UNLESS_EVERYTHING_IS_REMOVED = "NOT REMOVE~=\"ALL\"";
    private const string INSTALL_DIRECTORY_ID = "INSTALLFOLDER";
    private const string REMOVAL_OF_THE_OLDER_VERSION = "RemoveExistingProducts";
    private const string STEP_THAT_WRITES_THE_REGISTRY = "WriteRegistryValues";
    private const string UNLESS_SOMETHING_IS_REMOVED = "NOT REMOVE";
    private const string REINSTALL_MODE_PROPERTY = "REINSTALLMODE";
    private const string EVERY_FILE_WHATEVER_IS_THERE = "amus";
    private const string REINSTALL_PROPERTY = "REINSTALL";
    private const string EVERYTHING = "ALL";
    private const string WHEN_INSTALLED_AND_NOT_REMOVED = "Installed AND NOT REMOVE AND NOT REINSTALL";
    private const string WITH_AND_WITHOUT_WINDOWS = "both";
    private const string CONDITIONAL_PART_START = "ifdef";
    private const string CONDITIONAL_PART_END = "endif";
    private const string FAILS_ON_PURPOSE_SWITCH = "FailsOnPurpose";
    private const string PROGRAMS_DIRECTORY_REFERENCE = "$(ProgramsDirectory)";
    private const string RUNS_WHILE_UNDOING = "rollback";
    private const string WAITED_FOR_AND_NEVER_FATAL = "ignore";
    private const string RUN_KEY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string STARTUP_DIRECTORY_ID = "StartupFolder";
    private const string START_MENU_DIRECTORY_ID = "ProgramMenuFolder";
    private const string SHORTCUT_ELEMENT = "Shortcut";
    private const string TARGET_ATTRIBUTE = "Target";
    private const string FILE_REFERENCE_START = "[#";
    private const string REMOVAL_AFTER_THE_INSTALL = "afterInstallFinalize";
    private const string ALLOWED = "yes";
    private const string INSTALLED_APPS_ICON_PROPERTY = "ARPPRODUCTICON";
    private const string RELEASED_UPGRADE_CODE = "F8E0CC73-C533-46F8-AB36-6AB27D390E85";
    private const string RELEASED_PROGRAMS_GUID = "A76553AE-C381-4AF6-954D-6EEC4BF31303";
    private const string RELEASED_SWITCHES_GUID = "4D63698E-32D9-4CA2-BC1C-CB782C10E226";
    private const string LICENCE_SOURCE = @"..\LICENSE";
    private const string SHORTCUT_FILE_EXTENSION = ".lnk";
    private const string CLIENT_SCRIPT_FILE_NAME = "BetterSavesClient.lua";

    private static readonly string[] ELEMENTS_THAT_ASK_OR_REFUSE = ["UI", "UIRef", "Dialog", "DialogRef", "WixUI", "Launch"];

    private readonly XDocument _package = InstallerSources.LoadPackage();
    private readonly string _watcherFileName = InstallerSources.WatcherFileName;

    [Fact]
    public void TheInstallerInstallsTheTwoProgramsAndTheirLicences()
    {
        string[] dotnetLicenceFileNames = InstallerSources.DotnetLicenceFileNames;
        string[] fileSources = [InstallerSources.CommandLineFileName, _watcherFileName, LICENCE_SOURCE, .. dotnetLicenceFileNames];

        Assert.NotEmpty(dotnetLicenceFileNames);
        Assert.Equal(
            fileSources.Order(StringComparer.Ordinal),
            _package.Descendants(InstallerSources.WIX_NAMESPACE + FILE_ELEMENT).Select(static file => InstallerSources.ReadAttribute(file, SOURCE_ATTRIBUTE)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void OpeningTheInstallerAsksNothing()
    {
        // Windows would ask for an administrator before an install for every user.
        Assert.Equal(CURRENT_USER_SCOPE, InstallerSources.ReadAttribute(FindPackage(), SCOPE_ATTRIBUTE));
        Assert.DoesNotContain(_package.Descendants(), static element => ELEMENTS_THAT_ASK_OR_REFUSE.Contains(element.Name.LocalName));
    }

    [Fact]
    public void TheIdsThatEveryLaterInstallerReliesOnStayTheSame()
    {
        Assert.Equal(RELEASED_UPGRADE_CODE, InstallerSources.ReadAttribute(FindPackage(), UPGRADE_CODE_ATTRIBUTE));
        Assert.Equal(
            [RELEASED_PROGRAMS_GUID, RELEASED_SWITCHES_GUID],
            _package.Descendants(InstallerSources.WIX_NAMESPACE + COMPONENT_ELEMENT).Select(static component => InstallerSources.ReadAttribute(component, GUID_ATTRIBUTE)));
    }

    [Fact]
    public void WhatTheFirstVersionDidNotHaveIsInAComponentOfItsOwnSoThatItsInstallerTakesItAway()
    {
        XElement switches = _package.Descendants(InstallerSources.WIX_NAMESPACE + COMPONENT_ELEMENT)
            .Single(static component => InstallerSources.ReadAttribute(component, GUID_ATTRIBUTE) == RELEASED_SWITCHES_GUID);

        Assert.Equal(
            [FindSwitch(ProgramRoles.START_OPTION), FindSwitch(ProgramRoles.STOP_OPTION)],
            switches.Elements(InstallerSources.WIX_NAMESPACE + SHORTCUT_ELEMENT));
        Assert.Empty(switches.Elements(InstallerSources.WIX_NAMESPACE + FILE_ELEMENT));
    }

    [Fact]
    public void TheWatcherStartsAtLoginThroughAShortcutThatAFailedInstallCannotLose()
    {
        XElement startShortcut = FindShortcut(STARTUP_DIRECTORY_ID);

        Assert.Equal($"[#{FindFileId(_watcherFileName)}]", InstallerSources.ReadAttribute(startShortcut, TARGET_ATTRIBUTE));

        Assert.All(_package.Descendants(InstallerSources.WIX_NAMESPACE + REGISTRY_VALUE_ELEMENT), static registryValue =>
        {
            Assert.Equal(CURRENT_USER_ROOT, InstallerSources.ReadAttribute(registryValue, ROOT_ATTRIBUTE));
            Assert.NotEqual(RUN_KEY_PATH, InstallerSources.ReadAttribute(registryValue, KEY_ATTRIBUTE), StringComparer.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void TheSwitchForTheStartWithWindowsLooksForTheShortcutThatTheInstallerMakes() =>
        Assert.Equal(WindowsStartupSwitch.SHORTCUT_FILE_NAME, InstallerSources.ReadAttribute(FindShortcut(STARTUP_DIRECTORY_ID), NAME_ATTRIBUTE) + SHORTCUT_FILE_EXTENSION);

    [Fact]
    public void TheStartMenuHasAnEntryThatGoesBackToABackupWithoutTheGame()
    {
        XElement startMenuEntry = Assert.Single(FindStartMenuEntries(), static entry => entry.Attribute(ARGUMENTS_ATTRIBUTE) is null);

        Assert.Equal($"[#{FindFileId(InstallerSources.CommandLineFileName)}]", InstallerSources.ReadAttribute(startMenuEntry, TARGET_ATTRIBUTE));
    }

    [Fact]
    public void TypingTheModsNameIntoTheStartMenuFindsEveryEntry()
    {
        string productName = InstallerSources.ReadAttribute(FindPackage(), NAME_ATTRIBUTE);

        Assert.All(FindStartMenuEntries(), entry => Assert.StartsWith(productName, InstallerSources.ReadAttribute(entry, NAME_ATTRIBUTE), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ProgramRoles.START_OPTION)]
    [InlineData(ProgramRoles.STOP_OPTION)]
    public void TheStartMenuSwitchesTheWatcherAndSaysHowItWent(string option)
    {
        XElement entry = FindSwitch(option);

        Assert.Equal($"[{INSTALL_DIRECTORY_ID}]{_watcherFileName}", InstallerSources.ReadAttribute(entry, TARGET_ATTRIBUTE));
        Assert.Equal($"{option} {ProgramRoles.SHOW_RESULT_OPTION}", InstallerSources.ReadAttribute(entry, ARGUMENTS_ATTRIBUTE));
    }

    /// <summary>
    /// The build of the installer refuses such a shortcut, and that build runs only once a release is made.
    /// </summary>
    [Fact]
    public void AShortcutNamesNoFileOfAnotherComponent()
    {
        Assert.All(_package.Descendants(InstallerSources.WIX_NAMESPACE + SHORTCUT_ELEMENT), static shortcut =>
        {
            string target = InstallerSources.ReadAttribute(shortcut, TARGET_ATTRIBUTE);
            IEnumerable<string> ownFiles = shortcut.Ancestors(InstallerSources.WIX_NAMESPACE + COMPONENT_ELEMENT)
                .Elements(InstallerSources.WIX_NAMESPACE + FILE_ELEMENT)
                .Select(static file => $"{FILE_REFERENCE_START}{InstallerSources.ReadAttribute(file, ID_ATTRIBUTE)}]");

            Assert.True(!target.StartsWith(FILE_REFERENCE_START, StringComparison.Ordinal) || ownFiles.Contains(target), $"{target} is a file of another component.");
        });
    }

    [Fact]
    public void TheGameNamesTheEntryThatStartsTheWatcherAsTheStartMenuDoes()
    {
        string clientScript = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, CLIENT_SCRIPT_FILE_NAME));

        Assert.Contains($"\"Open {InstallerSources.ReadAttribute(FindSwitch(ProgramRoles.START_OPTION), NAME_ATTRIBUTE)} in the Windows Start menu.\"", clientScript, StringComparison.Ordinal);
    }

    [Fact]
    public void TheListOfInstalledAppsShowsTheIconOfThePrograms()
    {
        XElement icon = Assert.Single(_package.Descendants(InstallerSources.WIX_NAMESPACE + ICON_ELEMENT));
        XElement iconProperty = _package.Descendants(InstallerSources.WIX_NAMESPACE + PROPERTY_ELEMENT)
            .Single(static property => InstallerSources.ReadAttribute(property, ID_ATTRIBUTE) == INSTALLED_APPS_ICON_PROPERTY);

        Assert.Equal(InstallerSources.ReadAttribute(icon, ID_ATTRIBUTE), InstallerSources.ReadAttribute(iconProperty, VALUE_ATTRIBUTE));
        Assert.Equal(InstallerSources.ProgramIconFileName, Path.GetFileName(InstallerSources.ReadAttribute(icon, SOURCE_FILE_ATTRIBUTE)));
    }

    [Fact]
    public void TheInstallerEndsTheWatcherWithTheOptionTheWatcherKnowsAndStartsItWithoutAny()
    {
        XElement stopAction = FindCustomAction(STOP_ACTION_ID);
        XElement startAction = FindCustomAction(START_ACTION_ID);

        Assert.Equal(WatcherCommand(ProgramRoles.STOP_OPTION), InstallerSources.ReadAttribute(stopAction, COMMAND_ATTRIBUTE));
        Assert.Equal(WatcherCommand(), InstallerSources.ReadAttribute(startAction, COMMAND_ATTRIBUTE));
        Assert.Equal(INSTALL_DIRECTORY_ID, InstallerSources.ReadAttribute(stopAction, DIRECTORY_ATTRIBUTE));
        Assert.Equal(INSTALL_DIRECTORY_ID, InstallerSources.ReadAttribute(startAction, DIRECTORY_ATTRIBUTE));
    }

    [Fact]
    public void NoActionNamesAFileOfThePackage()
    {
        Assert.DoesNotContain(
            _package.Descendants(InstallerSources.WIX_NAMESPACE + CUSTOM_ACTION_ELEMENT),
            static action => action.Attribute(FILE_REFERENCE_ATTRIBUTE) is not null);
    }

    [Fact]
    public void AfterAnInstallThatFailedTheWatcherIsStartedAgainByAProgramThatEnds()
    {
        XElement restartAction = FindCustomAction(RESTART_ACTION_ID);

        Assert.Equal(RUNS_WHILE_UNDOING, InstallerSources.ReadAttribute(restartAction, EXECUTE_ATTRIBUTE));
        Assert.Equal(WatcherCommand(ProgramRoles.START_OPTION), InstallerSources.ReadAttribute(restartAction, COMMAND_ATTRIBUTE));
        Assert.Equal(WAITED_FOR_AND_NEVER_FATAL, InstallerSources.ReadAttribute(restartAction, RETURN_ATTRIBUTE));
        Assert.Equal(INSTALL_DIRECTORY_ID, InstallerSources.ReadAttribute(restartAction, DIRECTORY_ATTRIBUTE));
    }

    [Fact]
    public void TheOlderVersionIsRemovedOnlyAfterTheNewOneIsInstalledSoAnUpdateThatFailsLeavesItInPlace()
    {
        XElement majorUpgrade = Assert.Single(_package.Descendants(InstallerSources.WIX_NAMESPACE + MAJOR_UPGRADE_ELEMENT));

        Assert.Equal(REMOVAL_AFTER_THE_INSTALL, InstallerSources.ReadAttribute(majorUpgrade, SCHEDULE_ATTRIBUTE));
    }

    [Fact]
    public void AnOldInstallerReplacesANewerVersionTooSoTheOneDownloadLinkAlwaysBringsTheWatcherBack()
    {
        XElement majorUpgrade = Assert.Single(_package.Descendants(InstallerSources.WIX_NAMESPACE + MAJOR_UPGRADE_ELEMENT));

        Assert.Equal(ALLOWED, InstallerSources.ReadAttribute(majorUpgrade, ALLOW_DOWNGRADES_ATTRIBUTE));
    }

    [Fact]
    public void EveryFileIsWrittenAgainSoAnUpdateReplacesTheProgramsOfTheVersionBefore()
    {
        XElement reinstallMode = FindPropertyStep(REINSTALL_MODE_PROPERTY);

        Assert.Equal(EVERY_FILE_WHATEVER_IS_THERE, InstallerSources.ReadAttribute(reinstallMode, VALUE_ATTRIBUTE));
    }

    [Fact]
    public void TheWatcherIsEndedWhereOneCanRunAndStartedAfterEveryInstallButNotAfterARemoval()
    {
        XElement scheduledStart = FindScheduledAction(START_ACTION_ID);

        Assert.Equal(WHEN_A_VERSION_IS_INSTALLED, InstallerSources.ReadAttribute(FindScheduledAction(STOP_ACTION_ID), CONDITION_ATTRIBUTE));
        Assert.Equal(WHEN_A_VERSION_IS_INSTALLED, InstallerSources.ReadAttribute(FindScheduledAction(RESTART_ACTION_ID), CONDITION_ATTRIBUTE));
        Assert.Equal(UNLESS_EVERYTHING_IS_REMOVED, InstallerSources.ReadAttribute(scheduledStart, CONDITION_ATTRIBUTE));
        Assert.Equal(REMOVAL_OF_THE_OLDER_VERSION, InstallerSources.ReadAttribute(scheduledStart, AFTER_ATTRIBUTE));
    }

    [Fact]
    public void ASecondRunOfTheVersionThatIsInstalledPutsBackWhatWentMissing()
    {
        XElement reinstall = FindPropertyStep(REINSTALL_PROPERTY);

        Assert.Equal(REINSTALL_PROPERTY, InstallerSources.ReadAttribute(reinstall, ID_ATTRIBUTE));
        Assert.Equal(EVERYTHING, InstallerSources.ReadAttribute(reinstall, VALUE_ATTRIBUTE));
        Assert.Equal(WHEN_INSTALLED_AND_NOT_REMOVED, InstallerSources.ReadAttribute(reinstall, CONDITION_ATTRIBUTE));
        Assert.Equal(WITH_AND_WITHOUT_WINDOWS, InstallerSources.ReadAttribute(reinstall, SEQUENCE_ATTRIBUTE));
    }

    [Fact]
    public void TheActionThatFailsOnPurposeIsOnlyReadForAPackageThatIsBuiltToFail()
    {
        XElement[] failingElements = [FindCustomAction(FAIL_ACTION_ID), FindScheduledAction(FAIL_ACTION_ID)];

        foreach (XElement failingElement in failingElements)
        {
            XProcessingInstruction? partStart = failingElement.NodesBeforeSelf().OfType<XProcessingInstruction>().LastOrDefault();
            XProcessingInstruction? partEnd = failingElement.NodesAfterSelf().OfType<XProcessingInstruction>().FirstOrDefault();

            Assert.NotNull(partStart);
            Assert.NotNull(partEnd);
            Assert.Equal(CONDITIONAL_PART_START, partStart.Target);
            Assert.Equal(FAILS_ON_PURPOSE_SWITCH, partStart.Data.Trim());
            Assert.Equal(CONDITIONAL_PART_END, partEnd.Target);
        }

        XElement scheduledFailure = FindScheduledAction(FAIL_ACTION_ID);

        Assert.Equal(STEP_THAT_WRITES_THE_REGISTRY, InstallerSources.ReadAttribute(scheduledFailure, AFTER_ATTRIBUTE));
        Assert.Equal(UNLESS_SOMETHING_IS_REMOVED, InstallerSources.ReadAttribute(scheduledFailure, CONDITION_ATTRIBUTE));
    }

    [Fact]
    public void EveryProgramsFolderGetsBuildFilesOfItsOwn()
    {
        Assert.Contains(PROGRAMS_DIRECTORY_REFERENCE, InstallerSources.InstallerBuildFilesDirectoryPath, StringComparison.Ordinal);
    }

    private string WatcherCommand(string? option = null) =>
        option is null ? $"\"[{INSTALL_DIRECTORY_ID}]{_watcherFileName}\"" : $"\"[{INSTALL_DIRECTORY_ID}]{_watcherFileName}\" {option}";

    private XElement FindPackage() =>
        Assert.Single(_package.Descendants(InstallerSources.WIX_NAMESPACE + PACKAGE_ELEMENT));

    private string FindFileId(string fileName) => InstallerSources.ReadAttribute(
        _package.Descendants(InstallerSources.WIX_NAMESPACE + FILE_ELEMENT).Single(file => InstallerSources.ReadAttribute(file, SOURCE_ATTRIBUTE) == fileName),
        ID_ATTRIBUTE);

    private XElement FindShortcut(string directoryId) => Assert.Single(FindShortcuts(directoryId));

    private IEnumerable<XElement> FindShortcuts(string directoryId) =>
        _package.Descendants(InstallerSources.WIX_NAMESPACE + SHORTCUT_ELEMENT).Where(shortcut => InstallerSources.ReadAttribute(shortcut, DIRECTORY_ATTRIBUTE) == directoryId);

    private IEnumerable<XElement> FindStartMenuEntries() => FindShortcuts(START_MENU_DIRECTORY_ID);

    private XElement FindSwitch(string option) =>
        Assert.Single(FindStartMenuEntries(), entry => entry.Attribute(ARGUMENTS_ATTRIBUTE)?.Value.StartsWith(option, StringComparison.Ordinal) == true);

    private XElement FindCustomAction(string actionId) =>
        _package.Descendants(InstallerSources.WIX_NAMESPACE + CUSTOM_ACTION_ELEMENT).Single(action => InstallerSources.ReadAttribute(action, ID_ATTRIBUTE) == actionId);

    private XElement FindPropertyStep(string propertyName) =>
        _package.Descendants(InstallerSources.WIX_NAMESPACE + SET_PROPERTY_ELEMENT).Single(propertyStep => InstallerSources.ReadAttribute(propertyStep, ID_ATTRIBUTE) == propertyName);

    private XElement FindScheduledAction(string actionId) =>
        _package.Descendants(InstallerSources.WIX_NAMESPACE + SCHEDULED_ACTION_ELEMENT).Single(scheduledAction => InstallerSources.ReadAttribute(scheduledAction, ACTION_ATTRIBUTE) == actionId);
}
