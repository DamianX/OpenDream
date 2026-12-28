using System;
using System.Collections.Generic;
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
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// Closing one of the game's windows gives the focus to the main window, never to another program's.
/// The focus=true of a control gives it to that control's window.
/// </summary>
[TestFixture]
public sealed class MainWindowFocusTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private readonly List<string> _steps = [];
    private int _lastId = 2000;
    private bool _isFocused;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void Initialize() {
        IoCManager.Resolve<ISerializationManager>().Initialize(); // Winsets go through it

        // Gives the prompt a font
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(uiManager, null);
    }

    [SetUp]
    public void UseMockedWindows() {
        var steppingWindow = new OSWindow();
        UseMockedWindow(steppingWindow, "step");
        steppingWindow.Create();
        _steps.Clear();

        SetField(typeof(MainWindowFocus), IoCManager.Resolve<MainWindowFocus>(), "_steppingWindow", steppingWindow);
    }

    [Test]
    public void SteppingWindowIsOneThatWindowsLeavesForItsOwner() {
        var focus = new MainWindowFocus { IsWindows = true };
        IoCManager.InjectDependencies(focus);
        focus.Prepare();

        var steppingWindow = (OSWindow)typeof(MainWindowFocus)
            .GetField("_steppingWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(focus)!;
        Assert.That(steppingWindow.ClydeWindow, Is.Not.Null);
        Assert.That(steppingWindow.Owner, Is.EqualTo(IoCManager.Resolve<IClyde>().MainWindow));
        Assert.That(steppingWindow.WindowStyles, Is.EqualTo(OSWindowStyles.NoTitleBar));
    }

    /// <summary>
    /// The window that takes the focus has to be shown before the one that has it goes away: otherwise Windows has
    /// given another program the focus by then, and doesn't let the game take it back
    /// </summary>
    [Test]
    public void ClosedPopupGivesTheFocusToTheMainWindow([Values] bool byPlayer) {
        _isFocused = true;
        var popup = OpenPopup();

        if (byPlayer)
            popup.CreateWindow().Close();
        else
            popup.CloseChildWindow();

        Assert.That(_steps, Is.EqualTo(new[] { "show step", "close popup", "hide step" }));
    }

    /// <summary>
    /// The new window is in front already, but the engine doesn't know yet that the old one has lost the focus
    /// </summary>
    [Test]
    public void PopupThatReplacesAnotherKeepsTheFocus([Values] bool hide) {
        _isFocused = true;
        var popup = OpenPopup();
        var next = CreateMock("next").Object;
        var focus = IoCManager.Resolve<MainWindowFocus>();
        focus.Show(next);
        _steps.Clear();

        if (hide)
            popup.SetProperty("is-visible", "false");
        else
            popup.CloseChildWindow();

        Assert.That(_steps, Is.EqualTo(new[] { hide ? "hide popup" : "close popup" }));
        focus.WasShown(null);
    }

    [Test]
    public void HiddenPopupGivesTheFocusToTheMainWindow() {
        _isFocused = true;
        var popup = OpenPopup();

        popup.SetProperty("is-visible", "false");

        Assert.That(_steps, Is.EqualTo(new[] { "show step", "hide popup", "hide step" }));
    }

    [Test]
    public void AnsweredPromptGivesTheFocusToTheMainWindow() {
        _isFocused = true;
        var host = new PromptHostWindow(new Mock<IClydeWindow>().Object);
        UseMockedWindow(host, "prompt");
        var prompt = new TextPrompt("Title", "Message", "", false, null);
        host.ShowPrompt(prompt);
        _steps.Clear();

        prompt.Dismiss();

        Assert.That(_steps, Is.EqualTo(new[] { "show step", "hide prompt", "hide step" }));
    }

    /// <summary>
    /// The player may be typing in the window below, and would type into the game's macros if that got the focus
    /// </summary>
    [TestCase("", true)]
    [TestCase("stale loss", true)]
    [TestCase("lost and got back", false)]
    [TestCase("popup closed", false)]
    [TestCase("popup without focus", false)]
    [TestCase("main window", false)]
    public void PromptOverPopupGoesBackToIt(string change, bool goesBack) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var below = new Mock<IClydeWindow>();
        var isVisible = true;
        below.SetupGet(mock => mock.IsVisible).Returns(() => isVisible);
        below.SetupGet(mock => mock.IsFocused).Returns(change != "popup without focus");

        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([below.Object]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(change == "main window" ? below.Object : new Mock<IClydeWindow>().Object);
        var realClyde = IoCManager.Resolve<IClyde>();
        SetField(typeof(MainWindowFocus), focus, "_clyde", clyde.Object);

        try {
            _isFocused = true;
            var host = new PromptHostWindow(new Mock<IClydeWindow>().Object);
            UseMockedWindow(host, "prompt");
            var prompt = new TextPrompt("Title", "Message", "", false, null);
            host.ShowPrompt(prompt);
            _steps.Clear();

            if (change == "stale loss")
                SetFocused(false);
            SetFocused(true);
            if (change == "lost and got back") {
                SetFocused(false);
                SetFocused(true);
            }

            if (change == "popup closed")
                isVisible = false;

            prompt.Dismiss();
            Assert.That(_steps, Is.EqualTo(goesBack ? new[] { "hide prompt" } : new[] { "show step", "hide prompt", "hide step" }));

            void SetFocused(bool value) => ChangeFocus(host, value);
        } finally {
            SetField(typeof(MainWindowFocus), focus, "_clyde", realClyde);
        }
    }

    [Test]
    public void TypingGoesOnInThePromptBelow([Values] bool isFocused) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var realClyde = IoCManager.Resolve<IClyde>();
        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(new Mock<IClydeWindow>().Object);
        SetField(typeof(MainWindowFocus), focus, "_clyde", clyde.Object);

        try {
            _isFocused = true;
            var (_, firstHost) = Open("first");
            var typing = uiManager.KeyboardFocused;
            Assert.That(typing?.Root?.Window, Is.EqualTo(firstHost.ClydeWindow));

            clyde.SetupGet(mock => mock.AllWindows).Returns([firstHost.ClydeWindow!]);
            var (second, secondHost) = Open("second");
            ChangeFocus(secondHost, true);
            Assert.That(uiManager.KeyboardFocused?.Root?.Window, Is.EqualTo(secondHost.ClydeWindow));

            second.Dismiss();
            ChangeFocus(secondHost, false);
            if (!isFocused)
                ChangeFocus(Open("third").Item2, true); // Not where a window manager was expected to go
            uiManager.ReleaseKeyboardFocus();

            ChangeFocus(firstHost, true);
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(isFocused ? typing : null));
        } finally {
            SetField(typeof(MainWindowFocus), focus, "_clyde", realClyde);
            uiManager.ReleaseKeyboardFocus();
        }

        (PromptWindow, PromptHostWindow) Open(string name) {
            var host = new PromptHostWindow(new Mock<IClydeWindow>().Object);
            UseMockedWindow(host, name);
            var prompt = new TextPrompt("Title", "Message", "", false, null);
            host.ShowPrompt(prompt);
            return (prompt, host);
        }
    }

    private static void ChangeFocus(OSWindow window, bool focused) => ChangeFocus(window.ClydeWindow!, focused);

    private static void ChangeFocus(IClydeWindow window, bool focused) => typeof(MainWindowFocus)
        .GetMethod("OnWindowFocused", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(IoCManager.Resolve<MainWindowFocus>(), [new WindowFocusedEventArgs(focused, window)]);

    [Test]
    public void InputOnlyTakesTheKeyboardWhenVisible([Values] bool inFront) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var isWindows = focus.IsWindows;
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var popup = CreateMock("popup").Object;
        var root = uiManager.CreateWindowRoot(popup);
        var window = new ControlWindow(new WindowDescriptor("popup") { IsVisible = new DMFPropertyBool(false) });
        var input = new ControlInput(new ControlDescriptorInput { Id = new DMFPropertyString("input") }, window);
        var field = input.CommandTextBox!;
        var before = new LineEdit();
        uiManager.RootControl.AddChild(before);
        try {
            focus.IsWindows = true; // Elsewhere, a field that's waiting for typing goes on waiting
            before.GrabKeyboardFocus();
            input.SetProperty("focus", "true"); // The window hasn't been created yet
            Assert.That(uiManager.KeyboardFocused, Is.SameAs(before));

            root.AddChild(input.UIElement);
            input.SetProperty("focus", "true"); // The window exists but is hidden
            Assert.That(uiManager.KeyboardFocused, Is.SameAs(before));

            popup.IsVisible = true;
            _isFocused = inFront;
            field.WaitForTyping();
            input.SetProperty("focus", "true");
            if (!inFront) {
                Assert.That(uiManager.KeyboardFocused, Is.Null);
                Assert.That(field.IsWaiting, Is.True);
                _isFocused = true;
                ChangeFocus(popup, true);
            }

            Assert.That(uiManager.KeyboardFocused, Is.SameAs(field));
            Assert.That(field.IsWaiting, Is.False);
        } finally {
            focus.IsWindows = isWindows;
            before.Orphan();
            uiManager.DestroyWindowRoot(popup);
        }
    }

    /// <summary>
    /// A control's focus=true brings its window to the front, and no control that had the keyboard there before gets it back
    /// </summary>
    [Test]
    public void ControlThatGetsTheFocusBringsTheMainWindowForward([Values("popup", "main window", "other program")] string front, [Values] bool typing) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var realClyde = IoCManager.Resolve<IClyde>();
        var mainWindow = new Mock<IClydeWindow>();
        mainWindow.SetupGet(mock => mock.IsVisible).Returns(true);
        mainWindow.SetupGet(mock => mock.Id).Returns(new WindowId(_lastId++));
        mainWindow.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        mainWindow.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        var popup = CreateMock("popup").Object;
        popup.IsVisible = true;
        _isFocused = front == "popup";
        mainWindow.SetupGet(mock => mock.IsFocused).Returns(front == "main window");

        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([mainWindow.Object, popup]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(mainWindow.Object);
        SetField(typeof(MainWindowFocus), focus, "_clyde", clyde.Object);
        var root = uiManager.CreateWindowRoot(mainWindow.Object);

        try {
            var map = new Control();
            var before = new LineEdit();
            var textBox = new LineEdit();
            root.AddChild(map);
            root.AddChild(before);
            root.AddChild(textBox);
            before.GrabKeyboardFocus();
            if (front != "main window")
                ChangeFocus(mainWindow.Object, false);
            _steps.Clear();

            focus.GiveKeyboard(typing ? textBox : map, typing ? textBox : null);
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(typing && front == "main window" ? textBox : null));
            Assert.That(_steps, Is.EqualTo(front == "popup" ? new[] { "show step", "hide step" } : []));

            if (front == "main window")
                return;

            // What the engine does before the game hears of it
            before.GrabKeyboardFocus();
            ChangeFocus(mainWindow.Object, true);
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(typing ? textBox : null));

            // That was for once
            ChangeFocus(mainWindow.Object, false);
            before.GrabKeyboardFocus();
            ChangeFocus(mainWindow.Object, true);
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(before));
        } finally {
            uiManager.ReleaseKeyboardFocus();
            ChangeFocus(mainWindow.Object, true);
            uiManager.DestroyWindowRoot(mainWindow.Object);
            SetField(typeof(MainWindowFocus), focus, "_clyde", realClyde);
        }
    }

    /// <summary>
    /// A window that opens takes the focus a moment later, and then gives it to what the game asked for since
    /// </summary>
    [Test]
    public void ControlGetsTheFocusFromAPopupThatOpenedJustBefore([Values] bool typing, [Values] bool opensAnother, [Values] bool earlierPopup) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var realClyde = IoCManager.Resolve<IClyde>();
        var mainWindow = new Mock<IClydeWindow>();
        mainWindow.SetupGet(mock => mock.IsVisible).Returns(true);
        mainWindow.SetupGet(mock => mock.Id).Returns(new WindowId(_lastId++));
        mainWindow.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        mainWindow.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        var popup = CreateMock("popup").Object;
        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([mainWindow.Object, popup]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(mainWindow.Object);
        SetField(typeof(MainWindowFocus), focus, "_clyde", clyde.Object);
        var root = uiManager.CreateWindowRoot(mainWindow.Object);

        try {
            var textBox = new LineEdit();
            var map = new Control();
            root.AddChild(textBox);
            root.AddChild(map);
            _isFocused = false;
            var earlier = CreateMock("earlier");
            earlier.SetupGet(w => w.IsFocused).Returns(false);
            if (earlierPopup)
                focus.Show(earlier.Object);
            focus.Show(popup);
            focus.GiveKeyboard(typing ? textBox : map, typing ? textBox : null);
            if (opensAnother)
                focus.WasShown(popup);
            _steps.Clear();

            _isFocused = true;
            ChangeFocus(mainWindow.Object, false);
            if (earlierPopup) {
                ChangeFocus(earlier.Object, true);
                ChangeFocus(earlier.Object, false);
                Assert.That(_steps, Is.Empty);
            }
            ChangeFocus(popup, true);
            Assert.That(_steps, Is.EqualTo(opensAnother ? [] : new[] { "show step", "hide step" }));

            uiManager.ReleaseKeyboardFocus(); // The popup's page had it
            ChangeFocus(mainWindow.Object, true);
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(typing && !opensAnother ? textBox : null));

            // That was for once
            _steps.Clear();
            ChangeFocus(mainWindow.Object, false);
            ChangeFocus(popup, true);
            Assert.That(_steps, Is.Empty);
        } finally {
            uiManager.ReleaseKeyboardFocus();
            ChangeFocus(mainWindow.Object, true);
            uiManager.DestroyWindowRoot(mainWindow.Object);
            SetField(typeof(MainWindowFocus), focus, "_clyde", realClyde);
        }
    }

    /// <summary>
    /// A control in any other window brings that one to the front, unless Windows is about to or nobody can see it
    /// </summary>
    [TestCase("main window", new[] { "hide popup", "show popup" })]
    [TestCase("popup", new string[0])]
    [TestCase("other program", new string[0])]
    [TestCase("popup is being shown", new string[0])]
    [TestCase("popup is hidden", new string[0])]
    [TestCase("another popup was hidden", new[] { "hide popup", "show popup" })]
    [TestCase("another popup was closed", new[] { "hide popup", "show popup" })]
    public void ControlThatGetsTheFocusBringsItsPopupForward(string front, string[] steps) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var realClyde = IoCManager.Resolve<IClyde>();
        var isWindows = focus.IsWindows;
        var mainWindow = CreateMock("main").Object;
        var popupMock = CreateMock("popup");
        popupMock.SetupGet(mock => mock.IsFocused).Returns(front == "popup");
        var popup = popupMock.Object;
        mainWindow.IsVisible = true;
        _isFocused = front is not ("popup" or "other program");

        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([mainWindow, popup]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(mainWindow);
        SetField(typeof(MainWindowFocus), focus, "_clyde", clyde.Object);
        var root = uiManager.CreateWindowRoot(popup);

        try {
            focus.IsWindows = true;
            var textBox = new LineEdit();
            root.AddChild(textBox);
            if (front != "popup is hidden")
                focus.Show(popup);
            if (front != "popup is being shown")
                ChangeFocus(mainWindow, true);
            if (front is "another popup was hidden" or "another popup was closed") {
                var other = OpenPopup();
                focus.WasShown(other.CreateWindow().ClydeWindow);
                if (front == "another popup was hidden")
                    other.SetProperty("is-visible", "false");
                else
                    other.CloseChildWindow();
            }
            _steps.Clear();

            focus.GiveKeyboard(textBox, textBox);
            Assert.That(_steps, Is.EqualTo(steps));
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(front == "popup" ? textBox : null));

            // The engine gives it back to what had it there before, also if the popup had the focus already but not its event
            uiManager.ReleaseKeyboardFocus();
            ChangeFocus(popup, true);
            Assert.That(uiManager.KeyboardFocused, Is.EqualTo(front == "popup is hidden" ? null : textBox));
        } finally {
            focus.IsWindows = isWindows;
            uiManager.ReleaseKeyboardFocus();
            ChangeFocus(mainWindow, true);
            uiManager.DestroyWindowRoot(popup);
            SetField(typeof(MainWindowFocus), focus, "_clyde", realClyde);
        }
    }

    /// <summary>
    /// The window that was asked for first still takes the focus a moment later
    /// </summary>
    [Test]
    public void LastOfTwoRequestsGetsTheFocus([Values] bool popupLast) {
        var focus = IoCManager.Resolve<MainWindowFocus>();
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var realClyde = IoCManager.Resolve<IClyde>();
        var isWindows = focus.IsWindows;
        var mainMock = CreateMock("main");
        var popupMock = CreateMock("popup");
        var mainWindow = mainMock.Object;
        var popup = popupMock.Object;
        mainWindow.IsVisible = popup.IsVisible = true;
        var (first, last) = popupLast ? (mainWindow, popup) : (popup, mainWindow);
        var front = last;
        mainMock.SetupGet(mock => mock.IsFocused).Returns(() => front == mainWindow);
        popupMock.SetupGet(mock => mock.IsFocused).Returns(() => front == popup);

        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.AllWindows).Returns([mainWindow, popup]);
        clyde.SetupGet(mock => mock.MainWindow).Returns(mainWindow);
        SetField(typeof(MainWindowFocus), focus, "_clyde", clyde.Object);
        var mainRoot = uiManager.CreateWindowRoot(mainWindow);
        var popupRoot = uiManager.CreateWindowRoot(popup);

        try {
            focus.IsWindows = true;
            var mainField = new LineEdit();
            var popupField = new LineEdit();
            mainRoot.AddChild(mainField);
            popupRoot.AddChild(popupField);
            ChangeFocus(mainWindow, !popupLast);
            ChangeFocus(last, true);

            var (firstField, lastField) = popupLast ? (mainField, popupField) : (popupField, mainField);
            focus.GiveKeyboard(firstField, firstField);
            focus.GiveKeyboard(lastField, lastField);
            _steps.Clear();
            front = first;
            ChangeFocus(last, false);
            ChangeFocus(first, true);
            Assert.That(_steps, Is.EqualTo(popupLast ? new[] { "hide popup", "show popup" } : new[] { "show step", "hide step" }));

            uiManager.ReleaseKeyboardFocus();
            front = last;
            ChangeFocus(first, false);
            ChangeFocus(last, true);
            Assert.That(uiManager.KeyboardFocused, Is.SameAs(lastField));
        } finally {
            ChangeFocus(mainWindow, true);
            focus.IsWindows = isWindows;
            uiManager.ReleaseKeyboardFocus();
            uiManager.DestroyWindowRoot(popup);
            uiManager.DestroyWindowRoot(mainWindow);
            SetField(typeof(MainWindowFocus), focus, "_clyde", realClyde);
        }
    }

    /// <summary>
    /// The player is in another program, or in another of the game's windows, and stays there
    /// </summary>
    [Test]
    public void WindowWithoutTheFocusLeavesItAlone([Values] bool hide) {
        _isFocused = false;
        var popup = OpenPopup();

        if (hide)
            popup.SetProperty("is-visible", "false");
        else
            popup.CloseChildWindow();

        Assert.That(_steps, Is.EqualTo(new[] { hide ? "hide popup" : "close popup" }));
    }

    private ControlWindow OpenPopup() {
        var popup = new ControlWindow(new WindowDescriptor("popup"));
        var window = popup.CreateWindow();
        window.Close(); // Made with the headless window system, whose windows never have the focus

        UseMockedWindow(window, "popup");
        SetField(typeof(ControlWindow), popup, "_myWindow", ((OSWindow?, IClydeWindow?))(window, null));
        window.Show();
        _steps.Clear();
        return popup;
    }

    private void UseMockedWindow(OSWindow window, string name) {
        var clydeWindow = CreateMock(name).Object;
        var clyde = new Mock<IClyde>();
        clyde.Setup(mock => mock.CreateWindow(It.IsAny<WindowCreateParameters>())).Returns(clydeWindow);
        SetField(typeof(OSWindow), window, "_clyde", clyde.Object);
    }

    private Mock<IClydeWindow> CreateMock(string name) {
        var visible = false;
        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(_lastId++));
        window.SetupGet(mock => mock.Title).Returns(name);
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupGet(mock => mock.IsFocused).Returns(() => _isFocused && visible && name != "step");
        window.SetupGet(mock => mock.IsVisible).Returns(() => visible);
        window.SetupSet(mock => mock.IsVisible = It.IsAny<bool>()).Callback((bool value) => {
            if (value != visible)
                _steps.Add($"{(value ? "show" : "hide")} {name}");
            visible = value;
        });
        window.Setup(mock => mock.Dispose()).Callback(() => {
            _steps.Add($"close {name}");
            window.Raise(mock => mock.Destroyed += null, new WindowDestroyedEventArgs(window.Object));
        });
        return window;
    }

    private static void SetField(Type type, object target, string name, object? value) {
        type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
