using System.ComponentModel;
using Laveyana.Maui.UI.State;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class GeneratedObservableTests
{
    [Test]
    public void OneHierarchyPublishesCommittedSourceAndComputedValuesThroughINPC()
    {
        var model = new GeneratedMixer();
        IObservableState state = model;
        var seen = new List<string?>();
        var batches = new List<UiStateChangeSet>();
        ((INotifyPropertyChanged)model).PropertyChanged += (sender, args) =>
        {
            Assert.That(sender, Is.SameAs(model));
            Assert.That(model.Total, Is.EqualTo(15));
            Assert.That(state.CaptureSnapshot().Get(GeneratedMixer.ObservableKeys.Total), Is.EqualTo(15));
            seen.Add(args.PropertyName);
        };
        using var subscription = state.Subscribe(batches.Add);

        Assert.That(model.WidgetNumber, Is.EqualTo(17));
        Assert.That(model.Name, Is.EqualTo("initial"));
        Assert.That(model.Total, Is.EqualTo(5));

        using (state.BeginUpdate())
        {
            model.Volume = 5;
            using (state.BeginUpdate()) model.Trim = 5;
            Assert.That(model.Volume, Is.EqualTo(5));
            Assert.That(model.Total, Is.EqualTo(5));
            Assert.That(state.Revision, Is.Zero);
        }

        Assert.That(seen, Is.EqualTo(new[] { "Volume", "Trim", "Weighted", "Total" }));
        Assert.That(state.Revision, Is.EqualTo(1));
        Assert.That(model.Evaluations, Is.EqualTo(2));
        Assert.That(batches.Single().Changes.Select(change => change.Key), Is.EqualTo(new object[]
        {
            GeneratedVolume.ObservableKeys.Volume, GeneratedMixer.ObservableKeys.Trim,
            GeneratedMixer.ObservableKeys.Weighted, GeneratedMixer.ObservableKeys.Total,
        }));
        var total = GeneratedMixer.ObservableProperties.Single(metadata => metadata.Name == nameof(model.Total));
        Assert.That(total.Dependencies, Is.EqualTo(new object[] { GeneratedMixer.ObservableKeys.Weighted, GeneratedVolume.ObservableKeys.Volume }));
    }

    [Test]
    public void GeneratedWritesUseTheExistingBaseNotificationChannel()
    {
        var model = new GeneratedExistingNotifier();
        IObservableState state = model;
        List<string?> seen = [];
        ((ExistingNotifier)model).PropertyChanged += (_, args) => seen.Add(args.PropertyName);
        state.PropertyChanged += (_, args) => seen.Add("state " + args.PropertyName);
        var changes = new List<UiStateChangeSet>();
        using var subscription = state.Subscribe(changes.Add);

        model.Label = "new";
        model.RaiseManual();

        Assert.That(seen, Is.EqualTo(new[] { "Label", "state Label", "manual", "state manual" }));
        Assert.That(changes.Single().Snapshot.Get(GeneratedExistingNotifier.ObservableKeys.Label), Is.EqualTo("new"));
    }

    [Test]
    public void EntityCollectionAndTransientMarkersDescribeOnlyTheDeclaredProperties()
    {
        var model = new GeneratedContainer.GenericEntity<string> { Id = "id" };
        IObservableState state = model;
        model.Write("name");
        var metadata = GeneratedContainer.GenericEntity<string>.ObservableProperties.ToDictionary(item => item.Name);
        Assert.That(metadata["Id"].Kind, Is.EqualTo(UiObservablePropertyKind.Source | UiObservablePropertyKind.EntityKey));
        Assert.That(metadata["Items"].Kind, Is.EqualTo(UiObservablePropertyKind.Collection));
        Assert.That(metadata["Value"].Kind, Is.EqualTo(UiObservablePropertyKind.Source | UiObservablePropertyKind.Transient));
        Assert.That(state.CaptureSnapshot().Get(GeneratedContainer.GenericEntity<string>.ObservableKeys.Id), Is.EqualTo("id"));
        Assert.That(state.CaptureSnapshot().Get(GeneratedContainer.GenericEntity<string>.ObservableKeys.Value), Is.EqualTo("name"));
        Assert.That(metadata["Value"].ValueType, Is.EqualTo(typeof(string)));
        Assert.That(model.@event, Is.Zero);
    }

    [Test]
    public void KeysWithIdenticalNamesAndTypesAreScopedToTheirDeclaringModels()
    {
        IObservableState state = new GeneratedMixer();
        var snapshot = state.CaptureSnapshot();
        Assert.That(snapshot.Get(GeneratedVolume.ObservableKeys.Volume), Is.EqualTo(2));
        Assert.That(snapshot.TryGetValue(SecondGeneratedVolume.ObservableKeys.Volume, out _), Is.False);
        Assert.That(snapshot.TryGetValue(new UiKey<int>("Volume"), out _), Is.False);
    }

    [Test]
    public async Task ConcurrentReadersShareTheSnapshotInitializedOnTheOwner()
    {
        var model = new GeneratedMixer();
        IObservableState state = model;
        var initial = state.CaptureSnapshot();
        var callers = Enumerable.Range(0, 12).Select(_ => Task.Run(state.CaptureSnapshot)).ToArray();
        var snapshots = await Task.WhenAll(callers).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(snapshots, Has.All.SameAs(initial));
        Assert.That(model.Evaluations, Is.EqualTo(1));
        Assert.That(snapshots[0].Get(GeneratedMixer.ObservableKeys.Total), Is.EqualTo(5));
    }

    [Test]
    public void GeneratedSourceReadsAndUnchangedSettersDoNotAllocate()
    {
        var model = new GeneratedMixer();
        IObservableState state = model;
        var snapshot = state.CaptureSnapshot();

        for (int i = 0; i < 10_000; i++) model.Volume = model.Volume;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20_000; i++) model.Volume = model.Volume;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.Zero);
        Assert.That(state.CaptureSnapshot(), Is.SameAs(snapshot));
    }
}

internal class ExistingWidget
{
    public int WidgetNumber => 17;
}

[ObservableObject]
internal abstract partial class GeneratedVolume : ExistingWidget
{
    [Observable] public partial int Volume { get; set; } = 2;
}

internal class IntermediateMixer : GeneratedVolume;

[ObservableObject]
internal sealed partial class GeneratedMixer : IntermediateMixer
{
    [Observable] public partial string Name { get; set; } = "initial";
    [Observable] public partial int Trim { get; set; } = 1;
    [Computed(nameof(ComputeWeight), nameof(Volume), nameof(Trim))] public partial int Weighted { get; }
    [Computed(nameof(ComputeTotal), nameof(Weighted), nameof(Volume))] public partial int Total { get; }

    internal int Evaluations { get; private set; }

    private int ComputeWeight()
    {
        Evaluations++;
        return Trim + Volume;
    }

    private int ComputeTotal() => Weighted + Volume;
}

[ObservableObject]
internal sealed partial class SecondGeneratedVolume
{
    [Observable] public partial int Volume { get; set; }
}

internal class ExistingNotifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Notify(PropertyChangedEventArgs args) => PropertyChanged?.Invoke(this, args);

    internal void RaiseManual() => Notify(new PropertyChangedEventArgs("manual"));
}

[ObservableObject]
internal sealed partial class GeneratedExistingNotifier : ExistingNotifier, IObservablePropertyChangedPublisher
{
    [Observable] public partial string? Label { get; set; }

    void IObservablePropertyChangedPublisher.PublishObservablePropertyChanged(PropertyChangedEventArgs change) => Notify(change);
}

internal static partial class GeneratedContainer
{
    [ObservableObject, Entity]
    internal sealed partial class GenericEntity<T> where T : class
    {
        [Observable, EntityKey] public required partial string Id { get; init; }
        [Observable, Transient] public partial T? Value { get; private set; }
        [ObservableCollection] public List<T> Items { get; } = [];
        [Observable] internal partial int @event { get; set; }

        internal void Write(T? value) => Value = value;
    }
}
