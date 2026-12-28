using System.Runtime.Versioning;
using BetterSaves.Installation;
using Microsoft.Win32;

namespace BetterSaves.Tests.Installation;

[SupportedOSPlatform("windows")]
public sealed class WindowsStartupSwitchTests : IDisposable
{
    private const string SCRATCH_KEY_PATH_START = @"Software\better-saves-tests-";
    private const string SHORTCUT_FILE_NAME = "Better Saves.lnk";

    private readonly TestWorkspace _workspace = new();

    // Never the key of Windows itself, or a test would change how the PC of whoever runs it starts.
    private readonly string _approvalKeyPath = SCRATCH_KEY_PATH_START + Guid.NewGuid().ToString("N");
    private readonly string _shortcutFilePath;
    private readonly WindowsStartupSwitch _switch;

    public WindowsStartupSwitchTests()
    {
        _shortcutFilePath = Path.Combine(_workspace.RootPath, SHORTCUT_FILE_NAME);
        _switch = new WindowsStartupSwitch(_shortcutFilePath, _approvalKeyPath);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_approvalKeyPath, throwOnMissingSubKey: false);
        _workspace.Dispose();
    }

    [Fact]
    public void AfterTheInstallationItIsOnThoughWindowsHasNoValueYet()
    {
        MakeShortcut();

        Assert.True(_switch.IsOn);
        Assert.Null(ReadApproval());
    }

    [Fact]
    public void WithoutTheShortcutItIsOffAndCannotBeTurnedOn()
    {
        Assert.False(_switch.IsOn);
        Assert.Throws<FileNotFoundException>(() => _switch.Turn(isOn: true));
        Assert.Null(ReadApproval());
    }

    [Fact]
    public void TurnedOffAndOnItHoldsTheBytesThatTaskManagerWrites()
    {
        MakeShortcut();
        DateTime beforeTheChangeUtc = DateTime.UtcNow;

        _switch.Turn(isOn: false);

        Assert.False(_switch.IsOn);
        byte[]? offApproval = ReadApproval();
        Assert.NotNull(offApproval);
        Assert.Equal(12, offApproval.Length);
        Assert.Equal([3, 0, 0, 0], offApproval[..4]);
        Assert.InRange(DateTime.FromFileTimeUtc(BitConverter.ToInt64(offApproval, 4)), beforeTheChangeUtc, DateTime.UtcNow);

        _switch.Turn(isOn: true);

        Assert.True(_switch.IsOn);
        Assert.Equal([2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], ReadApproval());
    }

    // Windows writes further values than the two of Task Manager, and an odd first byte always means off.
    [Theory]
    [InlineData(2, true)]
    [InlineData(6, true)]
    [InlineData(3, false)]
    [InlineData(7, false)]
    public void WhatWasSwitchedInTaskManagerCounts(byte firstByte, bool isExpectedOn)
    {
        MakeShortcut();
        WriteApproval(new byte[] { firstByte, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);

        Assert.Equal(isExpectedOn, _switch.IsOn);
    }

    [Fact]
    public void AValueThatWindowsNeverWritesIsLikeNone()
    {
        MakeShortcut();
        WriteApproval(Array.Empty<byte>(), RegistryValueKind.Binary);

        Assert.True(_switch.IsOn);

        WriteApproval("off", RegistryValueKind.String);

        Assert.True(_switch.IsOn);
    }

    private void MakeShortcut() => File.WriteAllBytes(_shortcutFilePath, []);

    private byte[]? ReadApproval()
    {
        using RegistryKey? approvals = Registry.CurrentUser.OpenSubKey(_approvalKeyPath);
        return approvals?.GetValue(SHORTCUT_FILE_NAME) as byte[];
    }

    private void WriteApproval(object value, RegistryValueKind kind)
    {
        using RegistryKey approvals = Registry.CurrentUser.CreateSubKey(_approvalKeyPath);
        approvals.SetValue(SHORTCUT_FILE_NAME, value, kind);
    }
}
