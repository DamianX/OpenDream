using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests;

/// <summary>
/// The "focus" of controls, and the [[element.param]] that a skin's .output commands fill in
/// </summary>
[TestFixture]
public sealed class InterfaceFocusTests : ContentIntegrationTest {
    private const string Skin =
        """
        macro "macro"

        window "main"
        	elem "main"
        		type = MAIN
        		size = 640x480
        		is-default = true
        		macro = "macro"
        	elem "map"
        		type = MAP
        		size = 640x480
        		is-default = true
        	elem "browser1"
        		type = BROWSER
        		size = 200x200
        	elem "browser2"
        		type = BROWSER
        		size = 200x200
        	elem "input"
        		type = INPUT
        		size = 200x20
        	elem "label"
        		type = LABEL
        		size = 200x20
        		text = "two words"
        	elem "self"
        		type = LABEL
        		size = 200x20
        		text = "[[self.text]]"
        	elem "map2"
        		type = MAP
        		size = 100x100
        	elem "output"
        		type = OUTPUT
        		size = 200x200
        		is-default = true
        """;

    [TestCase(null, true, "map")]
    [TestCase("browser1", true, "browser1")]
    [TestCase("browser2", true, "browser2")]
    [TestCase("input", true, null)]
    [TestCase(null, false, null)] // In a popup or another program
    [TestCase("browser1", false, null)]
    public async Task OnlyTheControlWithTheKeyboardHasFocus(string typingIn, bool isWindowFocused, string expected) {
        await OnInterface(isWindowFocused, (interfaceManager, window) => {
            // The keyboard is what counts, not what the game asked for before
            foreach (var id in new[] { "map", "browser1", "browser2" })
                interfaceManager.WinSet(id, "focus=true");

            if (typingIn != null)
                Descendants(window.ChildControls.Single(control => control.Id.Value == typingIn).UIElement)
                    .First(control => control is WebViewControl or LineEdit).GrabKeyboardFocus();

            Assert.Multiple(() => {
                foreach (var id in new[] { "map", "browser1", "browser2" }) {
                    Assert.That(interfaceManager.WinGet(id, "focus", forceSnowflake: true), Is.EqualTo(id == expected ? "true" : "false"), id);
                    Assert.That(Output(interfaceManager, window, $"[[{id}.focus]]"), Is.EqualTo(id == expected ? "1" : "0"), id);
                }
            });
        });
    }

    [Test]
    public async Task OnlyTheVisibleMainMapHasFocus() {
        await OnInterface(true, (interfaceManager, _) => {
            Assert.That(interfaceManager.WinGet("map", "focus", forceSnowflake: true), Is.EqualTo("true"));
            Assert.That(interfaceManager.WinGet("map2", "focus", forceSnowflake: true), Is.EqualTo("false"));

            interfaceManager.WinSet("map", "is-visible=false");
            Assert.That(interfaceManager.WinGet("map", "focus", forceSnowflake: true), Is.EqualTo("false"));
        });
    }

    // Like the JSON that CM-SS13's say macros send
    [TestCase("{\"mapfocus\":[[map.focus]],\"lobbyfocus\":[[browser1.focus]]}", "{\"mapfocus\":1,\"lobbyfocus\":0}")]
    [TestCase("[[label.size]]", "200x20")]
    [TestCase("a[[label.text]]b", "atwo wordsb")] // Not another argument
    [TestCase("a b", "a b")]
    [TestCase("[[label.text as params]]", "two+words")]
    [TestCase("x[[self.text]][[map.focus]]", "x[[self.text]]1")] // What was filled in isn't looked up
    [TestCase("[1]", "[1]")]
    [TestCase("[[map.focus", "[[map.focus")]
    public async Task OutputFillsInEmbeddedWingets(string value, string expected) {
        await OnInterface(true, (interfaceManager, window) =>
            Assert.That(Output(interfaceManager, window, value), Is.EqualTo(expected)));
    }

    /// <summary>
    /// Runs an .output command, and returns what the control got
    /// </summary>
    private static string Output(IDreamInterfaceManager interfaceManager, ControlWindow window, string value) {
        interfaceManager.RunCommand($".output output {value}");

        return Descendants(window.ChildControls.OfType<ControlOutput>().Single().UIElement).OfType<RichTextLabel>().Last().GetFormattedMessage()!.ToString();
    }

    private static IEnumerable<Control> Descendants(Control control) => control.Children.SelectMany(Descendants).Prepend(control);

    private async Task OnInterface(bool isWindowFocused, Action<IDreamInterfaceManager, ControlWindow> action) {
        var client = StartClient(new ClientContentIntegrationOption {
            // The real one, which is internal
            ContentBeforeIoC = () => IoCManager.Instance!.Register(typeof(IDreamInterfaceManager),
                typeof(IDreamInterfaceManager).Assembly.GetType("OpenDreamClient.Interface.DreamInterfaceManager")!, overwrite: true)
        });
        await client.WaitIdleAsync();

        await client.WaitAssertion(() => {
            var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();
            interfaceManager.LoadInterfaceFromSource(Skin);
            var window = interfaceManager.DefaultWindow!;

            // The headless client's own window never has the focus
            var clydeWindow = new Mock<IClydeWindow>();
            clydeWindow.SetupGet(mock => mock.Id).Returns(new WindowId(1000));
            clydeWindow.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(640, 480));
            clydeWindow.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
            clydeWindow.SetupGet(mock => mock.IsFocused).Returns(isWindowFocused);
            var root = client.ResolveDependency<IUserInterfaceManager>().CreateWindowRoot(clydeWindow.Object);
            window.UIElement.Orphan();
            root.AddChild(window.UIElement);

            action(interfaceManager, window);
        });
    }
}
