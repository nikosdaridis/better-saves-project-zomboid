using System.Runtime.Versioning;
using System.Security.AccessControl;
using BetterSaves.Infrastructure;

namespace BetterSaves.Tests.Infrastructure;

public sealed class CrossProcessLockTests
{
    private const string PURPOSE = "Tests";

    [Fact]
    public void ALockIsSeenWhileItIsHeldAndGoneAfterwards()
    {
        using TestWorkspace workspace = new();

        Assert.False(CrossProcessLock.IsHeld(PURPOSE, workspace.HomePath));

        using (CrossProcessLock.Acquire(PURPOSE, workspace.HomePath, TimeSpan.Zero))
        {
            Assert.True(CrossProcessLock.IsHeld(PURPOSE, workspace.HomePath));

            // The same folder spelled another way is the same lock.
            Assert.True(CrossProcessLock.IsHeld(PURPOSE, workspace.HomePath.ToUpperInvariant() + Path.DirectorySeparatorChar));
            Assert.False(CrossProcessLock.IsHeld(PURPOSE, workspace.RootPath));
        }

        Assert.False(CrossProcessLock.IsHeld(PURPOSE, workspace.HomePath));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void ALockThatThisProgramMayNotOpenIsHeld()
    {
        using TestWorkspace workspace = new();
        MutexSecurity noAccessForAnyone = new();
        noAccessForAnyone.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        using Mutex mutexOfAnAdministrator = MutexAcl.Create(initiallyOwned: false, CrossProcessLock.BuildName(PURPOSE, workspace.HomePath), out _, noAccessForAnyone);

        Assert.True(CrossProcessLock.IsHeld(PURPOSE, workspace.HomePath));
    }

    [Fact]
    public void ASecondHolderIsRefusedUntilTheFirstLetsGo()
    {
        using TestWorkspace workspace = new();
        CrossProcessLock firstLock = CrossProcessLock.Acquire(PURPOSE, workspace.HomePath, TimeSpan.Zero);

        // A lock belongs to the thread that took it, so the second holder has to be another thread.
        Exception? refusal = RunOnAnotherThread(() => CrossProcessLock.Acquire(PURPOSE, workspace.HomePath, TimeSpan.Zero).Dispose());

        Assert.IsType<TimeoutException>(refusal);

        firstLock.Dispose();

        Assert.Null(RunOnAnotherThread(() => CrossProcessLock.Acquire(PURPOSE, workspace.HomePath, TimeSpan.Zero).Dispose()));
    }

    [Fact]
    public void ALockWhoseHolderEndedWithoutLettingGoIsFreeForTheNext()
    {
        using TestWorkspace workspace = new();
        CrossProcessLock? leftBehindLock = null;

        RunOnAnotherThread(() => leftBehindLock = CrossProcessLock.Acquire(PURPOSE, workspace.HomePath, TimeSpan.Zero));

        Assert.Null(RunOnAnotherThread(() => CrossProcessLock.Acquire(PURPOSE, workspace.HomePath, TimeSpan.Zero).Dispose()));
        GC.KeepAlive(leftBehindLock);
    }

    private static Exception? RunOnAnotherThread(Action action)
    {
        Exception? thrownException = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (TimeoutException exception)
            {
                thrownException = exception;
            }
        });

        thread.Start();
        thread.Join();
        return thrownException;
    }
}
