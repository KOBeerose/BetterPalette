// Destructive actions are drawn in red in the action panel (Raycast's Action.Style.Destructive; gap §1/§2): what deletes,
// removes, uninstalls, quits, clears or resets something. Built-in actions are recognised by their title's first words, so
// every mode gets it without each list saying so; an extension's own style wins (ExtensionSession.Actions).

namespace BetterPalette;

internal static class DestructiveActions
{
    private static readonly string[] Verbs =
    {
        "Delete", "Remove", "Uninstall", "Quit", "Force Quit", "Clear", "Reset", "Forget", "Kill", "End Task", "Erase", "Discard",
        "Empty", "Move to Recycle Bin", "Close All", "Shut Down", "Restart", "Log Out", "Sign Out", "Sign out",
    };

    /// <summary>Whether a title starts with a destructive verb as a whole word ("Delete", "Remove from History", not "Removed").</summary>
    public static bool Looks(string title)
    {
        foreach (var verb in Verbs)
        {
            if (title.StartsWith(verb, StringComparison.Ordinal) && (title.Length == verb.Length || !char.IsLetter(title[verb.Length]))) return true;
        }
        return false;
    }
}
