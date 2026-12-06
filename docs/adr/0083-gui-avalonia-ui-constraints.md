# The UI works around Avalonia's command, popup and clipping behavior in fixed ways

Status: Accepted

## Context
Several Avalonia behaviors shape how Snow's views are written:
- A button's command runs after its `Click` event; closing a menu or popup in `Click` removes the button before its
  command runs.
- Flyouts and popups stay above everything in the window, including Snow's own dialog overlay.
- Popups do not inherit the window's bitmap interpolation setting.
- A popup is a plain rectangle that clips its content.
- An image inside a rounded `Border` keeps square corners.
- Content is clipped to a list's bounds, which include padding but not margin.
- A horizontal `StackPanel` lets text run on instead of trimming it.
- The view binds to instance properties only.
- Snow's text is English.

## Decision
- Menu choices (friend menu, player menu, account menu) close their popup with `Dispatcher.UIThread.Post` after the
  click.
- When a dialog opens, the friends, notifications and account flyouts are closed first; a dialog with a field gets
  focus at `DispatcherPriority.Input`. A click beside the dialog dismisses it.
- Flyouts are a raised card with a margin inside the popup, so the shadow fits and the rounded corners do not end in
  a square edge. Rotation tiles use the map picture as the tile's own rounded background, with the "now" frame drawn
  over it. The library grid has padding above the first row for the hovered cover's 4 px lift and its ring. Names
  that must trim sit in a `Grid` column.
- Static facts exposed to the view (`ShowPing`, `PingWorks`) are instance properties with CA1822 suppressed.
- The app's culture is `en-US`, so numbers match the English text ("3.9 GB", not "3,9 GB").
- All colors come from theme tokens, one set per theme; colors on artwork (cover fades) are the same in both themes
  because the fade is always dark. The game page's key art fades into the page with a short edge in light mode (a long
  fade of dark art into white turns gray) and a long one in dark mode.
- The title bar is solid in the window's color on every page; its empty part drags the window. Snow draws its own
  frame; friends, notifications and the account sit in the top-right corner, or left of the window's own buttons when
  Avalonia draws those into the title bar.
- The drawn frame is Snow's own `WindowDecorationsTheme` (`SnowWindowDecorations`, after Fluent's): no title text and
  no full-screen button, 46x40 caption buttons flush with the top-right corner. Its button strip
  (`CaptionButtonStrip`) tells the window how wide it is, so the title bar controls stay left of it.

## Where
- `src/Snow.Gui/Views/MainWindow.axaml.cs` (`ClosePanels`, `OnAccountMenuClick`, `PlaceTitleControls`)
- `src/Snow.Gui/Theme/WindowDecorations.axaml`, `src/Snow.Gui/Controls/CaptionButtonStrip.cs` (window frame)
- `src/Snow.Gui/Views/ServersView.axaml.cs`, `src/Snow.Gui/Views/FriendsPanel.axaml.cs` (menu click handlers)
- `src/Snow.Gui/Controls/Avatar.cs`
- `src/Snow.Gui/Theme/Controls.axaml`, `src/Snow.Gui/Theme/Tokens.axaml`
- `src/Snow.Gui/Views/ServersView.axaml`, `src/Snow.Gui/Views/LibraryView.axaml`, `src/Snow.Gui/Views/GameView.axaml`
- `src/Snow.Gui/ViewModels/SettingsViewModel.cs` (CA1822 suppression)
- `src/Snow.Gui/App.axaml.cs` (`App.Initialize`)
