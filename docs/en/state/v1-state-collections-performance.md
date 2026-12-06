# S05 – Observable and projection performance

English | [Русский](../../ru/state/v1-state-collections-performance.md) · [Documentation](../README.md)

The collection view now has an incremental path for a single unique generated
observable item when the source membership/order has not changed. Its predicate
runs once and a stable binary search finds the new location in the existing
projection (source order breaks equal comparer keys). A single Add, Remove or
Move notification is emitted, even for long moves. If inclusion and location
are unchanged, the existing projection array and revision are retained.

R06 replaces the flat committed projection with private immutable 256-entry
pages and a shallow directory. Indexed reads stay O(1). A local move copies
only affected pages plus the directory, while snapshots and existing enumerators
keep their previous page references. The incremental path also maintains an
integer visible-position table indexed by the existing source positions:
old-position lookup (including filtered-out entries) is O(1). Public arbitrary
IndexOfEntry remains a linear scan; it does not depend on the mutable owner-only
index. Updating the table touches the affected interval, not the whole source.
The directory copy is O(n/256); long moves and head insert/remove still require
O(n) work and can allocate nearly a full projection. The new table costs four
bytes per source occurrence when incremental projection is eligible. Full
rebuilds may temporarily hold both a flat array and its pages. This is not a
general logarithmic-update tree or a universal speedup. Captured entry snapshots
preserve membership/order, not immutable item values.
Source structural edits, multiple changed items, repeated occurrences, custom
observable implementations, reentrant notifications and RAM transactions use
the existing full refresh path. Explicit Refresh always re-evaluates the whole
projection, including external predicate/comparer settings. All predicates and
comparers must be pure and their item dependencies must be declared.

Observable commit planning reuses original-value records (clearing old references
on accept/rollback), replaces the temporary changed-property hash set with
planning flags, and avoids a snapshot builder and full property scan for a single
changed property. Unobserved commits skip UI publication. Immutable revision
snapshots, transaction semantics and notification ordering remain.
Standalone commit preparation failures roll back both generated writable fields
and computed caches; observer errors after a successful commit do not roll it back.
Init-only generated properties can be initialized immediately but cannot be edited
inside a deferred batch, because their generated setters cannot be called by rollback.

Regression coverage includes a 10,000-item projection with one filter call and
at most 15 comparisons for a long move, deterministic randomized projection
equivalence, duplicate/stable ordering, reentrant publication, transaction updates,
and failed computed evaluation. A changed-value allocation sample reports bytes
per commit through the test output. No universal allocation or timing claim is
made until before/after benchmarks on representative devices are available.
