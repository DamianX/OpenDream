using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Graphics;
using Robust.Client.Input;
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
        	elem
        		name = "ANY"
        		command = ".output output down:[[*]]"
        	elem
        		name = "ANY+UP"
        		command = ".output output up:[[*]]"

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

        window "say"
        	elem "say"
        		type = MAIN
        		size = 380x30
        		is-visible = false
        	elem "browser"
        		type = BROWSER
        		size = 380x30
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
            IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();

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

    /// <summary>
    /// As in BYOND, a page in a browse() window can be typed in as soon as it opens, without clicking it first
    /// </summary>
    [Test]
    public async Task PageOfAnOpenedWindowGetsTheKeyboard() {
        await OnInterface(true, (interfaceManager, window) => {
            var (popup, page) = OpenPopup(interfaceManager);
            FocusWindow(interfaceManager, window);
            Assert.That(page.HasKeyboardFocus(), Is.False, "The window isn't in front yet");

            FocusWindow(interfaceManager, popup);
            Assert.That(page.HasKeyboardFocus());

            // After the player went back to the game, it's up to them
            page.ReleaseKeyboardFocus();
            FocusWindow(interfaceManager, popup);
            Assert.That(page.HasKeyboardFocus(), Is.False);

            // tgui keeps its windows and shows them again
            interfaceManager.WinSet("popup", "is-visible=false");
            interfaceManager.WinSet("popup", "is-visible=true");
            FocusWindow(interfaceManager, popup);
            Assert.That(page.HasKeyboardFocus());
        });
    }

    /// <summary>
    /// CM-SS13 does this with its say window, which is in the skin
    /// </summary>
    [Test]
    public async Task PageWithFocusGetsTheKeyboardWhenItsWindowIsShown([Values] bool setsFocus) {
        await OnInterface(true, (interfaceManager, _) => {
            var window = interfaceManager.Windows["say"];
            var page = Descendants(window.UIElement).OfType<WebViewControl>().Single();
            if (setsFocus)
                interfaceManager.WinSet("say.browser", "focus=true");
            Assert.That(page.HasKeyboardFocus(), Is.False);

            interfaceManager.WinSet("say", "is-visible=true");
            FocusWindow(interfaceManager, window);
            Assert.That(page.HasKeyboardFocus(), Is.EqualTo(setsFocus));
        });
    }

    [Test]
    public async Task PageGetsTheKeyboardAfterItsWindowIsShown() {
        await OnInterface(true, (interfaceManager, _) => {
            var window = interfaceManager.Windows["say"];
            interfaceManager.WinSet("say", "is-visible=true");
            interfaceManager.WinSet("say.browser", "focus=true");
            FocusWindow(interfaceManager, window);
            Assert.That(Descendants(window.UIElement).OfType<WebViewControl>().Single().HasKeyboardFocus());
        });
    }

    [Test]
    public async Task HiddenPageDoesNotGetTheKeyboard() {
        await OnInterface(true, (interfaceManager, _) => {
            interfaceManager.WinSet("browser1", "is-visible=false;focus=true");
            Assert.That(IoCManager.Resolve<IUserInterfaceManager>().KeyboardFocused, Is.Null);

            var (popup, page) = OpenPopup(interfaceManager);
            interfaceManager.WinSet("popup", "is-visible=false");
            FocusWindow(interfaceManager, popup);
            Assert.That(page.HasKeyboardFocus(), Is.False);
        });
    }

    [Test]
    public async Task PageDoesNotInterruptTypingInAPrompt() {
        await OnInterface(true, (interfaceManager, _) => {
            var (popup, page) = OpenPopup(interfaceManager);
            var prompt = new OSWindow();
            var typing = new LineEdit();
            prompt.AddChild(typing);
            prompt.Show();
            typing.GrabKeyboardFocus();

            FocusWindow(interfaceManager, popup);
            Assert.That(page.HasKeyboardFocus(), Is.False);
            Assert.That(typing.HasKeyboardFocus());
        });
    }

    [Test]
    public async Task PageInFrontGetsTheKeyboard() {
        await OnInterface(true, (interfaceManager, _) => {
            interfaceManager.WinSet("browser1", "focus=true");
            Assert.That(interfaceManager.WinGet("browser1", "focus", forceSnowflake: true), Is.EqualTo("true"));
        });
    }

    [Test]
    public async Task MapGetsTheKeyboardBack([Values] bool beforeTheWindowIsInFront) {
        await OnInterface(true, (interfaceManager, _) => {
            var (popup, page) = OpenPopup(interfaceManager);
            if (!beforeTheWindowIsInFront)
                FocusWindow(interfaceManager, popup);

            interfaceManager.WinSet("map", "focus=true");
            FocusWindow(interfaceManager, popup);

            Assert.That(page.HasKeyboardFocus(), Is.False);
            Assert.That(interfaceManager.WinGet("map", "focus", forceSnowflake: true), Is.EqualTo("true"));
        });
    }

    /// <summary>
    /// A player who's walking when a window opens doesn't keep walking once they let go of the key
    /// </summary>
    [NonParallelizable] // The names of keys are in a static dictionary
    [TestCase(false, true, "down:W up:W")]
    [TestCase(true, false, "")]
    [TestCase(false, false, "down:W up:W")]
    [TestCase(true, true, "")]
    public async Task ReleaseGoesWhereThePressWent(bool typingBefore, bool typingAfter, string expected) {
        await OnInterface(true, (interfaceManager, window) => {
            var (_, page) = OpenPopup(interfaceManager);
            var inputManager = IoCManager.Resolve<IInputManager>();
            var key = new KeyEventArgs(Keyboard.Key.W, false, false, false, false, false, 0);

            SetTyping(typingBefore);
            inputManager.KeyDown(key);
            SetTyping(typingAfter);
            inputManager.KeyUp(key);
            Assert.That(string.Join(' ', Outputs(window)), Is.EqualTo(expected));

            void SetTyping(bool typing) {
                if (typing)
                    page.GrabKeyboardFocus();
                else
                    page.ReleaseKeyboardFocus();
            }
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

        return Outputs(window).Last();
    }

    private static IEnumerable<string> Outputs(ControlWindow window) =>
        Descendants(window.ChildControls.OfType<ControlOutput>().Single().UIElement).OfType<RichTextLabel>()
            .Select(label => label.GetFormattedMessage()!.ToString());

    /// <summary>
    /// Does what the client does for browse(), which itself needs a server
    /// </summary>
    private static (ControlWindow Window, WebViewControl Page) OpenPopup(IDreamInterfaceManager interfaceManager) {
        var type = typeof(IDreamInterfaceManager).Assembly.GetType("OpenDreamClient.Interface.BrowsePopup")!;
        var popup = Activator.CreateInstance(type, "popup", new Vector2i(200, 200), IoCManager.Resolve<IClyde>().MainWindow);
        var window = (ControlWindow)type.GetField("WindowElement")!.GetValue(popup)!;
        interfaceManager.Windows.Add("popup", window);
        type.GetMethod("Open")!.Invoke(popup, []);

        return (window, Descendants(window.UIElement).OfType<WebViewControl>().Single());
    }

    /// <summary>
    /// Says that a window got the focus, which the headless client never does
    /// </summary>
    private static void FocusWindow(IDreamInterfaceManager interfaceManager, ControlWindow window) =>
        Invoke(interfaceManager, "OnWindowFocused", new WindowFocusedEventArgs(true, window.UIElement.Root!.Window!));

    private static void Invoke(IDreamInterfaceManager interfaceManager, string method, object argument) =>
        interfaceManager.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(interfaceManager, [argument]);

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
            clydeWindow.SetupGet(mock => mock.IsVisible).Returns(true);
            clydeWindow.SetupGet(mock => mock.IsFocused).Returns(isWindowFocused);
            var root = client.ResolveDependency<IUserInterfaceManager>().CreateWindowRoot(clydeWindow.Object);
            window.UIElement.Orphan();
            root.AddChild(window.UIElement);

            action(interfaceManager, window);
        });
    }
}
