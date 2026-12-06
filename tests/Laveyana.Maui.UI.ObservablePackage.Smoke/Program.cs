using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.State.Collections;
using Laveyana.Maui.UI.State.Entities;
using Laveyana.Maui.UI.State.Transactions;
using System.Diagnostics.Tracing;
using System.Text.Json;

var model = new Mixer();
IObservableState state = model;
var names = new List<string?>();
state.PropertyChanged += (sender, args) =>
{
    Require(ReferenceEquals(sender, model), "The notification did not come from the model.");
    Require(model.Total == 9, "The model had not committed its computed value before notification.");
    names.Add(args.PropertyName);
};

int batches = 0;
var observation = model.Subscribe(_ => batches++);
var initial = model.CaptureSnapshot();
Require(initial.Get(Mixer.ObservableKeys.Total) == 3, "The initial snapshot did not include both models.");
using (model.BeginUpdate())
{
    model.Level = 4;
    model.Trim = 5;
    Require(state.Revision == 0 && names.Count == 0, "A batch published before commit.");
}
var committed = model.CaptureSnapshot();
model.Level = model.Level;
Require(model.GetRevision() == 1 && batches == 1, "Concrete-model state extensions did not preserve the commit contract.");
observation.Dispose();
Require(state.Revision == 1 && ReferenceEquals(committed, state.CaptureSnapshot()), "An unchanged value advanced the revision.");
Require(committed.Get(MixerBase.ObservableKeys.Level) == 4 && committed.Get(Mixer.ObservableKeys.Total) == 9,
    "The committed snapshot did not contain both models.");
Require(names.SequenceEqual([nameof(MixerBase.Level), nameof(Mixer.Trim), nameof(Mixer.Total)]), "Unexpected property notifications.");
Require(model.ExistingBaseMember == 12, "The model lost its ordinary base type.");
using (var playing = new UiCollectionView<int>(model.Queue, new() { Filter = item => item > 0 }))
{
    model.Queue.AddRange([1, 0, 1, 2]);
    var duplicate = playing.GetEntry(1).Id;
    model.Queue.Move(2, 0);
    Require(playing.SequenceEqual([1, 1, 2]) && playing.IndexOfEntry(duplicate) == 0,
        "The generated collection did not retain the moved occurrence.");
}
await using var entities = new EntityStore<int, PlaybackTrack>(new() { StrongCapacity = 0 },
    static (id, _) => ValueTask.FromResult<PlaybackTrack?>(new PlaybackTrack { TrackId = id }));
var loaded = await entities.GetAsync(7);
using var lease = await entities.AcquireAsync(7);
Require(loaded is not null && ReferenceEquals(loaded, lease?.Entity) && entities.StrongCount == 1,
    "The generated key did not resolve to the canonical leased entity.");
var transactionScope = new UiRamContext();
var member = new Mixer();
using var transaction = transactionScope.BeginTransaction();
var receipt = transaction.Set(member, MixerBase.ObservableKeys.Level, 8)
    .Edit(member.Queue, draft => draft.Add(3))
    .Validate(() => member.Total == 10 && member.Queue.Count == 1, "The candidate is incomplete.")
    .Commit();
Require(receipt.TryGetValue(out var commit) && commit.Revision == 1 && member.Queue[0] == 3,
    "The generated writable key did not participate in an atomic transaction.");
transaction.Dispose();
await using var navigation = new UiNavigationScope(new PackagePresenter());
var track = new UiPageKey<int>("track");
await navigation.NavigateAsync(track.At(1));
await navigation.NavigateAsync(track.At(2));
var input = new UiInputRouter(new PackageDispatcher());
using var pageInput = input.RegisterNavigation(UiInputLayer.PageScope, navigation);
Require(input.Resolve(UiInputGesture.Escape) == UiInputAction.Back, "The packaged Escape binding did not navigate back.");
Require(input.Resolve(UiInputGesture.MouseBack) == UiInputAction.Back, "The packaged mouse Back binding was not available.");
var back = await input.RouteAsync(new(UiInputAction.Back, UiInputSource.Mouse));
Require(back.Status == UiInputStatus.Handled && navigation.Snapshot.Current?.Page.Get(track) == 1 && navigation.CanGoForward,
    "The packaged input router did not navigate back and retain the forward entry.");
var diagnostics = new UiDiagnosticBuffer(2);
var emitter = new UiDiagnostics(TimeProvider.System, diagnostics);
emitter.TryWrite("smoke", "configured");
emitter.TryWriteMetric("smoke", "navigation-revision", navigation.Snapshot.Revision);
emitter.TryWrite("smoke", "sample-error", EventLevel.Warning, new UiError("smoke.failure", "A private source value."));
await using var exported = new MemoryStream();
await diagnostics.ExportAsync(exported);
exported.Position = 0;
using var report = JsonDocument.Parse(exported);
var samples = report.RootElement.GetProperty("samples");
Require(report.RootElement.GetProperty("overwritten").GetInt64() == 1 && samples.GetArrayLength() == 2 && samples[0].GetProperty("value").GetDouble() == navigation.Snapshot.Revision &&
    samples[1].GetProperty("error").GetBoolean() && !samples[1].TryGetProperty("message", out _),
    "The packaged diagnostics did not export a bounded metadata snapshot.");
Console.WriteLine("The packaged observable, navigation, input, and diagnostics APIs passed their behavioral checks.");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

internal class ExistingBase
{
    internal int ExistingBaseMember => 12;
}

[ObservableObject]
internal partial class MixerBase : ExistingBase
{
    [Observable] public partial int Level { get; set; } = 1;
}

[ObservableObject]
internal sealed partial class Mixer : MixerBase
{
    [Observable] public partial int Trim { get; set; } = 2;

    [ObservableCollection] public partial UiObservableCollection<int> Queue { get; }

    [Computed(nameof(ComputeTotal), nameof(Level), nameof(Trim))]
    public partial int Total { get; }

    private int ComputeTotal() => Level + Trim;
}

[ObservableObject, Entity]
internal sealed partial class PlaybackTrack
{
    [EntityKey] public int TrackId { get; init; }
}

internal sealed class PackagePresenter : IUiNavigationPresenter, IUiNavigationActivation
{
    public ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IUiNavigationActivation>(this);

    public ValueTask ApplyAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    public ValueTask RollbackAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class PackageDispatcher : IUiDispatcher
{
    public bool IsDispatchRequired => false;
    public bool TryDispatch(Action callback) { callback(); return true; }
}
