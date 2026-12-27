using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamShared.Dream;
using Robust.Client.Input;

namespace Content.Tests;

[TestFixture]
public sealed class WinsetParamsTests {
    /// <summary>
    /// What BYOND 516.1689 sets for each value, with winset(usr, "label", "text=[value]")
    /// </summary>
    [TestCase("1+1", "1 1")]
    [TestCase("Test+%22x%2By%22", "Test \"x+y\"")] // How list2params() encodes a list given to winset()
    [TestCase("%22a+b%22", "\"a b\"")]
    [TestCase("a%5Cnb", "a\\nb")]
    [TestCase("\"50% + 10\"", "50% + 10")] // Not decoded in quotes
    [TestCase("\"a%20b\"", "a%20b")]
    [TestCase("\"a\\nb\"", "a\nb")]
    [TestCase("\"C:\\dir\"", "C:dir")] // Not an escape code
    [TestCase("\"C:\\\\dir\"", "C:\\dir")]
    public void ReadsValue(string value, string expected) {
        var winsets = ParamsHelpers.EnumerateParams2List(ParamsHelpers.EncodeQuotedValues($"text={value};other=1"))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.That(winsets, Has.Count.EqualTo(2));
        Assert.That(winsets["text"], Is.EqualTo(expected));
        Assert.That(winsets["other"], Is.EqualTo("1"));
    }

    [Test]
    public void ReadsQuotedMacro() {
        var winsets = ParamsHelpers.EnumerateParams2List(ParamsHelpers.EncodeQuotedValues(
                "parent=macro;name=\"SHIFT+F2\";command=\"say \\\"a;b&c=d\\\"\""))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.That(winsets, Has.Count.EqualTo(3));
        Assert.That(winsets["name"], Is.EqualTo("SHIFT+F2"));
        Assert.That(winsets["command"], Is.EqualTo("say \"a;b&c=d\""));
    }

    /// <summary>
    /// winset() makes "Any UP" of name=Any+UP
    /// </summary>
    [TestCase("Any+UP")]
    [TestCase("Any UP")]
    public void ReadsReleaseOfAnyKey(string name) {
        var keybind = ParsedKeybind.Parse(name);

        Assert.That(keybind.IsAny, Is.True);
        Assert.That(keybind.Up, Is.True);
    }

    [TestCase("SHIFT+F2")]
    [TestCase("SHIFT F2")]
    public void ReadsModifier(string name) {
        var keybind = ParsedKeybind.Parse(name);

        Assert.That(keybind.Shift, Is.True);
        Assert.That(keybind.Key, Is.EqualTo(Keyboard.Key.F2));
    }
}
