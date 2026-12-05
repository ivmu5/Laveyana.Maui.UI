using System.ComponentModel;
using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.State;

internal abstract class ObservableProperty(ObservableStateCore owner, string name, ObservableProperty[] dependencies)
{
    internal ObservableStateCore Owner { get; } = owner;
    internal PropertyChangedEventArgs ChangeEvent { get; } = new(name);
    internal string Name => ChangeEvent.PropertyName!;
    internal ObservableProperty[] Dependencies { get; } = dependencies;
    internal abstract object Key { get; }
    internal abstract object? BoxedValue { get; }
    internal abstract OriginalValue CaptureOriginal();
    internal abstract void Recompute(bool trackChange);
}

internal sealed class ObservableProperty<T>(ObservableStateCore owner, UiKey<T> key, T value, Func<T>? compute,
    ObservableProperty[] dependencies) : ObservableProperty(owner, key.Name, dependencies)
{
    internal T Value { get; set; } = value;
    internal bool IsComputed => compute is not null;
    internal object? DeclaredKey => key.DeclaringType is null ? null : key;
    internal override object Key => key;
    internal override object? BoxedValue => Value;

    internal override OriginalValue CaptureOriginal() => new OriginalValue<T>(this, Value);

    internal override void Recompute(bool trackChange)
    {
        T next = compute!();
        if (trackChange) Owner.Assign(this, next);
        else Value = next;
    }
}

internal abstract class OriginalValue
{
    internal abstract bool HasChanged { get; }
    internal abstract UiPropertyChange Describe();
}

internal sealed class OriginalValue<T>(ObservableProperty<T> property, T original) : OriginalValue
{
    internal override bool HasChanged => !EqualityComparer<T>.Default.Equals(original, property.Value);
    internal override UiPropertyChange Describe() => new UiPropertyChange(property.Name, original, property.Value) { Key = property.DeclaredKey };
}
