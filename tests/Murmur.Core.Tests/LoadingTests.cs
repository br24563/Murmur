namespace Murmur.Core.Tests;

public class LoadingTests
{
    private static Target[] List(params string[] all) => all.Select(a => a.Split(':')).Select(a => new Target(a[0], a[1])).ToArray();
    // What the AI was told in a failed check, when File Explorer had only begun to show itself.
    private static readonly Target[] Early = List("window button:Minimize", "window button:Maximize", "window button:Close", "button:Documents");
    private static readonly Target[] Bars = [.. Early, .. List("button:Back", "field:Address Bar", "field:Search Documents", "radio:Large Icons", "treeitem:Home")];

    [Fact] public void AFolderIsShownOnceItsFilesAreThere()
    {
        Assert.False(Loading.Shown(true, Early, false)); Assert.False(Loading.Shown(true, Bars, false));
        Assert.True(Loading.Shown(true, [.. Bars, .. List("listitem:apple")], false)); Assert.True(Loading.Shown(true, [.. Bars, .. List("row:apple")], false));
        Assert.True(Loading.Shown(true, Bars, true));   // it says that the folder is empty
    }

    [Fact] public void OnlyAWindowThatShowsTheFolderCountsAsOpened()
    {
        Assert.True(Launch.FolderArrived(true, true, false, 0));
        Assert.True(Launch.FolderArrived(true, true, true, 0));     // it was open already
        Assert.False(Launch.FolderArrived(true, false, true, 3000));   // an old window that came forward
        Assert.False(Launch.FolderArrived(true, null, true, 3000));
        Assert.False(Launch.FolderArrived(true, false, false, 100)); Assert.True(Launch.FolderArrived(true, false, false, Launch.FolderMs));   // new, but it does not say what it shows
        Assert.True(Launch.FolderArrived(true, null, false, 0));
        Assert.False(Launch.FolderArrived(false, true, false, 3000));   // the desktop, a dialog or another app
    }

    [Fact] public void OtherAppsAreShownWithTheirFirstControl()
    {
        Assert.True(Loading.Shown(false, Early, false)); Assert.False(Loading.Shown(false, Early[..3], false)); Assert.False(Loading.Shown(false, List("menu:System"), false));
    }

    [Fact] public void AFolderThatNeverShowsFilesDoesNotHoldARequestUpForLong()
    {
        Assert.False(Loading.BarsOnly(true, Early)); Assert.True(Loading.BarsOnly(true, Bars)); Assert.False(Loading.BarsOnly(false, Bars));
        Assert.True(Loading.IsFolder("explorer.exe", "CabinetWClass")); Assert.False(Loading.IsFolder("explorer.exe", "#32770")); Assert.False(Loading.IsFolder("notepad.exe", "CabinetWClass"));
    }
}
