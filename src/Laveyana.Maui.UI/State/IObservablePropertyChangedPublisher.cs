using System.ComponentModel;

namespace Laveyana.Maui.UI.State;

/// <summary>Publishes generated changes through an existing property change event.</summary>
public interface IObservablePropertyChangedPublisher : INotifyPropertyChanged
{
    /// <summary>Raises the existing <see cref="INotifyPropertyChanged.PropertyChanged"/> event for a committed change.</summary>
    /// <param name="change">The changed property, or an all-properties notification.</param>
    void PublishObservablePropertyChanged(PropertyChangedEventArgs change);
}
