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
