using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk;

/// <summary>
/// What a screen reader says. A line of a list is read by its ToString, which also lets the user
/// jump to a line by typing the first letters of its name.
/// </summary>
internal static class Speech
{
    public static string Join(params string?[] parts) => string.Join(T(", "), parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>Says what a key press did to a line; without a screen reader there is no peer and nothing happens.</summary>
    public static void Say(ListBox list, string text) =>
        UIElementAutomationPeer.FromElement(list)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "HusnexaDisk.Line");
}
