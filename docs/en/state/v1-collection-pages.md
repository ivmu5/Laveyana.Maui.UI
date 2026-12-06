# R06 – Local projection changes without full-array allocation

English | [Русский](../../ru/state/v1-collection-pages.md) · [Documentation](../README.md)

UiCollectionView publishes immutable 256-entry pages instead of a flat array.
The page directory is shallow-copied; only the affected pages are allocated.
A short Move touching one page costs one page plus the directory, regardless
of total entry count. Insert/remove copies the affected suffix. Long moves still
copy the affected interval. Pages are not pooled or mutated after publication.
Read-only captured snapshots and existing enumerators retain their previous
order and item references. Indexed reads remain O(1).

The existing single-unique-generated-item fast path now uses a visible-position
table indexed by source positions. It is built on a full projection refresh
and repaired for the affected interval after a local change. Filtered-out
entries have position -1. This eliminates the previous O(n) old-position scan
and retains one predicate evaluation and O(log n) comparer calls. Arbitrary
public IndexOfEntry remains linear; the mutable index is owner-only and is
never exposed through snapshots. Source structural changes, multiple changes,
duplicate occurrences, transactions and explicit Refresh retain the full
rebuild fallback. Predicates and comparers must declare dependencies and be pure.

The directory uses O(n/256) references and the position table adds 4 bytes per
eligible source entry. The full rebuild still materializes a flat array then
copies it into pages; long moves, head inserts/removes and index repair remain
linear. Additional hashing during long index repairs may cost CPU. This is a
deliberate bounded change rather than replacing collection semantics with a
complex tree. Measure realistic workloads before extending it.

Tests cover random page edits against a reference list, exact page boundaries,
old snapshots/enumerators, source reordering, typed CopyTo and local moves in
100,000 entries. The local-move allocation regression budget is 128 KiB per
edit, including model commits and notifications, not a measured result until
CI executes. Existing two-view 100k stress and stable-order tests remain.
Actual Windows/Android UI latency, memory retention with long-lived snapshots,
and full-rebuild/long-move tradeoffs require representative measurements.
