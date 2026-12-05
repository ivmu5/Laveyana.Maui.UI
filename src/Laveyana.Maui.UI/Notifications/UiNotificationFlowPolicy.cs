namespace Laveyana.Maui.UI.Notifications;

internal static class UiNotificationFlowPolicy
{
    internal static bool RetainResult(bool splitFlow, bool wasOperation, bool retain) =>
        retain || splitFlow && wasOperation;

    internal static bool CanMinimize(bool splitFlow, bool wasOperation, bool retained) =>
        !splitFlow || wasOperation || retained;

    internal static int ExitDirection(bool splitFlow, bool miniature, bool anchoredRight) =>
        (splitFlow ? miniature : anchoredRight) ? 1 : -1;

    internal static string ResultGlyph(UiNotificationOutcome outcome) => outcome switch
    {
        UiNotificationOutcome.Failed => "×",
        UiNotificationOutcome.Cancelled => "–",
        UiNotificationOutcome.Warning => "!",
        _ => "✓"
    };
}
