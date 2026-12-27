using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Input;
using Robust.Shared.IoC;

namespace Content.IntegrationTests;

/// <summary>
/// What winset() sets for each way to write a value
/// </summary>
[TestFixture]
public sealed class WinsetTests : ContentIntegrationTest {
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
        	elem "label"
        		type = LABEL
        		size = 200x20
        		text = "one"
        	elem "label2"
        		type = LABEL
        		size = 200x20
        		text = "two"
        	elem "browser"
        		type = BROWSER
        		size = 200x200
        """;

    /// <summary>
    /// The expected values are what BYOND 516.1689 gives
    /// </summary>
    [TestCase("1+1", "1 1")]
    [TestCase("a%22b", "a\"b")]
    [TestCase("\"50% + 10\"", "50% + 10")] // Not decoded in quotes
    [TestCase("\"a%20b\"", "a%20b")]
    [TestCase("\"a;b\"", "a;b")]
    [TestCase("\"a\\nb\"", "a\nb")]
    [TestCase("\"C:\\dir\"", "C:dir")] // Not an escape code
    [TestCase("\"C:\\\\dir\"", "C:\\dir")]
    [TestCase("\"say \\\"hi\\\"\"", "say \"hi\"")]
    [TestCase("'a+b'", "a+b")]
    [TestCase("\"foo\"bar", "foo")]
    [TestCase("\"\"", "")]
    public async Task SetsValue(string value, string expected) {
        await OnInterface(interfaceManager => {
            // Both have to leave the next setting alone
            interfaceManager.WinSet("label", $"text={value};is-visible=false");
            Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo(expected));
            Assert.That(interfaceManager.WinGet("label", "is-visible", forceSnowflake: true), Is.EqualTo("false"));

            interfaceManager.WinSet(null, $"label2.text={value};label.is-visible=true");
            Assert.That(interfaceManager.WinGet("label2", "text"), Is.EqualTo(expected));
            Assert.That(interfaceManager.WinGet("label", "is-visible", forceSnowflake: true), Is.EqualTo("true"));
        });
    }

    /// <summary>
    /// These have characters in quotes that would start another setting without them, or the other way around
    /// </summary>
    [TestCase("label.text=\"https://x?a=b&c=d;e=\\\"f\\\"\"", "https://x?a=b&c=d;e=\"f\"", "two")]
    [TestCase("label.text=a[[;label2.text=b]]", "a[[", "b]]")]
    [TestCase("label.text=\"[[text]]\";label2.text=x%20[[text]]", "one", "x two")]
    public async Task KeepsSettingsApart(string winset, string expected, string expected2) {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet(null, winset);
            Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo(expected));
            Assert.That(interfaceManager.WinGet("label2", "text"), Is.EqualTo(expected2));
        });
    }

    [Test]
    public async Task ValueThatLooksItselfUpStays() {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet("label", "text=[[text]]");
            interfaceManager.WinSet(null, "label.text=before%20[[text]]");
            Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo("before [[text]]"));
        });
    }

    [TestCase('?')]
    [TestCase('[')]
    [TestCase('"')]
    [TestCase('\\')]
    public async Task LongValueIsQuick(char character) {
        await OnInterface(interfaceManager => {
            var watch = Stopwatch.StartNew();
            interfaceManager.WinSet("label", "text=" + new string(character, 100000));
            interfaceManager.WinSet("label", "text=\"" + new string(character, 100000));
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        });
    }

    [TestCase("label2.text=two?label.text=yes:label.text=no", "yes")]
    [TestCase("label2.text=\"two\"?label.text=\"a;b + c\":label.text=no", "a;b + c")]
    [TestCase("label2.text=\"other\"?label.text=yes:label.text=\"a;b + c\"", "a;b + c")]
    [TestCase("label2.text=two?label.text=[[size]]", "200x20")]
    public async Task SetsValueOnACondition(string winset, string expected) {
        await OnInterface(interfaceManager => {
            interfaceManager.RunCommand($".winset \"{winset}\"");
            Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo(expected));
        });
    }

    /// <summary>
    /// The expected commands are what winget() gives in BYOND 516.1689
    /// </summary>
    [TestCase("\".output x:update %7b%22type%22\"", ".output x:update %7b%22type%22")] // CM-SS13's say macros
    [TestCase("\"say \\\"a;b\\\"\"", "say \"a;b\"")]
    [TestCase("\"\\\"hi\\\"\"", "\"hi\"")]
    [TestCase("%22hi%22", "\"hi\"")]
    [TestCase("\"\\\"\"", "\"")]
    [TestCase("Test+%22x%2By%22", "Test \"x+y\"")] // How list2params() writes a list given to winset()
    public async Task SetsMacroCommand(string command, string expected) {
        await OnInterface(interfaceManager => {
            interfaceManager.WinSet("new", $"parent=macro;name=F6;command={command}");
            Assert.That(((InterfaceMacro)interfaceManager.FindElementWithId("new")!).Command, Is.EqualTo(expected));
        });
    }

    [NonParallelizable] // The names of keys are in a static dictionary
    [TestCase("ANY+UP", false, "up F2")]
    [TestCase("\"ANY+UP\"", false, "up F2")]
    [TestCase("SHIFT+F2", true, "pressed")]
    [TestCase("\"SHIFT+F2\"", true, "pressed")]
    [TestCase("SHIFT+F2", false, "one")]
    public async Task MacroRuns(string name, bool shift, string expected) {
        var command = name.Contains("ANY") ? "up [[*]]" : "pressed";

        await OnInterface(interfaceManager => {
            interfaceManager.WinSet("new", $"parent=macro;name={name};command=\".winset \\\"label.text=\\\"{command}\\\"\\\"\"");

            var inputManager = IoCManager.Resolve<IInputManager>();
            if (shift)
                inputManager.KeyDown(Key(Keyboard.Key.Shift));
            inputManager.KeyDown(Key(Keyboard.Key.F2));
            if (name.Contains("UP"))
                Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo("one"));
            inputManager.KeyUp(Key(Keyboard.Key.F2));
            Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo(expected));

            KeyEventArgs Key(Keyboard.Key key) => new(key, false, false, false, shift, false, 0);
        });
    }

    /// <summary>
    /// The byond://winset links of a page
    /// </summary>
    [TestCase("element=label&text=a%26b%3Bc%2Bd%25+e&is-visible=false", "a&b;c+d% e")]
    [TestCase("element=label&text=end%5C&is-visible=false", "end\\")]
    [TestCase("label.text=say+%22C%3A%5Cdir%22&label.is-visible=false", "say \"C:\\dir\"")]
    public async Task PageSetsValue(string query, string expected) {
        await OnInterface(interfaceManager => {
            var browser = interfaceManager.FindElementWithId("browser")!;
            browser.GetType().GetMethod("HandleEmbeddedWinset", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(browser, [$"?{query}"]);

            Assert.That(interfaceManager.WinGet("label", "text"), Is.EqualTo(expected));
            Assert.That(interfaceManager.WinGet("label", "is-visible", forceSnowflake: true), Is.EqualTo("false"));
        });
    }

    private async Task OnInterface(Action<IDreamInterfaceManager> action) {
        var client = StartClient(new ClientContentIntegrationOption {
            // The real one, which is internal
            ContentBeforeIoC = () => IoCManager.Instance!.Register(typeof(IDreamInterfaceManager),
                typeof(IDreamInterfaceManager).Assembly.GetType("OpenDreamClient.Interface.DreamInterfaceManager")!, overwrite: true)
        });
        await client.WaitIdleAsync();

        await client.WaitAssertion(() => {
            var interfaceManager = client.ResolveDependency<IDreamInterfaceManager>();
            interfaceManager.LoadInterfaceFromSource(Skin);
            action(interfaceManager);
        });
    }
}
