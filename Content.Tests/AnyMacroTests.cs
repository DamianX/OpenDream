using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The ANY and ANY+UP macros that games with keybindings of their own get every key from
/// </summary>
[TestFixture]
public sealed class AnyMacroTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private const string Skin = """
                                macro "any"
                                	elem
                                		name = "Any"
                                		command = "down [[*]]"
                                	elem
                                		name = "Any+UP"
                                		command = "up [[*]]"
                                """;

    private readonly List<string> _commands = new();
#pragma warning disable NUnit1032 // Disposing controls is obsolete
    private LineEdit _textBox = default!;
    private InputLineEdit _input = default!;
#pragma warning restore NUnit1032

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void CreateMacros() {
        // RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();

        var parser = new DMFParser(new DMFLexer(Skin), IoCManager.Resolve<ISerializationManager>());
        var skin = parser.Interface();
        Assert.That(parser.Errors, Is.Empty);

        var input = IoCManager.Resolve<IInputManager>();
        var macros = new InterfaceMacroSet(skin.MacroSetDescriptors.Single(), IoCManager.Resolve<IEntitySystemManager>(), input,
            IoCManager.Resolve<IUserInterfaceManager>());
        InterfaceMacroSet.SetActive(input, macros);
        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).CommandRun += _commands.Add;

        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        _textBox = new LineEdit();
        _input = new InputLineEdit(IoCManager.Resolve<IDreamInterfaceManager>());
        var root = IoCManager.Resolve<IUserInterfaceManager>().CreateWindowRoot(window.Object);
        root.AddChild(_textBox);
        root.AddChild(_input);
    }

    [SetUp]
    public void ForgetCommands() {
        IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();
        _input.Text = "";
        _commands.Clear();
    }

    [Test]
    public void SendsKeys() {
        Down(Keyboard.Key.Up);
        Down(Keyboard.Key.Up, isRepeat: true);
        Up(Keyboard.Key.Up);

        Assert.That(_commands, Is.EqualTo(new[] { "down North", "up North" }));
    }

    /// <summary>
    /// A player who walks while a prompt opens would keep walking if the game didn't hear of the release
    /// </summary>
    [Test]
    public void ReleaseFollowsPressIntoTextBox() {
        Down(Keyboard.Key.W);
        _textBox.GrabKeyboardFocus();
        Up(Keyboard.Key.W);

        Assert.That(_commands, Is.EqualTo(new[] { "down W", "up W" }));
    }

    /// <summary>
    /// The Enter that closes a prompt is let go after the prompt is gone
    /// </summary>
    [Test]
    public void ReleaseOfTypedKeyIsNotSent() {
        _textBox.GrabKeyboardFocus();
        Down(Keyboard.Key.Return);
        IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();
        Up(Keyboard.Key.Return);
        Assert.That(_commands, Is.Empty);

        Down(Keyboard.Key.Return);
        Up(Keyboard.Key.Return);
        Assert.That(_commands, Is.EqualTo(new[] { "down Return", "up Return" }));
    }

    /// <summary>
    /// What BYOND 516.1689 sends while an INPUT control has the focus. Until something is typed, keys like Shift are free.
    /// </summary>
    [TestCase(Keyboard.Key.Control, "Ctrl", false)]
    [TestCase(Keyboard.Key.Shift, "Shift", false)]
    [TestCase(Keyboard.Key.Alt, "Alt", false)]
    [TestCase(Keyboard.Key.Delete, "Delete", false)]
    [TestCase(Keyboard.Key.BackSpace, "Back", false)]
    [TestCase(Keyboard.Key.Return, "Return", false)]
    [TestCase(Keyboard.Key.Space, "Space", false)]
    [TestCase(Keyboard.Key.NumpadNum8, "Numpad8", true)]
    [TestCase(Keyboard.Key.Tab, "Tab", true)]
    public void EmptyInputLeavesKeys(Keyboard.Key key, string name, bool alsoWithText) {
        var sent = new[] { "down " + name, "up " + name };

        _input.GrabKeyboardFocus();
        Down(key);
        Up(key);
        Assert.That(_commands, Is.EqualTo(sent));

        _commands.Clear();
        _input.Text = "a";
        _input.GrabKeyboardFocus();
        Down(key);
        Up(key);
        Assert.That(_commands, Is.EqualTo(alsoWithText ? sent : []));
    }

    [Test]
    public void EmptyInputTakesLetters() {
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.R);
        Up(Keyboard.Key.R);
        Assert.That(_commands, Is.Empty);
    }

    /// <summary>
    /// The Shift of a capital is pressed in an empty control and let go in one with text
    /// </summary>
    [Test]
    public void ReleaseFollowsPressIntoTypedText() {
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.Shift);
        Type("R");
        Up(Keyboard.Key.Shift);
        Assert.That(_commands, Is.EqualTo(new[] { "down Shift", "up Shift" }));

        _commands.Clear();
        Down(Keyboard.Key.Shift);
        _input.Text = "";
        Up(Keyboard.Key.Shift);
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public void SentSpaceIsNotTyped() {
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.Space);
        Type(" ");
        Down(Keyboard.Key.Space, isRepeat: true);
        Type(" ");
        Up(Keyboard.Key.Space);
        Assert.That(_input.Text, Is.Empty);

        Type("a");
        Down(Keyboard.Key.Space);
        Type(" ");
        Up(Keyboard.Key.Space);
        Assert.That(_input.Text, Is.EqualTo("a "));
        Assert.That(_commands, Is.EqualTo(new[] { "down Space", "up Space" }));
    }

    /// <summary>
    /// Alt+Numpad4 is the code of a diamond on Windows, which comes once Alt is let go
    /// </summary>
    [TestCase("")]
    [TestCase("a")]
    public void SentAltCodeIsNotTyped(string text) {
        _input.Text = text;
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.Alt);
        Down(Keyboard.Key.NumpadNum4, alt: true);
        Up(Keyboard.Key.NumpadNum4);
        Up(Keyboard.Key.Alt);
        Type("♦");
        Assert.That(_input.Text, Is.EqualTo(text));

        _input.CursorPosition = _input.Text.Length;
        Down(Keyboard.Key.R);
        Type("r");
        Assert.That(_input.Text, Is.EqualTo(text + "r"));
    }

    private void Type(string text) {
        var args = new GUITextEnteredEventArgs(_input, new TextEnteredEventArgs(text));
        typeof(InputLineEdit).GetMethod("TextEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_input, [args]);
    }

    private static void Down(Keyboard.Key key, bool isRepeat = false, bool alt = false) {
        IoCManager.Resolve<IInputManager>().KeyDown(new KeyEventArgs(key, isRepeat, alt, false, false, false, 0));
    }

    private static void Up(Keyboard.Key key) {
        IoCManager.Resolve<IInputManager>().KeyUp(new KeyEventArgs(key, false, false, false, false, false, 0));
    }
}
