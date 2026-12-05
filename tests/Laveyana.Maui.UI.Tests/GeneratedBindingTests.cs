using Laveyana.Maui.UI.State;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class GeneratedBindingTests
{
    [Test]
    [NonParallelizable]
    public void CompiledMauiBindingRefreshesOnTheCommittedComputedNotification()
    {
        var previousDispatcher = DispatcherProvider.Current;
        DispatcherProvider.SetCurrent(new ImmediateDispatcher());
        try
        {
            var model = new GeneratedLabelModel();
            var label = new Label();
            label.SetBinding(Label.TextProperty, static (GeneratedLabelModel state) => state.Caption);
            label.BindingContext = model;

            Assert.That(label.Text, Is.EqualTo("Deck 1"));
            using (((IObservableState)model).BeginUpdate())
            {
                model.Number = 2;
                model.Name = "Channel";
                Assert.That(label.Text, Is.EqualTo("Deck 1"));
            }

            Assert.That(label.Text, Is.EqualTo("Channel 2"));
        }
        finally
        {
            DispatcherProvider.SetCurrent(previousDispatcher);
        }
    }

    private sealed class ImmediateDispatcher : IDispatcherProvider, IDispatcher
    {
        public IDispatcher GetForCurrentThread() => this;

        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => throw new NotSupportedException();

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}

[ObservableObject]
internal sealed partial class GeneratedLabelModel
{
    [Observable] public partial int Number { get; set; } = 1;

    [Observable] public partial string Name { get; set; } = "Deck";

    [Computed(nameof(FormatCaption), nameof(Name), nameof(Number))]
    public partial string Caption { get; }

    private string FormatCaption() => $"{Name} {Number}";
}
