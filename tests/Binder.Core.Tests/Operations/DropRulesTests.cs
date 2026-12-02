using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

public class DropRulesTests
{
    [Fact]
    public void SameDrive_Moves() =>
        Assert.Equal(TransferKind.Move, DropRules.ChooseKind(false, false, [@"D:\a\x.txt"], @"D:\b"));

    [Fact]
    public void OtherDrive_Copies() =>
        Assert.Equal(TransferKind.Copy, DropRules.ChooseKind(false, false, [@"C:\a\x.txt"], @"D:\b"));

    [Fact]
    public void Ctrl_ForcesCopy_Shift_ForcesMove()
    {
        Assert.Equal(TransferKind.Copy, DropRules.ChooseKind(ctrl: true, shift: false, [@"D:\a\x.txt"], @"D:\b"));
        Assert.Equal(TransferKind.Move, DropRules.ChooseKind(ctrl: false, shift: true, [@"C:\a\x.txt"], @"D:\b"));
    }

    [Fact]
    public void UnknownSources_Copy() => Assert.Equal(TransferKind.Copy, DropRules.ChooseKind(false, false, [], @"D:\b"));

    [Fact]
    public void DriveLetterCase_IsSameDrive() =>
        Assert.Equal(TransferKind.Move, DropRules.ChooseKind(false, false, [@"d:\a\x.txt"], @"D:\b"));

    [Fact]
    public void DropIntoOwnFolder_IsNoOp()
    {
        Assert.True(DropRules.IsNoOp([@"D:\a\x.txt", @"D:\a\y.txt"], @"D:\a"));
        Assert.True(DropRules.IsNoOp([@"D:\a\x.txt"], @"D:\a\"));
        Assert.False(DropRules.IsNoOp([@"D:\a\x.txt", @"D:\b\y.txt"], @"D:\a"));
        Assert.False(DropRules.IsNoOp([@"D:\a\x.txt"], @"D:\b"));
    }

    [Fact]
    public void DropFolderOntoItself_IsNoOp() => Assert.True(DropRules.IsNoOp([@"D:\a\sub"], @"D:\a\sub"));
}
