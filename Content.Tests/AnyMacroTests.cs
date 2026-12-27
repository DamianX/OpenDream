using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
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
        IoCManager.Resolve<IUserInterfaceManager>().CreateWindowRoot(window.Object).AddChild(_textBox);
    }

    [SetUp]
    public void ForgetCommands() {
        IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();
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

    private static void Down(Keyboard.Key key, bool isRepeat = false) {
        IoCManager.Resolve<IInputManager>().KeyDown(new KeyEventArgs(key, isRepeat, false, false, false, false, 0));
    }

    private static void Up(Keyboard.Key key) {
        IoCManager.Resolve<IInputManager>().KeyUp(new KeyEventArgs(key, false, false, false, false, false, 0));
    }
}
