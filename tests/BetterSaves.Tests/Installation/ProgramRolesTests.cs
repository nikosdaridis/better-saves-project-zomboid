using BetterSaves.Installation;

namespace BetterSaves.Tests.Installation;

public sealed class ProgramRolesTests
{
    private const string ANOTHER_ARGUMENT = "--something-else";

    [Fact]
    public void StartedWithoutAnArgumentAsAtLoginTheProgramWatches() =>
        Assert.Equal(ProgramRole.Watcher, ProgramRoles.Decide([]));

    [Fact]
    public void AskedToStopTheProgramDoesNotWatch() =>
        Assert.Equal(ProgramRole.Stop, ProgramRoles.Decide([ProgramRoles.STOP_OPTION]));

    [Fact]
    public void TheStopOptionIsFoundAmongOtherArgumentsAndInAnyCase()
    {
        Assert.Equal(ProgramRole.Stop, ProgramRoles.Decide([ANOTHER_ARGUMENT, ProgramRoles.STOP_OPTION.ToUpperInvariant()]));
        Assert.Equal(ProgramRole.Stop, ProgramRoles.Decide([ProgramRoles.STOP_OPTION, ANOTHER_ARGUMENT]));
    }

    [Fact]
    public void AskedToStartTheWatcherTheProgramDoesNotWatchItself() =>
        Assert.Equal(ProgramRole.Start, ProgramRoles.Decide([ProgramRoles.START_OPTION]));

    [Fact]
    public void TheStartOptionIsFoundAmongOtherArgumentsAndInAnyCase()
    {
        Assert.Equal(ProgramRole.Start, ProgramRoles.Decide([ANOTHER_ARGUMENT, ProgramRoles.START_OPTION.ToUpperInvariant()]));
        Assert.Equal(ProgramRole.Start, ProgramRoles.Decide([ProgramRoles.START_OPTION, ANOTHER_ARGUMENT]));
    }

    [Fact]
    public void AskedToStopAndToStartTheProgramStopsWhicheverComesFirst()
    {
        Assert.Equal(ProgramRole.Stop, ProgramRoles.Decide([ProgramRoles.START_OPTION, ProgramRoles.STOP_OPTION]));
        Assert.Equal(ProgramRole.Stop, ProgramRoles.Decide([ProgramRoles.STOP_OPTION, ProgramRoles.START_OPTION]));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("--stopped")]
    [InlineData("start")]
    [InlineData("--started")]
    [InlineData("--quiet")]
    public void AnyOtherArgumentLeavesTheProgramWatching(string argument) =>
        Assert.Equal(ProgramRole.Watcher, ProgramRoles.Decide([argument]));

    [Fact]
    public void TheResultIsShownOnlyWhenItIsAskedFor()
    {
        Assert.True(ProgramRoles.IsResultShown([ProgramRoles.STOP_OPTION, ProgramRoles.SHOW_RESULT_OPTION]));
        Assert.True(ProgramRoles.IsResultShown([ProgramRoles.SHOW_RESULT_OPTION.ToUpperInvariant(), ProgramRoles.START_OPTION]));

        // The installer runs these two, and a window would hold it up.
        Assert.False(ProgramRoles.IsResultShown([ProgramRoles.STOP_OPTION]));
        Assert.False(ProgramRoles.IsResultShown([ProgramRoles.START_OPTION]));
        Assert.False(ProgramRoles.IsResultShown([]));
    }

    [Theory]
    [InlineData(ProgramRole.Start, true, true, "Better Saves is on.")]
    [InlineData(ProgramRole.Start, false, true, "Better Saves could not start.")]
    [InlineData(ProgramRole.Stop, true, true, "Better Saves is off.")]
    [InlineData(ProgramRole.Stop, false, true, "Better Saves is still busy.")]
    public void TheResultBeginsWithHowBetterSavesIsNow(ProgramRole role, bool hasWorked, bool startsWithWindows, string expectedStart) =>
        Assert.StartsWith(expectedStart, ProgramRoles.DescribeResult(role, hasWorked, startsWithWindows), StringComparison.Ordinal);

    [Fact]
    public void OnlyAHelperThatStartsWithWindowsIsSaidToComeBackAfterARestart()
    {
        const string RESTART_TEXT = "restart your PC";

        Assert.Contains(RESTART_TEXT, ProgramRoles.DescribeResult(ProgramRole.Stop, hasWorked: true, startsWithWindows: true), StringComparison.Ordinal);
        Assert.DoesNotContain(RESTART_TEXT, ProgramRoles.DescribeResult(ProgramRole.Stop, hasWorked: true, startsWithWindows: false), StringComparison.Ordinal);
    }

    [Fact]
    public void AWatcherHasNoResultToShow() =>
        Assert.Throws<ArgumentOutOfRangeException>(static () => ProgramRoles.DescribeResult(ProgramRole.Watcher, hasWorked: true, startsWithWindows: true));
}
