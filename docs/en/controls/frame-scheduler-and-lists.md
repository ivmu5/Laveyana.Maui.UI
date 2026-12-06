# Display source and fixed-height lists

English | [Русский](../../ru/controls/frame-scheduler-and-lists.md) · [Documentation](../README.md)

Give `UiFrameScheduler` one frame source for its window. On Android the factory can use `UiAndroidFrameLoop.Start`. Keep its dispatcher and native callback on the UI thread. Dispose the scheduler when the window closes.

A subscription added during dispatch begins on the next tick. Disposing a subscription releases its delegate, and the ongoing dispatch skips it. The last active subscription stops the source. A source generation guards against late callbacks from a stopped source.

`UiVirtualList` tracks realized rows by row index. Rows still in the viewport keep their geometry, and `Refresh` runs the application binder on them again. A scratch list collects rows leaving the viewport. The list validates each replacement snapshot once. Size or data changes made during refresh are handled on the next pass. Unloading releases bindings and pooled rows. When the viewport shrinks, the pool is bounded by the realized range.

Android Showcase includes loads of 100, 1,000, 10,000, and 50,000 rows, along with the notification host, the shared color picker, and two display subscriptions. Use attached row counts and update counters to check lifecycle and load. Windows and Android have compile-time consumer checks. Measure actual presentation with platform tools.
