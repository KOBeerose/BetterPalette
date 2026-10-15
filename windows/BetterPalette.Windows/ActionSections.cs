// Sections in the Ctrl+K action panel (ROADMAP 6.24, Raycast's action panel sections), for display only: the actions
// the list's own keys reach (Actions(), their shortcuts, ↵ / Ctrl+↵ / Shift+↵ by position) keep their order.
// The leading actions on ↵, Ctrl+↵ and Shift+↵ stay first with no header; the rest are grouped, in this order, under
// "Actions" (anything else), "Copy" (titles starting with Copy), "Organize" (pins, favourites, aliases, hotkeys, names,
// keywords…) and "Remove" (the destructive ones, drawn in red, last). A short panel (under 6 actions, or one group)
// gets no headers.

namespace BetterPalette;

internal static class ActionSections
{
    private static readonly string[] OrganizePrefixes =
    {
        "Pin", "Unpin", "Move ", "Set Alias", "Change Alias", "Set Hotkey", "Record Hotkey", "Change Hotkey", "Disable", "Enable", "Hide from Search", "Rename",
        "Edit", "Auto Quit", "Stop Auto Quit", "Add Keywords", "Edit Keywords", "Save as", "Exclude from Index", "Sort by", "Add to Favorites",
        "Skin Tone", "Add to Paste Stack", "Archive", "Unarchive",
    };

    private static readonly string[] Order = { "Actions", "Copy", "Organize", "Remove" };

    public static string Of(PaletteAction a)
    {
        if (a.Destructive) return "Remove";
        if (a.Title.StartsWith("Copy", StringComparison.Ordinal)) return "Copy";
        if (OrganizePrefixes.Any(p => a.Title.StartsWith(p, StringComparison.Ordinal))) return "Organize";
        return "Actions";
    }

    /// <summary>The actions as the panel shows them: the primary ones, then the groups with a header on each first one.</summary>
    public static List<PaletteAction> Arrange(IReadOnlyList<PaletteAction> actions)
    {
        int lead = 0;
        while (lead < actions.Count && (lead == 0 || actions[lead].Shortcut is "↵" or "Ctrl+↵" or "Shift+↵") && lead < 3) lead++;
        var rest = actions.Skip(lead).Select(a => (Action: a, Group: Of(a))).ToList();
        if (actions.Count < 6 || rest.Select(r => r.Group).Distinct().Count() < 2) return actions.ToList();
        var output = actions.Take(lead).ToList();
        foreach (var group in Order)
        {
            bool first = true;
            foreach (var (a, g) in rest.Where(r => r.Group == group))
            {
                output.Add(first ? a with { Section = group } : a);
                first = false;
            }
        }
        return output;
    }
}
