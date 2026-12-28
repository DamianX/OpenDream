using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Prompts;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// A page in a window of its own gets the keyboard without being clicked, and one in the main window doesn't.
/// What a page's script says takes a browser to test, so these say it themselves.
/// </summary>
[TestFixture, TestOf(typeof(ControlBrowser))]
public sealed class BrowserKeyboardTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private int _lastId = 4000;
    private IUserInterfaceManager _uiManager = default!;
    private ControlBrowser _browser = default!;
    private IClydeWindow _window = default!;
    private bool _takesText;
    private bool _isInFront;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void Initialize() {
        IoCManager.Resolve<ISerializationManager>().Initialize();
        _uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        _uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(_uiManager, null);

        // The engine only makes this for a whole client. Headless, its browsers show nothing and run no scripts.
        var webViewManager = Activator.CreateInstance(typeof(WebViewControl).Assembly.GetType("Robust.Client.WebView.WebViewManager")!)!;
        var preInitialize = webViewManager.GetType().GetMethod("PreInitialize")!;
        preInitialize.Invoke(webViewManager, [IoCManager.Instance, Enum.Parse(preInitialize.GetParameters()[1].ParameterType, "Headless")]);
        IoCManager.BuildGraph();
    }

    [SetUp]
    public void OpenWindow() {
        _uiManager.ReleaseKeyboardFocus();
        _takesText = _isInFront = false;
        (_browser, _window) = Open();
    }

    [TearDown]
    public void CloseWindow() {
        ChangeFocus(false);
        _browser.Shutdown();
    }

    [Test]
    public void PageGetsTheKeyboardWithItsWindow() {
        Assert.That(_uiManager.KeyboardFocused, Is.Null); // The window opened in the background

        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);

        ChangeFocus(false);
        Assert.That(_uiManager.KeyboardFocused, Is.Null);
    }

    [Test]
    public void HiddenPageTakesNothing() {
        _browser.UIElement.Visible = false;
        ChangeFocus(true);

        Assert.That(_uiManager.KeyboardFocused, Is.Null);
    }

    [Test]
    public void ExplicitFocusSkipsHiddenPage([Values] bool inFront) {
        _isInFront = inFront;
        _browser.UIElement.Visible = false;
        var field = new LineEdit();
        var root = inFront ? _uiManager.GetWindowRoot(_window)! : _uiManager.RootControl;
        root.AddChild(field);
        field.GrabKeyboardFocus();

        try {
            _browser.SetProperty("focus", "true");
            Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));
        } finally {
            field.Orphan();
        }
    }

    [Test]
    public void PageHiddenBeforeItsWindowGetsFocusTakesNothing() {
        _browser.SetProperty("focus", "true");
        Mock.Get(_window).SetupGet(window => window.IsVisible).Returns(false);
        ChangeFocus(true);

        Assert.That(_uiManager.KeyboardFocused, Is.Null);
    }

    [TestCase("opening", false)]
    [TestCase("opening", true)]
    [TestCase("returning", false)]
    [TestCase("returning", true)]
    [TestCase("in front", true)]
    public void ExplicitMapFocusLeavesKeysToMacrosUntilTheWindowReturns(string state, bool osHasFocus) {
        var window = _browser.Window!;
        window.AddChild(new ControlDescriptorMap {
            Id = new DMFPropertyString("map"),
            Type = new DMFPropertyString("MAP"),
            Size = new DMFPropertySize(100, 100)
        });
        var map = window.ChildControls.OfType<ControlMap>().Single();
        IoCManager.Resolve<MainWindowFocus>().WasShown(_window);
        if (state != "opening") {
            _isInFront = true;
            ChangeFocus(true);
            Assert.That(PageHasKeyboard, Is.True);
            if (state == "returning") {
                _isInFront = false;
                ChangeFocus(false); // The engine will restore the page when the window returns
            }
        }

        _isInFront = osHasFocus; // The window's own focus can change before the engine delivers its event
        map.SetProperty("focus", "true");
        if (state != "in front") {
            _isInFront = true;
            ChangeFocus(true);
        }

        _browser.OnPageTextInput(true);
        Assert.That(_uiManager.KeyboardFocused, Is.Null);
        Assert.That(_takesText, Is.False);

        ChangeFocus(false);
        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void PageInTheMainWindowTakesNothing() {
        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.MainWindow).Returns(_window);
        typeof(ControlBrowser).GetField("_clyde", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_browser, clyde.Object);

        ChangeFocus(true);
        _browser.OnPageTextInput(true);

        Assert.That(_uiManager.KeyboardFocused, Is.Null);
        Assert.That(_takesText, Is.False);
    }

    /// <summary>
    /// A winset with focus=true. Behind another window, the page gets the keyboard once its own has come to the front.
    /// </summary>
    [Test]
    public void PageGetsTheKeyboardWhenTheGameSaysSo([Values] bool isInFront) {
        _isInFront = isInFront;

        _browser.SetProperty("focus", "false");
        Assert.That(PageHasKeyboard, Is.False);

        _browser.SetProperty("focus", "true");
        Assert.That(PageHasKeyboard, Is.EqualTo(isInFront));

        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void TypingElsewhereInTheWindowGoesOn() {
        var textBox = new LineEdit();
        _uiManager.GetWindowRoot(_window)!.AddChild(textBox);
        ChangeFocus(true);
        textBox.GrabKeyboardFocus();
        ChangeFocus(false);
        ChangeFocus(true);

        Assert.That(_uiManager.KeyboardFocused, Is.EqualTo(textBox));
    }

    /// <summary>
    /// Without the window's text input, a text field would hear the keys but nothing would be typed in it
    /// </summary>
    [Test]
    public void TextFieldCanBeTypedIn() {
        ChangeFocus(true);
        Assert.That(_takesText, Is.False);

        _browser.OnPageTextInput(true);
        Assert.That(_takesText, Is.True);

        _browser.OnPageTextInput(false);
        Assert.That(_takesText, Is.False);
    }

    /// <summary>
    /// The engine doesn't take the keyboard from a control in the main window when the first other window opens
    /// </summary>
    [Test]
    public void TypingInAnotherWindowIsOver() {
        var otherWindow = Open().Item2;
        var textBox = new LineEdit();
        _uiManager.GetWindowRoot(otherWindow)!.AddChild(textBox);
        textBox.GrabKeyboardFocus();

        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void EarlierPopupCannotCancelFocusInTheNextPopup([Values] bool typing, [Values] bool osHasFocus) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var (firstPage, first) = Open();
        try {
            var field = new LineEdit();
            var map = new Control();
            var root = _uiManager.GetWindowRoot(_window)!;
            root.AddChild(field);
            root.AddChild(map);

            // The second popup was used before. The engine will restore the page when it gets focus again.
            ChangeFocus(true);
            ChangeFocus(false);
            focus.WasShown(first);
            focus.WasShown(_window);
            _isInFront = osHasFocus; // Both focus events can already be queued
            focus.GiveKeyboard(typing ? field : map, typing ? field : null);
            Mock.Get(first).SetupGet(w => w.IsFocused).Returns(false);
            _isInFront = true; // Clyde has processed both activations by the time it dispatches the first
            ChangeFocus(true, first);
            ChangeFocus(false, first);
            ChangeFocus(true);

            if (typing)
                Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));
            else
                Assert.That(_uiManager.KeyboardFocused, Is.Null);
        } finally {
            firstPage.Shutdown();
            _uiManager.DestroyWindowRoot(first);
        }
    }

    [Test]
    public void PlayerCanActivateTheFirstOfTwoBackgroundPopups([Values] bool requestFocus, [Values] bool atOnce) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var (secondPage, second) = Open();
        try {
            Mock.Get(second).SetupGet(w => w.IsFocused).Returns(false);
            focus.WasShown(_window);
            focus.WasShown(second);
            if (requestFocus) {
                var field = new LineEdit();
                _uiManager.GetWindowRoot(second)!.AddChild(field);
                focus.GiveKeyboard(field, field);
            }

            // Neither popup got focus on opening. The player chose the first one on returning to the game.
            if (!atOnce)
                LongAfterOpening();
            _isInFront = true;
            ChangeFocus(true);
            Assert.That(PageHasKeyboard, Is.True);
        } finally {
            secondPage.Shutdown();
            _uiManager.DestroyWindowRoot(second);
        }
    }

    /// <summary>
    /// Only Windows lets the game bring the main window in front of a popup. Elsewhere, typing goes on in the popup until
    /// the player turns to the main window, but the macros get the keys right away.
    /// </summary>
    [Test]
    public void FocusInAWindowThatStaysBehindWaitsForThePlayer([Values] bool typing, [Values] bool popupJustOpened) {
        WithMainWindowBehind((focus, main, field, map) => {
            focus.WasShown(_window);
            if (popupJustOpened)
                focus.GiveKeyboard(typing ? field : map, typing ? field : null);
            _isInFront = true;
            ChangeFocus(false, main);
            ChangeFocus(true);
            if (!popupJustOpened) {
                Assert.That(PageHasKeyboard, Is.True);
                focus.GiveKeyboard(typing ? field : map, typing ? field : null);
            }

            Assert.That(PageHasKeyboard, Is.EqualTo(typing));
            if (!typing)
                Assert.That(_uiManager.KeyboardFocused, Is.Null);

            _isInFront = false;
            ChangeFocus(false);
            ChangeFocus(true, main);
            Assert.That(_uiManager.KeyboardFocused, Is.EqualTo(typing ? field : null));
        });
    }

    /// <summary>
    /// The engine can deliver the first popup's focus event before the second one has the focus
    /// </summary>
    [Test]
    public void EarlierPopupCannotCancelFocusInTheMainWindow([Values] bool typing) {
        var (firstPage, first) = Open();
        Mock.Get(first).SetupGet(w => w.IsFocused).Returns(false);
        try {
            WithMainWindowBehind((focus, main, field, map) => {
                focus.WasShown(first);
                focus.WasShown(_window);
                focus.GiveKeyboard(typing ? field : map, typing ? field : null);
                ChangeFocus(false, main);
                ChangeFocus(true, first);
                ChangeFocus(false, first);
                _isInFront = true;
                ChangeFocus(true);
                Assert.That(PageHasKeyboard, Is.EqualTo(typing)); // Nothing brings the main window forward here

                _isInFront = false;
                ChangeFocus(false);
                ChangeFocus(true, main);
                Assert.That(_uiManager.KeyboardFocused, Is.EqualTo(typing ? field : null));
            });
        } finally {
            firstPage.Shutdown();
            _uiManager.DestroyWindowRoot(first);
        }
    }

    [Test]
    public void PopupThatNeverTookTheFocusForgetsTheRequest() {
        WithMainWindowBehind((focus, main, _, map) => {
            focus.WasShown(_window);
            focus.GiveKeyboard(map, null);

            LongAfterOpening();
            _isInFront = true;
            ChangeFocus(false, main);
            ChangeFocus(true);
            Assert.That(PageHasKeyboard, Is.True);
        });
    }

    /// <summary>
    /// The window manager leaves the popup behind, and the player goes back to the main window
    /// </summary>
    [Test]
    public void ControlGetsTheKeyboardInAWindowThatTheFocusReturnsTo([Values] bool typing) {
        WithMainWindowBehind((focus, main, field, map) => {
            var before = new LineEdit();
            _uiManager.GetWindowRoot(main)!.AddChild(before);
            before.GrabKeyboardFocus();
            ChangeFocus(false, main);
            focus.WasShown(_window);
            focus.GiveKeyboard(typing ? field : map, typing ? field : null);
            ChangeFocus(true, main);
            Assert.That(_uiManager.KeyboardFocused, Is.EqualTo(typing ? field : null));
        });
    }

    /// <summary>
    /// Whatever the game asks for in the same moment, a prompt in front can be typed in
    /// </summary>
    [Test]
    public void PromptOpenedAlongWithARequestCanBeTypedIn(
        [Values("map, prompt", "field, prompt", "popup, its field, prompt", "popup, prompt, its field", "prompt, field", "map, popup, prompt")] string order) {
        WithMainWindowBehind((focus, main, field, map) => {
            var popupField = new LineEdit();
            _uiManager.GetWindowRoot(_window)!.AddChild(popupField);
            var host = new PromptHostWindow(main);
            var prompt = new TextPrompt("Title", "Message", "", false, null);
            Control? promptField = null;
            foreach (var step in order.Split(", ")) {
                if (step == "map")
                    focus.GiveKeyboard(map, null);
                else if (step == "field")
                    focus.GiveKeyboard(field, field);
                else if (step == "popup")
                    focus.WasShown(_window);
                else if (step == "its field")
                    focus.GiveKeyboard(popupField, popupField);
                else {
                    host.ShowPrompt(prompt);
                    promptField = _uiManager.KeyboardFocused;
                }
            }

            Assert.That(promptField?.Root?.Window, Is.SameAs(host.ClydeWindow));
            if (order == "map, popup, prompt") {
                ChangeFocus(true, main);
                ChangeFocus(false, main);
                ChangeFocus(true);
                ChangeFocus(false);
            } else if (order.StartsWith("popup")) {
                ChangeFocus(false, main);
                ChangeFocus(true);
                ChangeFocus(false);
            } else {
                ChangeFocus(true, main); // From when the request brought it forward
                ChangeFocus(false, main);
            }

            ChangeFocus(true, host.ClydeWindow);
            Assert.That(_uiManager.KeyboardFocused, Is.SameAs(promptField));

            prompt.Dismiss();
            host.Discard();
        });
    }

    /// <summary>
    /// The window manager can leave a new popup behind without the main window ever losing the focus
    /// </summary>
    [Test]
    public void FieldInFrontGetsTheKeyboardBeforeAPopupOpens() {
        WithMainWindowBehind((focus, main, field, _) => {
            focus.WasShown(_window);
            focus.GiveKeyboard(field, field);
            Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));

            // It was given already, so the player's own choice counts from then on
            _uiManager.ReleaseKeyboardFocus();
            ChangeFocus(false, main);
            LongAfterOpening();
            ChangeFocus(true, main);
            Assert.That(_uiManager.KeyboardFocused, Is.Null);
        });
    }

    [Test]
    public void RequestSurvivesAHitchWhileThePopupOpens() {
        WithMainWindowBehind((focus, main, _, map) => {
            focus.WasShown(_window);
            focus.GiveKeyboard(map, null);
            LongAfterOpening(frames: 1);
            _isInFront = true;
            ChangeFocus(false, main);
            ChangeFocus(true);
            Assert.That(_uiManager.KeyboardFocused, Is.Null);
        });
    }

    /// <summary>
    /// The engine gives the keyboard back to the page once it delivers the window's focus event
    /// </summary>
    [Test]
    public void FieldKeepsTheKeyboardWhenItsWindowsFocusEventIsLate() {
        ChangeFocus(true);
        ChangeFocus(false);
        var field = new LineEdit();
        _uiManager.GetWindowRoot(_window)!.AddChild(field);
        _isInFront = true;
        IoCManager.Resolve<MainWindowFocus>().GiveKeyboard(field, field);
        Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));

        ChangeFocus(true);
        Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));

        // The player goes on in the page, and then comes back to that
        _browser.UIElement.Children.OfType<WebViewControl>().Single().GrabKeyboardFocus();
        ChangeFocus(false);
        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void ControlAskedForDuringAPromptGetsTheKeyboardAfterIt([Values] bool typing) {
        WithMainWindowBehind((focus, main, _, _) => {
            var field = new LineEdit();
            var map = new Control();
            var root = _uiManager.GetWindowRoot(_window)!;
            root.AddChild(field);
            root.AddChild(map);
            _isInFront = true;
            ChangeFocus(false, main);
            ChangeFocus(true);
            Assert.That(PageHasKeyboard, Is.True);

            var host = new PromptHostWindow(main);
            var prompt = new TextPrompt("Title", "Message", "", false, null);
            focus.OpeningPrompt(host);
            host.ShowPrompt(prompt);
            _isInFront = false;
            ChangeFocus(false);
            ChangeFocus(true, host.ClydeWindow);

            focus.GiveKeyboard(typing ? field : map, typing ? field : null);
            prompt.Dismiss();
            ChangeFocus(false, host.ClydeWindow);
            _isInFront = true;
            ChangeFocus(true);
            Assert.That(_uiManager.KeyboardFocused, Is.EqualTo(typing ? field : null));
            host.Discard();
        });
    }

    [Test]
    public void HidingPopupCancelsItsPendingFocusRequest([Values] bool typing) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var field = new LineEdit();
        _uiManager.GetWindowRoot(_window)!.AddChild(field);
        Mock.Get(_window).SetupProperty(w => w.IsVisible, true);
        focus.WasShown(_window);
        focus.GiveKeyboard(field, typing ? field : null);
        focus.Hide(_window);
        focus.Show(_window);
        _isInFront = true;
        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void SwitchingToAnUnrelatedWindowCancelsPendingFocus() {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var field = new LineEdit();
        _uiManager.GetWindowRoot(_window)!.AddChild(field);
        focus.WasShown(_window);
        focus.GiveKeyboard(field, field);

        LongAfterOpening();
        var main = _uiManager.RootControl.Window;
        ChangeFocus(true, main);
        ChangeFocus(false, main);
        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void PromptOpenedImmediatelyAfterBrowseKeepsTheKeyboard() {
        IoCManager.Resolve<MainWindowFocus>().WasShown(_window);
        var host = new PromptHostWindow(IoCManager.Resolve<IClyde>().MainWindow);
        var prompt = new TextPrompt("Title", "Message", "", false, null);
        host.ShowPrompt(prompt);
        try {
            var field = (LineEdit)_uiManager.KeyboardFocused!;

            // Both windows have opened before the engine delivers the popup's focus event.
            ChangeFocus(true);
            Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));
            ChangeFocus(false);
            ChangeFocus(true, host.ClydeWindow);
            _uiManager.GetType().GetMethod("TextEntered")!.Invoke(_uiManager, [new TextEnteredEventArgs("a")]);
            Assert.That(field.Text, Is.EqualTo("a"));

            ChangeFocus(false, host.ClydeWindow);
            ChangeFocus(true);
            Assert.That(PageHasKeyboard, Is.True);
        } finally {
            prompt.Dismiss();
            host.Discard();
        }
    }

    /// <summary>
    /// What had the focus in the page gets it back with the window. A prompt has the keyboard before the window below hears
    /// that it lost the focus, so typing in a page's text field stopped after one.
    /// </summary>
    [TestCase("prompt", true)]
    [TestCase("nothing", true)]
    [TestCase("text box beside it", false)]
    public void PageGetsItsFocusBack(string lostTo, bool getsIt) {
        _isInFront = true;
        ChangeFocus(true);
        CheckFocus();

        if (lostTo == "nothing") {
            _uiManager.ReleaseKeyboardFocus();
        } else {
            var textBox = new LineEdit();
            _uiManager.GetWindowRoot(lostTo == "prompt" ? Open().Item2 : _window)!.AddChild(textBox);
            textBox.GrabKeyboardFocus();
        }

        CheckFocus();
        Assert.That(typeof(ControlBrowser).GetField("_refocusOnReturn", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_browser), Is.EqualTo(getsIt));

        void CheckFocus() => typeof(ControlBrowser).GetMethod("CheckFocus", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_browser, []);
    }

    [Test]
    public void EveryPageTellsWhetherItTakesText() {
        Assert.That(ControlBrowser.AddScripts("<html><body></body></html>", ""), Does.Contain("fetch('/opendream-text-input?'"));
    }

    /// <summary>
    /// Runs a test with a main window that nothing can bring in front of a popup, as on Linux. It has the focus at first.
    /// </summary>
    private void WithMainWindowBehind(Action<MainWindowFocus, IClydeWindow, LineEdit, Control> test) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var fields = new[] { "_clyde", "_steppingWindow", "IsWindows" }.Select(name => typeof(MainWindowFocus)
            .GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!).ToArray();
        var values = fields.Select(field => field.GetValue(focus)).ToArray();
        var (mainPage, main) = Open();
        mainPage.Shutdown();
        Mock.Get(main).SetupGet(mock => mock.IsFocused).Returns(false);
        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([main, _window]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(main);
        fields[0].SetValue(focus, clyde.Object);
        fields[1].SetValue(focus, null);
        fields[2].SetValue(focus, false);

        try {
            var field = new LineEdit();
            var map = new Control();
            var root = _uiManager.GetWindowRoot(main)!;
            root.AddChild(field);
            root.AddChild(map);
            ChangeFocus(true, main);
            test(focus, main, field, map);
        } finally {
            _uiManager.DestroyWindowRoot(main);
            for (var i = 0; i < fields.Length; i++)
                fields[i].SetValue(focus, values[i]);
        }
    }

    /// <summary>A window that hasn't taken the focus by now won't do so by itself</summary>
    private static void LongAfterOpening(uint frames = 100) => typeof(MainWindowFocus).GetField("_shownAt", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(IoCManager.Resolve<MainWindowFocus>(), (TimeSpan.FromHours(-1), unchecked(IoCManager.Resolve<IGameTiming>().CurFrame - frames)));

    private bool PageHasKeyboard => _uiManager.KeyboardFocused is WebViewControl page && page.Root?.Window == _window;

    /// <summary>In the order the client hears of it: the engine's UI first</summary>
    private void ChangeFocus(bool focused, IClydeWindow? window = null) {
        var args = new WindowFocusedEventArgs(focused, window ?? _window);

        foreach (var (type, target, name) in new (Type, object, string)[] {
                     (_uiManager.GetType(), _uiManager, "ClydeOnWindowFocused"),
                     (typeof(MainWindowFocus), IoCManager.Resolve<MainWindowFocus>(), "OnWindowFocused")
                 })
            type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, [args]);
    }

    private (ControlBrowser, IClydeWindow) Open() {
        var element = new ControlWindow(new WindowDescriptor("popup", [
            new ControlDescriptorBrowser {
                Id = new DMFPropertyString("browser"),
                Type = new DMFPropertyString("BROWSER"),
                Size = new DMFPropertySize(100, 100)
            }
        ]));
        element.CreateChildControls();

        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(_lastId++));
        window.SetupGet(mock => mock.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupGet(mock => mock.IsFocused).Returns(() => _isInFront);
        window.SetupGet(mock => mock.IsVisible).Returns(true);
        window.Setup(mock => mock.TextInputStart()).Callback(() => _takesText = true);
        window.Setup(mock => mock.TextInputStop()).Callback(() => _takesText = false);
        element.UIElement.Orphan();
        _uiManager.CreateWindowRoot(window.Object).AddChild(element.UIElement);

        return ((ControlBrowser)element.ChildControls.Single(), window.Object);
    }
}
