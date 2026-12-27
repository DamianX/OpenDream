using NUnit.Framework;
using OpenDreamClient.Interface.Controls;

namespace Content.Tests;

/// <summary>
/// Pages can tell which key was pressed. What a page's script does takes a browser to test, so these only cover what it's told.
/// </summary>
[TestFixture, TestOf(typeof(ControlBrowser))]
public sealed class BrowserKeysTests {
    [Test]
    public void EveryPageGetsKeyCodes() {
        var page = ControlBrowser.AddScripts("<html><body></body></html>", "");

        Assert.That(page, Does.Contain("fill('code'").And.Contain("fill('location'"));
    }
}
