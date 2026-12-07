using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Overlays;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

public sealed class OverlayExitTests
{
    [Test]
    public async Task ExitDoesNotRetainLiveContentOrBlockNavigation()
    {
        var owner = new InlineOwner();
        var router = new UiInputRouter(owner);
        bool modal = false;
        var host = new UiOverlayHost(new Grid(), owner, router, value => modal = value, _ => false, (_, _) => { });
        var demand = new List<bool>();
        try
        {
            host.ConfigureExitFrames(() => demand.Add(host.NeedsExitFrames));
            var content = new Grid();
            var decoration = new BoxView { Color = Colors.Blue };
            var session = host.Show(content, new()
            {
                IsModal = true, ExitFadeSeconds = .25,
                ExitVisualFactory = () =>
                {
                    Assert.That(content.Parent, Is.Null);
                    Assert.That(modal, Is.False);
                    return decoration;
                }
            });
            AbsoluteLayout.SetLayoutBounds(host.ModalLayer.Children.OfType<Grid>().Single(), new Rect(8, 8, 100, 80));
            Assert.That(session.Close(), Is.True);
            Assert.That(session.Completion.IsCompletedSuccessfully, Is.True);
            Assert.That(await session.Completion, Is.EqualTo(UiOverlayCloseReason.Programmatic));
            Assert.That(session.CloseError, Is.Null);
            Assert.That(host.OpenCount, Is.Zero);
            Assert.That(content.Parent, Is.Null);
            Assert.That(modal, Is.False);
            Assert.That(host.ModalLayer.Children, Is.Empty);
            Assert.That(host.NeedsExitFrames, Is.True);
            var surface = host.OverlayLayer.Children.OfType<AbsoluteLayout>().Single();
            Assert.That(surface.InputTransparent && surface.CascadeInputTransparent && !surface.IsEnabled, Is.True);
            Assert.That(decoration.Parent, Is.SameAs(surface));
            Assert.That((await router.RouteAsync(new(UiInputAction.Back))).Status, Is.EqualTo(UiInputStatus.NotHandled));
            host.AdvanceExitFrame(10);
            host.AdvanceExitFrame(10.125);
            Assert.That(surface.Opacity, Is.EqualTo(.5).Within(.00001));
            host.AdvanceExitFrame(10.25);
            Assert.That(host.NeedsExitFrames, Is.False);
            Assert.That(surface.Parent, Is.Null);
            Assert.That(decoration.Parent, Is.Null);
            Assert.That(demand, Is.EqualTo(new[] { true, false }));
            // The original content is immediately reusable.
            host.Show(content).Close();
        }
        finally { host.Dispose(); }
    }

    [Test]
    public void NextShowLayoutSuspendAndClockDetachRemoveRetiredVisual()
    {
        var owner = new InlineOwner();
        var host = new UiOverlayHost(new Grid(), owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            host.ConfigureExitFrames(() => { });
            var options = new UiOverlayOptions { IsModal = true, ExitFadeSeconds = .2 };
            host.Show(new Grid(), options).Close();
            Assert.That(host.NeedsExitFrames, Is.True);
            var next = host.Show(new Grid(), options);
            Assert.That(host.NeedsExitFrames, Is.False);
            Assert.That(host.OverlayLayer.Children, Is.Empty);
            next.Close();
            host.SuspendPlacement(true);
            Assert.That(host.NeedsExitFrames, Is.False);
            host.SuspendPlacement(false);
            host.Show(new Grid(), options).Close();
            host.ConfigureExitFrames(null);
            Assert.That(host.NeedsExitFrames, Is.False);
            host.Show(new Grid(), options).Close();
            Assert.That(host.OverlayLayer.Children, Is.Empty);
            host.ConfigureExitFrames(() => { });
            host.Show(new Grid(), options).Close();
            host.AdvanceExitFrame(double.NaN);
            Assert.That(host.NeedsExitFrames, Is.False);
            host.Show(new Grid(), options).Close();
            host.FinishExit();
            Assert.That(host.OverlayLayer.Children, Is.Empty);
        }
        finally { host.Dispose(); }
    }

    [Test]
    public void VisualFactoryFailureDoesNotFaultCloseAndOriginalCannotBeReusedAsDecoration()
    {
        var owner = new InlineOwner();
        var host = new UiOverlayHost(new Grid(), owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            host.ConfigureExitFrames(() => { });
            var content = new Grid();
            var first = host.Show(content, new()
            {
                IsModal = true, ExitFadeSeconds = .15, ExitVisualFactory = () => content
            });
            AbsoluteLayout.SetLayoutBounds(host.ModalLayer.Children.OfType<Grid>().Single(), new Rect(8, 8, 100, 80));
            Assert.That(first.Close(), Is.True);
            Assert.That(first.CloseError, Is.Null);
            Assert.That(content.Parent, Is.Null);
            Assert.That(host.NeedsExitFrames, Is.False);
            Assert.That(host.LastError?.Code, Is.EqualTo("overlay.exit"));
            Assert.That(host.IsFaulted, Is.False);
            var second = host.Show(content, new()
            {
                IsModal = true, ExitFadeSeconds = .15,
                ExitVisualFactory = () => throw new InvalidOperationException("injected")
            });
            AbsoluteLayout.SetLayoutBounds(host.ModalLayer.Children.OfType<Grid>().Single(), new Rect(8, 8, 100, 80));
            second.Close();
            Assert.That(second.CloseError, Is.Null);
            Assert.That(second.Completion.IsCompletedSuccessfully, Is.True);
            Assert.That(host.IsFaulted, Is.False);
            Assert.That(host.OverlayLayer.Children, Is.Empty);
            Assert.Throws<ArgumentException>(() => host.Show(new Grid(), new() { ExitFadeSeconds = double.NaN }));
        }
        finally { host.Dispose(); }
    }

    [Test]
    public void NestedAndCapturedPointerClosesDoNotCreateExitVisuals()
    {
        var root = new Grid();
        var source = new Button();
        root.Children.Add(source);
        var owner = new InlineOwner();
        var host = new UiOverlayHost(root, owner, new UiInputRouter(owner), _ => { }, _ => false, (_, _) => { });
        try
        {
            host.ConfigureExitFrames(() => { });
            var options = new UiOverlayOptions { IsModal = true, ExitFadeSeconds = .2 };
            var parent = host.Show(new Grid(), options);
            var child = host.Show(new Grid(), options);
            child.Close();
            Assert.That(host.NeedsExitFrames, Is.False);
            host.Show(new Grid(), options);
            parent.Close();
            Assert.That(host.NeedsExitFrames, Is.False);
            host.Show(new Grid(), new() { PointerCaptureOwner = source, ExitFadeSeconds = .2 }).Close();
            Assert.That(host.NeedsExitFrames, Is.False);
            Assert.That(host.OverlayLayer.Children, Is.Empty);
        }
        finally { host.Dispose(); }
    }

    private sealed class InlineOwner : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
