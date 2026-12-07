# Laveyana.Maui.UI documentation

English | [Русский](../ru/README.md) · [Project README](../../README.md)

Start with the platform and integration guides. Use the topic folders for API contracts, maintenance, and historical checks.

## Getting started

- [Architecture overview](getting-started/architecture.md)
- [Platform capabilities](getting-started/platforms.md)
- [Showcase and diagnostics](getting-started/v1-integration.md)
- [Windows title bar](getting-started/windowing.md)
- [Application integration and migration](getting-started/migration.md)

## Workspace and navigation

- [Window navigation service](workspace/v1-navigation-service.md)
- [Navigation callbacks and shutdown](workspace/v1-navigation-reentrancy.md)
- [Input and rendering reliability](workspace/v1-input-rendering.md)
- [Page sections and retention](workspace/v1-workspace-lifecycle.md)
- [Workspace ownership and shutdown](workspace/v1-workspace-shutdown.md)

## State and persistence

- [Observable state ownership](state/v1-state-ownership.md)
- [Observable and projection performance](state/v1-state-collections-performance.md)
- [Immutable collection pages](state/v1-collection-pages.md)
- [Automatic persistence integration](state/v1-persistence-integration.md)
- [Safe persistence shutdown](state/v1-persistence-shutdown.md)
- [Fair saves and producer backpressure](state/v1-persistence-backpressure.md)

## Background jobs

- [Resource permits and checkpoints](background-jobs/v1-resource-optimization.md)
- [Scheduler shutdown and cancellation](background-jobs/v1-scheduler-reliability.md)

## Controls and presentation

- [Frame sources and fixed-height lists](controls/frame-scheduler-and-lists.md)
- [Shared display controls and gestures](controls/shared-display-controls.md)
- [Overlay dismissal and focus](controls/v1-overlay-reliability.md)
- [Notification limits, groups, and accumulation](controls/v1-notification-capacity.md)
- [Numeric input and range rules](controls/v1-number-input.md)

## Testing and publishing

- [Observable generator diagnostics](maintainers/generator-diagnostics.md)
- [Stress and device verification](maintainers/v1-stress-device-verification.md)
- [V1 release readiness and API inventory](maintainers/v1-release-readiness.md)
- [Versioning rules](maintainers/versioning.md)
- [GitHub and NuGet publishing](maintainers/publishing.md)

## History and measurements

- [V1 starting baseline](history/v1-baseline.md)
- [V1 audit findings and measurements](history/v1-audit.md)
- [1.26.12.2 audit and measurements](history/v1.26.12.2-audit.md)
- [Early build and release verification](history/verification.md)
