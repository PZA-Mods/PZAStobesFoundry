// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
// Which of its three forms the Foundry panel has: the tab at the screen's edge, the whole panel, or the small bar with Stobe's orders in use
// (user 2026-12-26: "very big ... now it's actually clunkier when trying to operate Stobe"). Pure: no game types.
namespace PZA.AirCombat.Meitou;

public enum PanelForm : byte { Tab, Bar, Full }

public sealed class PanelState
{
    /// <summary>The orders that mean he is being used now: after one of them the ground must be free to click.</summary>
    static readonly HashSet<string> s_use = ["walk", "follow", "mount", "stop", "fly180", "fly350", "boost", "land", "duel"];
    /// <summary>Never offered on the bar: too much for a slip of the hand, or not an order.</summary>
    static readonly HashSet<string> s_never = ["detonate", "clear", "armguns"];

    public PanelForm Form { get; private set; }
    bool _bar, _keep, _ridden;
    readonly List<string> _recent = [];

    /// <summary>The last orders that have no place of their own on the bar, the newest first.</summary>
    public IReadOnlyList<string> Recent => _recent;

    /// <summary>From the tab: the bar when he was being used, else the panel. From the others: the tab.</summary>
    public void Toggle(bool stobe) { if (Form == PanelForm.Tab) Form = _bar && stobe ? PanelForm.Bar : PanelForm.Full; else Fold(); }
    public void Fold() => (Form, _keep) = (PanelForm.Tab, false);
    /// <summary>[+] on the bar: the whole panel, and it stays whole until it is folded or he is mounted.</summary>
    public void Expand() => (Form, _bar, _keep) = (PanelForm.Full, false, true);

    /// <summary>An order given on the panel.</summary>
    public void Order(string verb, bool stobe)
    {
        if (!stobe) return;
        if (s_use.Contains(verb)) { if (Form == PanelForm.Full && !_keep) (Form, _bar) = (PanelForm.Bar, true); }
        else if (!s_never.Contains(verb) && !verb.StartsWith("spawn", StringComparison.Ordinal))
        {
            _recent.Remove(verb);
            _recent.Insert(0, verb);
            if (_recent.Count > 3) _recent.RemoveAt(3);
        }
    }

    /// <summary>Once a frame: whether there is a Stobe of the player's, and whether somebody rides him.</summary>
    public void Step(bool stobe, bool ridden)
    {
        if (!stobe)
        {
            if (Form == PanelForm.Bar) Form = PanelForm.Tab;
            _bar = false;
        }
        else if (ridden && !_ridden)
        {
            (_bar, _keep) = (true, false);
            if (Form == PanelForm.Full) Form = PanelForm.Bar;
        }
        _ridden = stobe && ridden;
    }
}
