// PZA's Air Combat for Meitou (Stobe's Foundry). Author: PZA. Licence: GPLv3 or later.
// 0.17.6 (the user, 2026-12-13: "there's no way to like 'get out' of the killcam moment... should be a way to exit out of it"): while the
// shell camera holds the view (a shell, a missile, its mushroom cloud), Esc, a right click, a walking key (W A S D or whatever the game binds
// to the four moves) or a controller (a stick pushed past half, or B / Back / Start) hands the camera back at once. Esc is taken while the
// camera is held (it would otherwise also open the game menu); the rest pass through to the game as usual. No new hotkey.
// The input is read in two places: the interface's key hook (Esc, before the game sees it) and a postfix on InputBindings.Resolve (the
// mouse and the moves, the same tick the game reads them). The controller has no Meitou input: XInput on Windows, nothing elsewhere.
using System.Runtime.InteropServices;
using HarmonyLib;
using Meitou.Game.Host.Input;
using PZA.MeitouUi;

namespace PZA.AirCombat.Meitou;

static class CamExit
{
    /// <summary>Set by ShellCam while its follow holds the view.</summary>
    public static volatile bool Active;
    /// <summary>The reason of the first exit input since ShellCam last took it ("" = none).</summary>
    static volatile string s_want = "";

    public static string Take()
    {
        string w = s_want;
        s_want = "";
        return w;
    }

    public static void Ask(string why)
    {
        if (Active && s_want.Length == 0) s_want = why;
    }

    /// <summary>The interface key hook: Esc while the camera is held (taken, so the menu does not open with it).</summary>
    public static bool Key(global::Meitou.Game.Host.Input.Key key, bool shift, bool ctrl, bool alt)
    {
        if (!Active || key != global::Meitou.Game.Host.Input.Key.Escape || ctrl || alt || PzaUi.Typing) return false;
        Ask("Esc");
        return true;
    }

    static long s_lastShiftB;

    /// <summary>Called when Shift+B toggles Stobe's Foundry so BuildMode.ToggleBuildMode cannot also open on the same keystroke.</summary>
    public static void MarkShiftB() => s_lastShiftB = Environment.TickCount64;

    static bool ToggleBuildPrefix()
    {
        if (Environment.TickCount64 - s_lastShiftB < 300)
        {
            Counters.Add("build.blocked_shift_b");
            return false;
        }
        if (OperatingSystem.IsWindows() && OurWindow())
        {
            bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
            bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
            bool alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;
            bool bKey = (GetAsyncKeyState(0x42) & 0x8000) != 0;   // VK_B
            if (shift && bKey && !ctrl && !alt)
            {
                Counters.Add("build.blocked_shift_b");
                return false;
            }
        }
        return true;
    }

    public static string Patch(Harmony h)
    {
        var bm = AccessTools.Method(AccessTools.TypeByName("Meitou.Game.Building.BuildMode"), "ToggleBuildMode");
        if (bm is not null)
            h.Patch(bm, prefix: new HarmonyMethod(typeof(CamExit), nameof(ToggleBuildPrefix)));
        var m = AccessTools.Method(typeof(InputBindings), "Resolve", [typeof(TickInput)]);
        if (m is null) return "camera exit: InputBindings.Resolve not found (Esc and the controller still hand the camera back)";
        // 0.17.10 (user 2026-12-13: "The KillCam on the missile is not letting me exit out of the cam?"; only Esc worked): PZA's WASD & Controller
        // Support reads the four moves in its own Resolve postfix and then clears them, so a postfix after it never saw a walking key. First:
        // this one reads the moves before anyone clears them (it changes nothing in the result).
        h.Patch(m, postfix: new HarmonyMethod(typeof(CamExit), nameof(ResolvePostfix)) { priority = Priority.First });
        return $"camera exit: patched InputBindings.Resolve postfix{(bm is not null ? " + BuildMode.ToggleBuildMode Shift+B guard" : "")}";
    }

    static bool s_walking;
    public static volatile bool TextInputFocused;
    static volatile bool s_lHeld;
    static volatile bool s_cuePressed, s_vestPressed;
    static bool s_winCueWasDown, s_winVestWasDown;

    /// <summary>True while L is held (PZA's SlowMo uses Shift+L+(+/-) to step game speed; never swallow + / - for cue sheets during that chord).</summary>
    public static bool SlowMoChordHeld => s_lHeld || (OperatingSystem.IsWindows() && (GetAsyncKeyState(0x4C) & 0x8000) != 0);

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    /// <summary>0.17.37: Shift + - (VK_OEM_MINUS) or Shift + Numpad- (VK_SUBTRACT), as PollWinCue: the vest sheet's key.</summary>
    static bool PollWinVestCue()
    {
        if (!OperatingSystem.IsWindows() || PzaUi.Typing || TextInputFocused || !OurWindow()) { s_winVestWasDown = false; return false; }
        bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0, ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0, alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;
        bool lHeld = (GetAsyncKeyState(0x4C) & 0x8000) != 0;
        bool minus = (GetAsyncKeyState(0xBD) & 0x8000) != 0 || (GetAsyncKeyState(0x6D) & 0x8000) != 0;
        bool edge = shift && !ctrl && !alt && !lHeld && minus && !s_winVestWasDown;
        s_winVestWasDown = minus;
        return edge;
    }

    static bool OurWindow()
    {
        nint fg = GetForegroundWindow();
        if (fg == 0) return false;
        GetWindowThreadProcessId(fg, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>0.17.37: true once when Shift + - or Shift + Numpad- was pressed (works even with F7 HUD hidden).</summary>
    public static bool TakeVestCue()
    {
        bool fired = s_vestPressed | PollWinVestCue();
        s_vestPressed = false;
        return fired;
    }

    static bool PollWinCue()
    {
        if (!OperatingSystem.IsWindows() || PzaUi.Typing || TextInputFocused) { s_winCueWasDown = false; return false; }
        nint fg = GetForegroundWindow();
        if (fg == 0) { s_winCueWasDown = false; return false; }
        GetWindowThreadProcessId(fg, out uint pid);
        if (pid != (uint)Environment.ProcessId) { s_winCueWasDown = false; return false; }
        bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;   // VK_SHIFT
        bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;    // VK_CONTROL
        bool alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;     // VK_MENU
        bool lHeld = (GetAsyncKeyState(0x4C) & 0x8000) != 0;   // VK_L (SlowMo Shift+L+(+/-) chord)
        bool plus = (GetAsyncKeyState(0xBB) & 0x8000) != 0 || (GetAsyncKeyState(0x6B) & 0x8000) != 0;   // VK_OEM_PLUS (= / +) or VK_ADD (Numpad +)
        bool edge = shift && !ctrl && !alt && !lHeld && plus && !s_winCueWasDown;
        s_winCueWasDown = plus;
        return edge;
    }

    /// <summary>True once when Shift + = or Shift + Numpad+ was pressed (works even with F7 HUD hidden).</summary>
    public static bool TakeCue()
    {
        bool fired = s_cuePressed | PollWinCue();
        s_cuePressed = false;
        return fired;
    }

    static void ResolvePostfix(TickInput input, ActionState __result)
    {
        try
        {
            s_lHeld = input is not null && input.IsDown(global::Meitou.Game.Host.Input.Key.L);
            if (input is not null && !PzaUi.Typing && !TextInputFocused && !s_lHeld)
            {
                bool shift = input.IsDown(global::Meitou.Game.Host.Input.Key.LeftShift) || input.IsDown(global::Meitou.Game.Host.Input.Key.RightShift);
                bool ctrl = input.IsDown(global::Meitou.Game.Host.Input.Key.LeftControl) || input.IsDown(global::Meitou.Game.Host.Input.Key.RightControl);
                bool alt = input.IsDown(global::Meitou.Game.Host.Input.Key.LeftAlt) || input.IsDown(global::Meitou.Game.Host.Input.Key.RightAlt);
                if (shift && !ctrl && !alt && (input.WasPressed(global::Meitou.Game.Host.Input.Key.Equal) || input.WasPressed(global::Meitou.Game.Host.Input.Key.KeypadAdd)))
                    s_cuePressed = true;
                if (shift && !ctrl && !alt && (input.WasPressed(global::Meitou.Game.Host.Input.Key.Minus) || input.WasPressed(global::Meitou.Game.Host.Input.Key.KeypadSubtract)))
                    s_vestPressed = true;
            }
            if (input is not null) FlightView.Input(input);   // 2026-12-25: the aircraft's keys
            if (input is not null) DroneFeed.Input(input, __result);   // 0.17.24: ground-stabilized WASD + mouse slew and optical zoom
            var act = __result;
            bool walking = act is not null && (act.Held(InputAction.MoveForward) || act.Held(InputAction.MoveBack) || act.Held(InputAction.MoveLeft) || act.Held(InputAction.MoveRight));
            bool fresh = walking && !s_walking;   // a press, not a key already held when the camera took the view
            s_walking = walking;
            if (!Active || input is null) return;
            if (input.WasPressed(MouseButton.Right)) { Ask("right click"); return; }
            if (input.WasPressed(global::Meitou.Game.Host.Input.Key.Escape) && !PzaUi.Typing && !TextInputFocused) { Ask("Esc"); return; }
            if (fresh && !PzaUi.Typing && !TextInputFocused) Ask("walking key");
        }
        catch (Exception e)
        {
            Counters.Add("cam.exit_broken");
            Log.Exception("camera exit (Resolve)", e);
        }
    }

    // ---- the controller (XInput, Windows only) ----
    [StructLayout(LayoutKind.Sequential)]
    struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    static extern uint XInputGetState(uint index, out XState state);

    static bool s_noPad;
    const ushort PadStart = 0x0010, PadBack = 0x0020, PadB = 0x2000;
    /// <summary>A stick pushed past this share of its travel counts as input.</summary>
    const float StickPush = 0.5f;
    static ushort s_lastButtons;
    static bool s_pushed, s_padActive;

    /// <summary>One look at the controllers (ShellCam calls it each frame while the camera is held).</summary>
    public static void Pad()
    {
        bool first = !s_padActive;
        s_padActive = Active;
        if (s_noPad || !Active) return;
        if (!OperatingSystem.IsWindows()) { s_noPad = true; return; }
        try
        {
            ushort buttons = 0;
            bool pushed = false;
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out var s) != 0) continue;
                buttons |= s.Buttons;
                pushed |= Pushed(s.LX, s.LY) || Pushed(s.RX, s.RY);
            }
            if (first) { (s_lastButtons, s_pushed) = (buttons, pushed); return; }   // the first look only notes what is already held
            ushort pressed = (ushort)(buttons & ~s_lastButtons);
            s_lastButtons = buttons;
            bool push = pushed && !s_pushed;   // a fresh push, not a stick already held when the camera took the view
            s_pushed = pushed;
            if ((pressed & (PadB | PadBack | PadStart)) != 0) Ask("controller button");
            else if (push) Ask("controller stick");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            s_noPad = true;
            Log.Line("camera exit: no XInput here (" + e.GetType().Name + "); Esc, a right click and the walking keys still work");
        }
    }

    /// <summary>Whether a stick is past StickPush of its travel (a pure test, the fuzzer's too).</summary>
    public static bool Pushed(short x, short y)
    {
        float fx = x / 32767f, fy = y / 32767f;
        return fx * fx + fy * fy > StickPush * StickPush;
    }
}
