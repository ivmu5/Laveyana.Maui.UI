using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.State.Collections;
using Laveyana.Maui.UI.State.Generated;

namespace Laveyana.Maui.UI.State.Transactions;

/// <summary>Reports a committed group revision and any failures from observers after the commit.</summary>
/// <param name="Revision">The group revision after the operation.</param>
/// <param name="ObserverFailures">Failures raised by observers of already committed changes.</param>
public sealed record UiRamCommit(long Revision, IReadOnlyList<Exception> ObserverFailures);

/// <summary>Stages writes to generated state and collections for a single RAM commit.</summary>
public sealed class UiRamTransaction : IDisposable
{
    private readonly UiRamContext _context;
    private readonly Dictionary<object, Participant> _participants = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Func<bool> Check, string Message)> _validators = [];
    private bool _finished;
    private bool _editing;

    internal UiRamTransaction(UiRamContext context) => _context = context;

    /// <summary>Stages a value using a generated writable property key.</summary>
    public UiRamTransaction Set<T>(IObservableState state, UiKey<T> key, T value)
    {
        EnsureActive();
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(key);
        if (state is not IGeneratedObservableModel generated)
            throw new ArgumentException("RAM transactions use generated writable model properties.", nameof(state));
        var core = generated.GeneratedState.TransactionCore;
        var property = core.TransactionProperty(key);
        if (!_participants.TryGetValue(core, out var participant))
        {
            participant = new ModelEdit(core);
            _participants.Add(core, participant);
        }
        ((ModelEdit)participant).Writes.Add(() => core.WriteTransaction(property, value));
        return this;
    }

    /// <summary>Applies edits to an isolated collection draft, preserving entry identities during moves and synchronization.</summary>
    public UiRamTransaction Edit<T>(UiObservableCollection<T> collection, Action<UiObservableCollection<T>> edit)
    {
        EnsureActive();
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(edit);
        collection.VerifyAccess();
        bool staged = _participants.TryGetValue(collection, out var existing);
        var participant = staged ? (CollectionEdit<T>)existing! : new CollectionEdit<T>(collection);
        var draft = staged ? participant.Draft.CloneCommitted() : participant.Draft;
        _editing = true;
        try
        {
            edit(draft);
            participant.Draft = draft.CloneCommitted();
        }
        finally { _editing = false; }
        _participants.TryAdd(collection, participant);
        return this;
    }

    /// <summary>Checks an invariant of the candidate values before publishing any commit.</summary>
    /// <remarks>Read candidate model getters and collection items. Keep validators free of side effects.</remarks>
    public UiRamTransaction Validate(Func<bool> invariant, string rejection)
    {
        EnsureActive();
        ArgumentNullException.ThrowIfNull(invariant);
        ArgumentException.ThrowIfNullOrWhiteSpace(rejection);
        _validators.Add((invariant, rejection));
        return this;
    }

    /// <summary>Commits all staged changes or rolls them back before any notification.</summary>
    /// <remarks>A conflicting source revision or an open update rejects the entire commit.</remarks>
    public UiResult<UiRamCommit> Commit()
    {
        EnsureActive();
        var participants = _participants.Values.ToArray();
        if (!_context.TryEnterCommit()) return Failure("transaction.busy", "A commit or snapshot capture is already active.");
        _finished = true;
        int opened = 0;
        bool committed = false;
        try
        {
            for (; opened < participants.Length; opened++)
                if (!participants[opened].TryOpen())
                    return Failure("transaction.conflict", "A participant changed revision or has an open update.");

            foreach (var participant in participants) participant.Apply();
            foreach (var participant in participants) participant.Prepare();
            foreach (var (check, message) in _validators)
                if (!check()) return Failure("transaction.rejected", message);

            long revision = participants.Any(static participant => participant.HasChanges) ? checked(_context.Revision + 1) : _context.Revision;
            foreach (var participant in participants) participant.Accept();
            _context.BeginPublishing(revision);
            committed = true;
            var failures = new List<Exception>();
            foreach (var participant in participants)
            {
                try { participant.Publish(); }
                catch (AggregateException failure) { failures.AddRange(failure.Flatten().InnerExceptions); }
                catch (Exception failure) { failures.Add(failure); }
            }
            return UiResult<UiRamCommit>.Success(new(revision, failures.AsReadOnly()));
        }
        catch (Exception error) when (!committed)
        {
            return Failure("transaction.prepare", string.IsNullOrWhiteSpace(error.Message) ? "Transaction preparation failed." : error.Message);
        }
        finally
        {
            for (int i = opened - 1; i >= 0; i--)
            {
                if (!committed) participants[i].Rollback();
                participants[i].Close();
            }
            _context.EndCommit();
            _participants.Clear();
            _validators.Clear();
        }
    }

    /// <summary>Discards a staged transaction that has not been committed.</summary>
    public void Dispose()
    {
        if (_finished) return;
        EnsureActive();
        _finished = true;
        _participants.Clear();
        _validators.Clear();
    }

    private void EnsureActive()
    {
        _context.VerifyAccess();
        ObjectDisposedException.ThrowIf(_finished, this);
        if (_editing) throw new InvalidOperationException("A collection draft is being edited.");
    }

    private static UiResult<UiRamCommit> Failure(string code, string message) => UiResult<UiRamCommit>.Failure(new UiError(code, message));

    private abstract class Participant
    {
        internal abstract bool HasChanges { get; }
        internal abstract bool TryOpen();
        internal virtual void Apply() { }
        internal virtual void Prepare() { }
        internal abstract void Accept();
        internal abstract void Publish();
        internal virtual void Rollback() { }
        internal abstract void Close();
    }

    private sealed class ModelEdit(ObservableStateCore core) : Participant
    {
        private readonly long _expectedRevision = core.Revision;
        private UiStateChangeSet? _prepared;

        internal List<Action> Writes { get; } = [];
        internal override bool HasChanges => _prepared is not null;
        internal override bool TryOpen() => core.TryBeginTransaction(_expectedRevision);
        internal override void Apply() { foreach (var write in Writes) write(); }
        internal override void Prepare() => _prepared = core.PlanCommit();
        internal override void Accept() => core.AcceptCommit(_prepared);
        internal override void Publish() { if (_prepared is { } change) core.Publish(change); }
        internal override void Rollback() => core.RollbackTransaction();
        internal override void Close() => core.EndTransaction();
    }

    private sealed class CollectionEdit<T>(UiObservableCollection<T> collection) : Participant
    {
        private readonly long _expectedRevision = collection.Revision;
        private UiObservableCollection<T>.PreparedEdit? _prepared;

        internal UiObservableCollection<T> Draft { get; set; } = collection.CloneCommitted();
        internal override bool HasChanges => _prepared is not null;
        internal override bool TryOpen() => collection.TryBeginTransaction(_expectedRevision);
        internal override void Apply()
        {
            _prepared = collection.PrepareEdit(Draft);
            if (_prepared is { } edit) collection.PreviewEdit(edit);
        }
        internal override void Accept() { if (_prepared is { } edit) collection.AcceptEdit(edit); }
        internal override void Publish() { if (_prepared is { } edit) collection.PublishEdit(edit); }
        internal override void Rollback() { if (_prepared is { } edit) collection.RollbackEdit(edit); }
        internal override void Close() => collection.EndTransaction();
    }
}
