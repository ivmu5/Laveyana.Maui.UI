# Native Windows caption reconciliation

The shared chrome owns the title area and all four window buttons on Windows versions supporting AppWindow title-bar customization. MAUI/WinUI can finalize its own title-bar configuration after the library attaches. Reapply collapsed native title-bar state after SetTitleBar, on activation, and when returning to an overlapped presenter. The deferred check is coalesced and skips fullscreen or disposed windows. It does not install a second native caption or a custom frame.

Manual validation: first launch, activate/deactivate, minimize/restore, maximize/restore, F11/Escape, DPI changes between monitors, resize, click navigation and all caption buttons, verify dragging and system snap. Check that the OS caption never appears behind the toolkit caption. Unsupported Windows versions retain the existing null-return policy; no new legacy frame is introduced here.
