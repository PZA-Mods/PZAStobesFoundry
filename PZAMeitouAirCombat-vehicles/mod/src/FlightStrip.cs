// Stobe's Foundry by PZA: the plane controls on screen (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25: "Guns + controls strip". At most two lines under the flight readout saying what the keys and the mouse do right now, in the manner of
// PZA's WASD mod's prompt strip (that mod does not know the planes). Host side, drawn by AirFrame.FlightNode, so it hides with the interface (F7).
// The controls themselves are in FlightView (Input, Frame, Esc): change them there and here together.
namespace PZA.AirCombat.Meitou;

/// <summary>What decides the strip: in the air, a jump jet, its pilot on the jets' keys, bombs aboard, the bomb sight open, the mouse is the stick, the mouse
/// look is hooked at all, standing still.</summary>
public readonly record struct StripState(bool Flying, bool Jump, bool HoverKeys, bool Bomber, bool Sight, bool Locked, bool Hooked, bool Stopped)
{
    /// <summary>Rockets aboard, and they are what the right button lets go.</summary>
    public bool Rockets { get; init; }
    /// <summary>A helicopter: it hovers for good, its gun follows the mouse, its rockets need no choice.</summary>
    public bool Heli { get; init; }
    public bool Picked { get; init; }
    /// <summary>It has a view from the seat, and that is the picture now.</summary>
    public bool Cabin { get; init; }
    public bool Seated { get; init; }
    /// <summary>Zoomed in.</summary>
    public bool Zoomed { get; init; }
    /// <summary>The throttle is right back; the wheels fold, and are up now.</summary>
    public bool Idle { get; init; }
    public bool Folding { get; init; }
    public bool WheelsUp { get; init; }
}

public static class FlightStrip
{
    public const string Separator = "   |   ";
    public const int Lines = 2;
    public const string WheelsWarning = "The wheels are up: press U to lower them";
    const string Supply = "Shift + T: resupply";

    /// <summary>The controls of a state, most useful first (English; the caller translates each).</summary>
    public static string[] For(in StripState s)
    {
        if (s.Hooked && !s.Locked) return ["Mouse free: let go of Alt or close the window to fly on"];
        var a = new List<string>();
        bool mouse = s.Hooked;
        if (s.Jump && s.HoverKeys)
        {
            if (!s.Flying) a.Add("E: lift off");
            else
            {
                a.Add("E / Q: up / down");
                a.Add("W / S: ahead / back");
                a.Add("A / D: left / right");
                if (mouse) a.Add(s.Heli ? "Mouse: turn and aim the gun" : "Mouse: turn");
            }
            if (mouse) a.Add("Left button: guns");
            if (s.Heli && s.Flying && s.Rockets && mouse) a.Add("Right button: rockets (hold: all)");
            a.Add(Supply);
            if (!s.Heli) a.Add("Shift + B: to the wings");
        }
        else if (!s.Flying)
        {
            a.Add("W: throttle up");
            a.Add(mouse ? "At speed, aim up: take off" : "At speed, Down: take off");
            a.Add("S: throttle down, then brakes");
            a.Add(mouse ? "Mouse or Q / E: steer" : "Q / E: steer");
            if (mouse) a.Add("Left button: guns");
            a.Add(Supply);
            if (s.Jump) a.Add("Shift + B: to the hover");
        }
        else
        {
            a.Add(mouse ? "Mouse: fly to the +" : "Pointer: where to fly");
            if (mouse) a.Add("Left button: guns");
            if (s.Rockets && mouse)
            {
                a.Add(s.Picked ? "Right button: rockets (hold: all)" : "Right button: drop the bomb");
                a.Add(s.Picked ? "O: to the bomb" : "O: to the rockets");
            }
            else if (s.Bomber && mouse)
            {
                a.Add("Right button: drop a bomb (hold: all)");
                a.Add(s.Sight ? "R: close the sight" : "R: bomb sight");
            }
            a.Add(Supply);
            if (s.Idle) { a.Add("Hold S: airbrake"); a.Add("W: throttle up"); }
            else a.Add("W / S: throttle");
            if (s.Folding) a.Add(s.WheelsUp ? "U: wheels down" : "U: wheels up");
            a.Add("A / D: roll");
            a.Add("Q / E: rudder");
            a.Add("Up / Down: nose");
            if (s.Jump) a.Add("Shift + B: hover");
        }
        if (mouse)
        {
            a.Add(s.Zoomed ? "Middle button or wheel: zoom out" : "Middle button or wheel: zoom in");
            if (s.Cabin) a.Add(s.Seated ? "N: view from behind" : "N: view from the seat");
            a.Add("Hold C: look around");
            a.Add("Hold Alt: cursor");
        }
        a.Add(!s.Flying && s.Stopped ? "Esc: get out" : "Esc: leave this view");
        if (s.Flying || !s.Stopped) a.Add("Shift + Enter: bail out");
        if (s.Flying && mouse) a.Add("[ ]: rounds land here");
        return [.. a];
    }

    /// <summary>What a craft on its wheels still needs to fly, or null (speeds m/s; {1} is the lift-off speed, km/h). First flight, 2026-12-25: a jet stood still
    /// for 40 seconds and nothing on the screen said why.</summary>
    public static (string Text, string Kmh)? Roll(float speed, float throttle, float lift, bool aimsUp)
    {
        string at = $"{lift * 3.6f:0}";
        if (speed >= lift && throttle > 0.3f) return aimsUp ? null : ("Fast enough: aim up to take off", at);
        if (throttle < 0.02f) return speed < 2f ? ("No throttle: hold W. It lifts off at {1} km/h", at) : null;   // rolling out after a landing: nothing to say
        return throttle < 0.97f ? ("More throttle: hold W. It lifts off at {1} km/h", at) : ("Keep going, straight and level: it lifts off at {1} km/h", at);
    }

    /// <summary>The items in at most <paramref name="lines"/> lines no wider than <paramref name="max"/>; what does not fit is dropped from the end.</summary>
    public static List<string> Fit(IReadOnlyList<string> items, float max, Func<string, float> measure, int lines = Lines)
    {
        var made = new List<string>();
        string line = "";
        foreach (var item in items)
        {
            string longer = line.Length == 0 ? item : line + Separator + item;
            if (measure(longer) <= max) { line = longer; continue; }
            if (line.Length > 0) made.Add(line);
            line = "";
            if (made.Count == lines || !(measure(item) <= max)) return made;
            line = item;
        }
        if (line.Length > 0) made.Add(line);
        return made;
    }
}
