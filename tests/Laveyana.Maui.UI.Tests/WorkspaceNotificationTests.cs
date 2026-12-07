using Laveyana.Maui.UI.Layout;
using Laveyana.Maui.UI.Notifications;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceNotificationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void NotificationConstructionFailureRestoresTheSuppliedGrid(bool splitFlow)
    {
        var existing = new Label();
        var grid = new Grid { Children = { existing } };
        var style = new UiNotificationStyle { SplitNotificationFlow = splitFlow };
        var failure = new InvalidOperationException("Inset calculation failed.");

        Assert.That(Assert.Throws<InvalidOperationException>(() => new UiNotificationHost(grid, style, () => throw failure)),
            Is.SameAs(failure));
        Assert.That(grid.Children, Is.EqualTo(new[] { existing }));

        using (var host = new UiNotificationHost(grid, style))
            Assert.That(grid.Children.Count, Is.EqualTo(splitFlow ? 4 : 2));
        Assert.That(grid.Children, Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void NullFrameDemandCallbackDoesNotAttachNotificationSurfaces()
    {
        var grid = new Grid();

        var failure = Assert.Throws<ArgumentNullException>(() => new UiNotificationHost(grid, null, null, null!));

        Assert.That(failure!.ParamName, Is.EqualTo("onFrameDemandChanged"));
        Assert.That(grid.Children, Is.Empty);
    }

    [Test]
    public void CenterAndSymmetricRailsRemainIndependentOfTheirContents()
    {
        for (int width = 250; width <= 4000; width++)
        {
            var layout = UiWorkspaceLayout.Measure(width, 728, 180, 240, 64, 12);
            Assert.That(layout.ContentWidth, Is.EqualTo(Math.Min(width, 728)));
            Assert.That(layout.ContentX * 2 + layout.ContentWidth, Is.EqualTo(width).Within(1e-8));
            Assert.That(layout.OccupiedWidth, Is.LessThanOrEqualTo(width + 1e-8));
            Assert.That(layout.HasRails, Is.EqualTo(width >= 1112));
            Assert.That(layout.HasAuxiliary, Is.EqualTo(width >= 1264));
            if (layout.HasRails)
            {
                Assert.That(layout.RailWidth, Is.InRange(180, 240));
                Assert.That(layout.NavigationX + layout.RailWidth + layout.Gap, Is.EqualTo(layout.ContentX));
                Assert.That(layout.ActionsX + layout.RailWidth + layout.NavigationX, Is.EqualTo(width));
            }
            if (layout.HasAuxiliary)
            {
                Assert.That(layout.LeadingX + layout.AuxiliaryWidth + layout.Gap, Is.EqualTo(layout.NavigationX));
                Assert.That(layout.TrailingX + layout.AuxiliaryWidth + layout.LeadingX, Is.EqualTo(width));
            }
        }
        Assert.That(UiWorkspaceLayout.Measure(1500, 728, 180, 240, 64, 12, false).HasRails, Is.False);
        Assert.That(UiWorkspaceLayout.Measure(double.NaN, 728, 180, 240, 64, 12), Is.EqualTo(default(UiWorkspaceLayout)));
    }

    [Test]
    public void TransientsDisappearLeftAndOperationsKeepTheirResult()
    {
        Assert.Multiple(() =>
        {
            Assert.That(UiNotificationFlowPolicy.CanMinimize(true, false, false), Is.False);
            Assert.That(UiNotificationFlowPolicy.CanMinimize(true, true, false), Is.True);
            Assert.That(UiNotificationFlowPolicy.RetainResult(true, true, false), Is.True);
            Assert.That(UiNotificationFlowPolicy.RetainResult(true, false, false), Is.False);
            Assert.That(UiNotificationFlowPolicy.ExitDirection(true, false, true), Is.EqualTo(-1));
            Assert.That(UiNotificationFlowPolicy.ExitDirection(true, true, false), Is.EqualTo(1));
            Assert.That(UiNotificationFlowPolicy.RetainResult(false, true, false), Is.False);
            Assert.That(UiNotificationFlowPolicy.ExitDirection(false, false, true), Is.EqualTo(1));
            Assert.That(UiNotificationFlowPolicy.ResultGlyph(UiNotificationOutcome.Succeeded), Is.EqualTo("✓"));
            Assert.That(UiNotificationFlowPolicy.ResultGlyph(UiNotificationOutcome.Failed), Is.EqualTo("×"));
            Assert.That(UiNotificationFlowPolicy.ResultGlyph(UiNotificationOutcome.Warning), Is.EqualTo("!"));
            Assert.That(UiNotificationFlowPolicy.ResultGlyph(UiNotificationOutcome.Cancelled), Is.EqualTo("–"));
        });
    }
}
