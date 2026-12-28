using System.Linq;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace OpenDreamClient.Interface;

/// <summary>
/// Gives the focus to the main window when another of the game's windows closes, and to any of them when the game asks for it.
/// </summary>
/// <remarks>
/// When the window in front closes, Windows goes back to the one that had the focus before it, but remembers only one.
/// Once a prompt over a popup has closed, or the player has been in another program, it has none to go back to when the
/// popup closes. It then brings the last other program to the front, which can cover the whole game.
/// <br/>
/// The engine can't bring a window to the front. But a window without a title bar has the WS_POPUP style, and when one of
/// those is hidden, Windows goes to the window that owns it. So a tiny one of the main window's takes the focus for the
/// moment that the other window closes.
/// </remarks>
internal sealed partial class MainWindowFocus {
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Whether this is needed. Elsewhere the window manager picks the next window, by other rules.</summary>
    internal bool IsWindows = Environment.NewLine == "\r\n"; // The sandbox allows no better way to tell

    private OSWindow? _steppingWindow;

    /// <summary>
    /// Prompts that were shown over another of the game's windows, and haven't lost the focus since they got it.
    /// Typing is the control in the window below that had the keyboard.
    /// </summary>
    private readonly Dictionary<OSWindow, (IClydeWindow Below, Control? Typing, bool GotFocus)> _prompts = new();

    /// <summary>The control that gets the keyboard back once its window has the focus</summary>
    private Control? _typing;

    /// <summary>
    /// Whether that control already has it. The window's focus event can still come after that, and the engine then gives the
    /// keyboard back to what had it there before.
    /// </summary>
    private bool _isTyping;

    /// <summary>The window whose next focus event should leave the keys to the map's macros</summary>
    private IClydeWindow? _macrosGetKeysIn;

    /// <summary>The last window shown, while we wait for its focus event.</summary>
    private IClydeWindow? _beingShown;

    /// <summary>
    /// What had the keyboard in that window when it was shown, as a prompt's text box does. The windows below can still take it
    /// in the meantime, when their own focus events come.
    /// </summary>
    private Control? _shownWith;

    private (TimeSpan Time, uint Frame) _shownAt;

    /// <summary>
    /// <see cref="_beingShown"/>, unless that was too long ago for it to still take the focus by itself. The player is in
    /// another program then, or the window manager left the window behind. A long time without frames says nothing, as the
    /// events don't come then either.
    /// </summary>
    private IClydeWindow? Opening =>
        _timing.RealTime - _shownAt.Time < TimeSpan.FromSeconds(3) || _timing.CurFrame - _shownAt.Frame < 10 ? _beingShown : null;

    /// <summary>What the game gave the keyboard to after it showed that window, which is yet to take it</summary>
    private (Control Control, Control? Typing)? _afterShown;

    private bool _mainHasFocus = true; // As far as the engine has told

    /// <summary>
    /// Tells browsers which window gained focus and whether a map requested the keys for the macros.
    /// </summary>
    public event Action<IClydeWindow, bool>? WindowFocused;

    /// <summary>
    /// Call this once the engine's UI is initialized. It gives the keyboard back to what had it in a window that gets the
    /// focus, and this has to come after that.
    /// </summary>
    public void Initialize() {
        _clyde.OnWindowFocused += OnWindowFocused;
    }

    /// <summary>
    /// Gives the main window the focus when the player or the game closes this window while it has the focus
    /// </summary>
    public void ReturnAfterClosing(OSWindow window) {
        Prepare();
        window.Closing += args => {
            if (!args.Cancel)
                TakeFrom(window.ClydeWindow);
        };
        window.Closed += GiveToMain;
    }

    /// <summary>
    /// Shows a window, which gives it the focus
    /// </summary>
    public void Show(IClydeWindow window) {
        if (window.IsVisible)
            return;

        window.IsVisible = true;
        WasShown(window);
    }

    /// <summary>
    /// Call this after showing a window in another way than with <see cref="Show"/>
    /// </summary>
    public void WasShown(IClydeWindow? window) {
        StartWaitingFor(window);
        _afterShown = null;
        if (_isTyping)
            _typing = null;
    }

    private void StartWaitingFor(IClydeWindow? window) {
        _beingShown = window;
        _shownWith = window != null && _uiManager.KeyboardFocused is { } focused && focused.Root?.Window == window ? focused : null;
        _shownAt = (_timing.RealTime, _timing.CurFrame);
    }

    /// <summary>
    /// Hides a window, and gives the main window the focus if the hidden one had it
    /// </summary>
    public void Hide(IClydeWindow window) {
        TakeFrom(window);
        window.IsVisible = false;
        GiveToMain();
    }

    /// <summary>
    /// Does what a control's focus=true does: it gets the keyboard, and its window the focus. As in BYOND, that's so with
    /// another of the game's windows in front, but not with another program. BYOND also gives the keys to a control in a
    /// hidden window, where nobody can see what they do. This leaves them where they are.
    /// </summary>
    /// <param name="control">The control</param>
    /// <param name="typing">What in it gets the keyboard, or null if the keys go to the macros</param>
    public void GiveKeyboard(Control control, Control? typing) {
        if (!control.VisibleInTree || control.Root?.Window is not { IsVisible: true } window)
            return;

        var isMain = window == _clyde.MainWindow;
        var opening = Opening;
        // A newly shown window can report focus while the engine still has earlier windows' events to deliver.
        var hasFocus = window != opening && (isMain ? _mainHasFocus : window.IsFocused);

        // If the window won't come to the front by itself, the player goes on typing where they are until they turn to it.
        // The macros don't need its window in front to get the keys.
        if (typing == null || hasFocus || CanBringForward(isMain))
            _uiManager.ReleaseKeyboardFocus();

        _afterShown = opening != null && opening != window ? (control, typing) : null;

        // Nothing can be typed in a window without the focus. Once the engine hears that this one has it, it gives the
        // keyboard to what had it there before, so it's this control's turn after that.
        _macrosGetKeysIn = typing == null ? window : null;
        _typing = typing;
        _isTyping = hasFocus;
        if (hasFocus) {
            FocusControl(typing);
            return;
        }

        var front = _clyde.AllWindows.FirstOrDefault(other => other.IsFocused);
        if (front == null || front == window || window == opening || _afterShown != null)
            return;

        if (!CanBringForward(isMain))
            return;

        if (isMain) {
            TakeFrom(front);
            GiveToMain();
        } else {
            // Windows brings a window that's shown to the front. It has no time to disappear from the screen. The main
            // window can't do this, as every other window is one of its own and would go with it.
            window.IsVisible = false;
            window.IsVisible = true;
        }

        StartWaitingFor(window);
    }

    /// <summary>
    /// Whether this can bring one of the game's windows in front of another, which takes Windows
    /// </summary>
    private bool CanBringForward(bool isMain) => isMain ? _steppingWindow != null : IsWindows;

    private static void FocusControl(Control? typing) {
        if (typing is InputLineEdit input)
            input.StartTyping();
        else
            typing?.GrabKeyboardFocus();
    }

    /// <summary>
    /// Remembers where in the game the player is typing. Call this before the prompt's window is shown.
    /// </summary>
    public void OpeningPrompt(OSWindow prompt) {
        _prompts.Remove(prompt);

        var below = _clyde.AllWindows.FirstOrDefault(window => window.IsFocused);
        if (below == null || below == _clyde.MainWindow || below == prompt.ClydeWindow)
            return;

        var typing = _uiManager.KeyboardFocused;
        _prompts[prompt] = (below, typing?.Root?.Window == below ? typing : null, false);
    }

    /// <summary>
    /// Hides a prompt's window. If it opened over a popup or another prompt, the player may be typing there, and goes
    /// on there. That's where Windows goes by itself, unless the prompt has lost the focus in the meantime.
    /// </summary>
    public void HidePrompt(OSWindow prompt) {
        var remembers = _prompts.Remove(prompt, out var state) &&
                        state is { GotFocus: true, Below: { IsDisposed: false, IsVisible: true } };
        if (prompt.ClydeWindow is not { } window)
            return;

        if (!remembers) {
            Hide(window);
            return;
        }

        // The engine would do this, but the prompt took the keyboard before it heard that the window below lost the focus.
        // If the game has asked for another control there since, that one gets it.
        if (_macrosGetKeysIn != state.Below && _typing?.Root?.Window != state.Below)
            _typing = state.Typing;
        window.IsVisible = false;
    }

    /// <summary>
    /// Creates the window this needs. Best done along with another window, as it takes a moment.
    /// </summary>
    public void Prepare() {
        if (!IsWindows || _steppingWindow is { ClydeWindow: not null })
            return;

        // An OSWindow, though there's nothing in it: the engine has errors every frame for a window it never draws to
        _steppingWindow = new OSWindow {
            SetWidth = 2, // So it's still a pixel at half UI scale
            SetHeight = 2,
            Owner = _clyde.MainWindow,
            StartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyles = OSWindowStyles.NoTitleBar
        };
        _steppingWindow.Create();
    }

    private void TakeFrom(IClydeWindow? window) {
        if (window == null)
            return;

        // A popup can be hidden or closed without ever getting focus, e.g. while the game is in the background.
        if (window == _beingShown) {
            _beingShown = null;
            _shownWith = null;
            _afterShown = null;
        }

        if (_typing?.Root?.Window == window)
            _typing = null;
        if (_macrosGetKeysIn == window)
            _macrosGetKeysIn = null;

        // A window that was just shown is already in front of this one, as far as Windows is concerned
        if (Opening is { IsDisposed: false, IsVisible: true })
            return;

        // Not if the player is in another program: that one has to stay in front
        if (window is { IsVisible: true, IsFocused: true } && _steppingWindow?.ClydeWindow is { } steppingWindow) {
            steppingWindow.Title = _clyde.MainWindow.Title; // Screen readers may say it
            steppingWindow.IsVisible = true;
        }
    }

    private void GiveToMain() {
        if (_steppingWindow?.ClydeWindow is { IsVisible: true } steppingWindow)
            steppingWindow.IsVisible = false;
    }

    private void OnWindowFocused(WindowFocusedEventArgs args) {
        if (args.Window == _steppingWindow?.ClydeWindow) // It passes the focus on
            return;

        if (args.Window == _clyde.MainWindow)
            _mainHasFocus = args.Focused;

        // If several windows were shown at once, each has the focus for a moment. That mustn't cancel what the game requested
        // after showing the last of them, which has yet to get it.
        var opening = Opening;
        var isRequested = _afterShown != null || _typing != null || _macrosGetKeysIn != null || _shownWith != null;
        var isBeforeOpening = args.Focused && isRequested && args.Window != opening && opening is { IsDisposed: false, IsVisible: true };

        var afterShown = args.Focused && args.Window == opening ? _afterShown : null;
        var mapFocused = args.Window == _macrosGetKeysIn;
        if (args.Focused ? !isBeforeOpening : mapFocused) // If the window lost focus first, its next activation is for the page again
            _macrosGetKeysIn = null;
        if (!args.Focused && _isTyping && _typing?.Root?.Window == args.Window)
            _typing = null;

        if (args.Focused) {
            if (mapFocused)
                _uiManager.ReleaseKeyboardFocus();

            if (args.Window == opening && _shownWith is { VisibleInTree: true } shownWith && shownWith.Root?.Window == args.Window)
                FocusControl(shownWith);

            // If it's another window, the player or the window manager went there instead
            if (_typing is { VisibleInTree: true } typing && typing.Root?.Window == args.Window && args.Window.IsVisible)
                FocusControl(typing);

            if (!isBeforeOpening) {
                _beingShown = null;
                _shownWith = null;
                _afterShown = null;
                _typing = null;
            }
        }

        foreach (var (prompt, state) in _prompts) {
            if (prompt.ClydeWindow != args.Window)
                continue;

            if (args.Focused)
                _prompts[prompt] = state with { GotFocus = true };
            else if (state.GotFocus) // Or it's from when this window was hidden after its last prompt
                _prompts.Remove(prompt);
            break;
        }

        if (afterShown is var (control, typingAfter)) {
            GiveKeyboard(control, typingAfter);
            // This window stays in front then, so its page has to leave the keys to the macros
            mapFocused |= typingAfter == null && !CanBringForward(control.Root?.Window == _clyde.MainWindow);
        }

        if (args.Focused)
            WindowFocused?.Invoke(args.Window, mapFocused);
    }
}
