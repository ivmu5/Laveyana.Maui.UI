# R05 – Numeric input and range contract

English | [Русский](../../ru/controls/v1-number-input.md) · [Documentation](../README.md)

UiNumberRange.Normalize first clamps finite input, rounds away from zero at
midpoints, and clamps once more. A non-aligned boundary can therefore have
more decimal places than Decimals. Bounds take precedence over presentation
precision. Normalization is idempotent and never returns outside a valid
range. Non-finite programmatic input retains the existing default/minimum
fallback. A sub-precision increment can still produce no change; Step is
an increment, not a mandatory grid of allowed values.

UiNumberInput uses BindableProperty coercion before change notification, so
CLR setters, SetValue and normal MAUI binding updates share the same target
value contract. ValueChanged reports effective changes only. The control
does not guarantee that MAUI rewrites a source property after coercing
an invalid source-to-target update; validate the model independently.
Normal valid two-way edits propagate through MAUI binding.

The entry accepts finite floating-point values in the current culture,
invariant decimal point, or comma decimal syntax without thousands
separators. Empty/incomplete/invalid/non-finite text restores the last
committed value instead of resetting it. Scientific notation remains
accepted for finite values. An external effective value change overwrites
an unfinished edit. Completed and Unfocused can both commit without
duplicate effective notifications. Reset and slider movement refresh
the displayed value even if normalization yields the same value.

Text normally uses compact fixed decimals, but falls back to the culture's
round-trip representation when needed to preserve the exact value, including
non-aligned endpoints and large numbers. Increment uses fused multiply-add
and saturates overflow in the intended direction. Disabled user commands
do not modify Value; programmatic updates are still allowed.

Slider bounds are initialized in a safe order, including wholly positive
or negative ranges outside the native control's default range. A slider
requires a finite range width. Entry-only mode accepts finite endpoints
even when their difference overflows. Native keyboard layout, IME,
accessibility and slider interaction on Windows/Android are still device
acceptance tasks; portable tests cover the managed contracts, not actual
platform input events.

When constructing `UiNumberInput`, the entry, slider and reset button receive
accessible names using the supplied title and unit. Range and reset wording
uses Russian for a Russian `CurrentUICulture` and English otherwise. The app
supplies its localized title and unit. Numeric formatting uses `CurrentCulture`.
