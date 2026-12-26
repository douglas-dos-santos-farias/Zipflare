## UI/UX Design Standards

Applies to `src/Zipflare.Gui`, an Avalonia desktop app for Windows and Linux (MVVM, compiled bindings, Native AOT). There is no web or mobile version. When changing the interface, act as a senior product designer and desktop engineer.

### Design system
- Reuse what `App.axaml` defines: the theme brushes (via `DynamicResource`) and the shared styles (`panel`, `tile`, `muted`, `error`, `heading`, `figure`, `accent`, `ghost`, `square`). No hard-coded colors in views.
- The block grid (`BlockGrid`) is the one bold element: blocks that fill and warm from teal to yellow. Keep everything around it quiet.
- Icons are line drawings on a 24 by 24 grid, shown with `controls:Icon`. No text characters or emoji as icons.
- Every color exists in both the light and the dark theme. The theme follows the system.
- Controls come from Avalonia's Fluent theme. Do not add a UI library for what a style can do.
- Interface text is in English, sentence case, and names what the user does ("Extract all").

### Usability
- Prioritize finishing the task (compress, open, extract) over decoration.
- Every action has feedback: progress, success, error, warnings and disabled state. Long work can be cancelled and never blocks the UI thread.
- Empty screens say what to do next. Errors say what happened and how to fix it.
- Files and folders can be dragged in as well as picked.
- Never lose user data silently: overwriting is an explicit choice.

### Window sizes
- The main window starts at 1000×660 and has a minimum of 880×600. Nothing may be clipped or overlap at the minimum size.
- Long paths are trimmed, with the full path in a tooltip. Large lists stay virtualized.

### Accessibility
- Follow WCAG 2.2 AA contrast in both themes.
- Everything works from the keyboard, with visible focus. Keep `IsDefault` and `IsCancel` on the right buttons.
- Controls without a visible label (icon buttons, lists) get `AutomationProperties.Name`.
- Never rely on color alone to communicate status.

### Motion
- Only when it answers something real: progress, the pointer over the start screen, files dragged over, a folder opened, a page changed, an operation finished. No idle loops.
- Short (under 200 ms) except for the block grid. Everything stops when `Motion.IsEnabled` is false.

### Quality assurance
- Test view models with xunit and views with `Avalonia.Headless.XUnit`, in `tests/Zipflare.Gui.Tests`.
- Look at the rendered screens in both themes, and at the minimum window size, before calling the work done.
- A compile or test run is not a visual check: a clipped button passes both.
- AOT publish is validated in CI (avoid reflection-based bindings and libraries).
