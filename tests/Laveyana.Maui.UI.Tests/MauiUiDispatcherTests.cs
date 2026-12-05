using Laveyana.Maui.UI.Dispatching;
using Microsoft.Maui.Dispatching;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class MauiUiDispatcherTests
{
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void ForwardsDispatchToTheSuppliedMauiOwner(bool dispatchRequired, bool acceptsWork)
    {
        var owner = new StubDispatcher(dispatchRequired, acceptsWork);
        var dispatcher = new MauiUiDispatcher(owner);
        Action callback = static () => { };

        Assert.That(dispatcher.IsDispatchRequired, Is.EqualTo(dispatchRequired));
        Assert.That(dispatcher.TryDispatch(callback), Is.EqualTo(acceptsWork));
        Assert.That(owner.Received, Is.SameAs(callback));
    }

    private sealed class StubDispatcher(bool dispatchRequired, bool acceptsWork) : IDispatcher
    {
        public Action? Received { get; private set; }
        public bool IsDispatchRequired => dispatchRequired;

        public bool Dispatch(Action action)
        {
            Received = action;
            return acceptsWork;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => throw new NotSupportedException();

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}
