using System.Linq;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.WebView;
using Key = Robust.Client.Input.Keyboard.Key;

namespace OpenDreamClient.Interface.Controls;

/// <summary>
/// Fills in what RT leaves out of a page's key events.
/// </summary>
/// <remarks>
/// RT gives CEF SDL's scan code where it looks for the system's, so an event's code was always empty and its location 0.
/// RT's keys are physical ones, as codes are, so for most of them the page can tell the code from the keyCode.
/// <br/>
/// For the others the client says which key comes next. A script can't, as the browser may run it after the key event. But
/// key events stay in order, so the client sends releases of keys that aren't down: one of <see cref="Escape"/>, which
/// pages get without a keyCode, and one of a key that stands for the name. The page's script keeps those to itself.
/// </remarks>
internal static class BrowserKeys {
    /// <summary>A key that nothing in the client listens to, and that RT has no keyCode for</summary>
    internal const Key Escape = Key.MouseButton9;

    /// <summary>
    /// Keys that the page can't tell from their keyCode. RT gives the first four the one of another key, and the rest none.
    /// </summary>
    /// <param name="Code">The key's code, and what the event's key is if RT has no keyCode for it</param>
    /// <param name="KeyCode">The keyCode in Chromium</param>
    /// <param name="Sign">The key that stands for this one, and its keyCode</param>
    internal readonly record struct Named(string Code, int KeyCode, (Key Key, int KeyCode) Sign, bool HasKeyCode = false);

    // The keys that stand for these are ones that hardly anyone holds down, or has
    private static readonly Named ShiftRight = new("ShiftRight", 16, (Key.F13, 124), true);
    private static readonly Named ControlRight = new("ControlRight", 17, (Key.F14, 125), true);
    private static readonly Named AltRight = new("AltRight", 18, (Key.F15, 126), true);
    private static readonly Named NumpadEnter = new("NumpadEnter", 13, (Key.Pause, 19), true);

    internal static readonly Dictionary<Key, Named> WithoutKeyCode = new() {
        [Key.CapsLock] = new("CapsLock", 20, (Key.F10, 121)),
        [Key.ScrollLock] = new("ScrollLock", 145, (Key.F11, 122)),
        [Key.Menu] = new("ContextMenu", 93, (Key.F12, 123)),
        [Key.Help] = new("Help", 47, (Key.Insert, 45)),
        [Key.F16] = new("F16", 127, (Key.F1, 112)),
        [Key.F17] = new("F17", 128, (Key.F2, 113)),
        [Key.F18] = new("F18", 129, (Key.F3, 114)),
        [Key.F19] = new("F19", 130, (Key.F4, 115)),
        [Key.F20] = new("F20", 131, (Key.F5, 116)),
        [Key.F21] = new("F21", 132, (Key.F6, 117)),
        [Key.F22] = new("F22", 133, (Key.F7, 118)),
        [Key.F23] = new("F23", 134, (Key.F8, 119)),
        [Key.F24] = new("F24", 135, (Key.F9, 120))
    };

    internal static IEnumerable<Named> AllNamed => WithoutKeyCode.Values.Concat([ShiftRight, ControlRight, AltRight, NumpadEnter]);

    /// <summary>
    /// Call this once the input manager is there
    /// </summary>
    public static void Initialize(IInputManager inputManager, IUserInterfaceManager uiManager) {
        inputManager.FirstChanceOnKeyEvent += (args, _) => {
            if (uiManager.KeyboardFocused is WebViewControl && NameOf(args.Key, args.ScanCode) is { } name)
                Tell(inputManager, args, name);
        };
    }

    // The scan codes are SDL's
    private static Named? NameOf(Key key, int scanCode) => (key, scanCode) switch {
        (Key.Shift, 229) => ShiftRight,
        (Key.Control, 228) => ControlRight,
        (Key.Alt, 230) => AltRight,
        (Key.Return, 88) => NumpadEnter,
        _ => WithoutKeyCode.TryGetValue(key, out var name) ? name : null
    };

    private static void Tell(IInputManager inputManager, KeyEventArgs args, Named name) {
        // It would let go of a key that's held. The page then takes this one for the key it resembles, or doesn't get it.
        if (inputManager.IsKeyDown(Escape) || inputManager.IsKeyDown(name.Sign.Key))
            return;

        Release(Escape);
        Release(name.Sign.Key);

        void Release(Key key) {
            // A release goes to whoever got the press. So that the macros don't take this one for theirs, there's a press
            // too, which goes nowhere else.
            var press = Make(key);
            press.Handle();
            inputManager.KeyDown(press);
            inputManager.KeyUp(Make(key));
        }

        KeyEventArgs Make(Key key) => new(key, false, args.Alt, args.Control, args.Shift, args.System, 0, altGr: args.AltGr);
    }

    /// <summary>
    /// Goes in every page, before other scripts that listen to keys
    /// </summary>
    public static readonly string PageScript = "<script>(function () {" +
        "var codes = { 8: 'Backspace', 9: 'Tab', 13: 'Enter', 16: 'ShiftLeft', 17: 'ControlLeft', 18: 'AltLeft', 19: 'Pause', 27: 'Escape'," +
            "32: 'Space', 33: 'PageUp', 34: 'PageDown', 35: 'End', 36: 'Home', 37: 'ArrowLeft', 38: 'ArrowUp', 39: 'ArrowRight', 40: 'ArrowDown'," +
            "45: 'Insert', 46: 'Delete', 91: 'MetaLeft', 92: 'MetaRight', 106: 'NumpadMultiply', 107: 'NumpadAdd', 109: 'NumpadSubtract'," +
            "110: 'NumpadDecimal', 111: 'NumpadDivide', 186: 'Semicolon', 187: 'Equal', 188: 'Comma', 189: 'Minus', 190: 'Period', 191: 'Slash'," +
            "192: 'Backquote', 219: 'BracketLeft', 220: 'Backslash', 221: 'BracketRight', 222: 'Quote' };" +
        "for (var i = 0; i < 26; i++) codes[65 + i] = 'Key' + String.fromCharCode(65 + i);" +
        "for (i = 0; i < 10; i++) { codes[48 + i] = 'Digit' + i; codes[96 + i] = 'Numpad' + i; }" +
        "for (i = 1; i <= 15; i++) codes[111 + i] = 'F' + i;" +
        // By the keyCode of the key that stands for it: the code, the keyCode, and whether RT gives it that one
        "var signs = {" + string.Join(",", AllNamed.Select(name =>
            $"{name.Sign.KeyCode}:['{name.Code}',{name.KeyCode},{(name.HasKeyCode ? "true" : "false")}]")) + "};" +
        "var named = new WeakMap(), next = null, escaped = null;" +
        "function get(name, proto, find) {" +
            "var own = Object.getOwnPropertyDescriptor(proto, name);" +
            "Object.defineProperty(proto, name, { configurable: true, enumerable: own.enumerable, get: function () {" +
                "var value = own.get.call(this);" +
                "return this instanceof KeyboardEvent && this.isTrusted && this.type !== 'keypress' ? find(value, named.get(this), this) : value;" + // A keypress has a character there
            "} });" +
            "return own.get;" +
        "}" +
        "var keyCode = get('keyCode', KeyboardEvent.prototype, function (value, name) { return value || (name ? name[1] : 0); });" +
        "get('which', UIEvent.prototype, function (value, name) { return value || (name ? name[1] : 0); });" +
        "get('key', KeyboardEvent.prototype, function (value, name) { return name && !name[2] ? name[0] : value; });" +
        "function codeOf(name, e) { return name ? name[0] : codes[keyCode.call(e)] || ''; }" +
        "get('code', KeyboardEvent.prototype, function (value, name, e) { return value || codeOf(name, e); });" +
        "get('location', KeyboardEvent.prototype, function (value, name, e) {" +
            "var code = codeOf(name, e);" +
            "return value || (/^Numpad/.test(code) ? 3 : /^(Shift|Control|Alt|Meta)Left$/.test(code) ? 1 : /^(Shift|Control|Alt|Meta)Right$/.test(code) ? 2 : 0);" +
        "});" +
        "function listen(e) {" +
            "if (!e.isTrusted) return;" +
            "var code = keyCode.call(e), name = next, sign = escaped !== null && e.timeStamp - escaped < 50 && e.type === 'keyup' && signs[code];" +
            "next = escaped = null;" +
            "if (name && code === (name[2] ? name[1] : 0)) { named.set(e, name); return; }" +
            "if (sign) next = sign;" +
            // Without a name, it's from a mouse button, or the numpad's Enter that a page also gets as the main one
            "else if (code) return;" +
            "else if (e.type === 'keyup') escaped = e.timeStamp;" +
            "e.preventDefault(); e.stopImmediatePropagation();" +
        "}" +
        "window.addEventListener('keydown', listen, true); window.addEventListener('keyup', listen, true);" +
        "})();</script>";
}
