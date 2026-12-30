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
    [InlineData(ProgramRole.Start)]
    [InlineData(ProgramRole.Stop)]
    public void APressThatDidItsWorkSaysNothing(ProgramRole role) =>
        Assert.Null(ProgramRoles.DescribeResult(role, SwitchResult.Done));

    [Theory]
    [InlineData(ProgramRole.Start, SwitchResult.AlreadySo, "Better Saves is already running.")]
    [InlineData(ProgramRole.Stop, SwitchResult.AlreadySo, "Better Saves is not running.")]
    [InlineData(ProgramRole.Start, SwitchResult.Failed, "Better Saves could not start.\n\nInstall the helper again.")]
    [InlineData(ProgramRole.Stop, SwitchResult.Failed, "Better Saves is still busy.\n\nIt turns itself off once it is done.")]
    public void APressThatChangedNothingSaysWhy(ProgramRole role, SwitchResult result, string expectedText) =>
        Assert.Equal(expectedText, ProgramRoles.DescribeResult(role, result));

    [Theory]
    [InlineData(SwitchResult.Done)]
    [InlineData(SwitchResult.AlreadySo)]
    [InlineData(SwitchResult.Failed)]
    public void AWatcherHasNoResultToShow(SwitchResult result) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ProgramRoles.DescribeResult(ProgramRole.Watcher, result));
}
