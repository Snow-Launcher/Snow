# Battle reports get their own page and a short list on each game page; details load only when opened

Status: Accepted

## Context
Battlelog keeps a list of recent rounds for every soldier in BF3, BF4 and Hardline. Snow already read these lists
for `snow reports`, across all signed-in accounts. Players with several accounts want one place for all of them, and
the game page is where people look right before or after playing. Each report's details (kills, deaths, score) need
their own Battlelog sign-in plus a request, so loading them for a whole list is slow. BF4 reports often do not list
the player at all (seen in real reports from 2026-11-29), and they mark the winning team with `teams[].isWinner`
instead of BF3's `winner`. Hardline's report list answers "You need to play a multiplayer match first" even for a soldier
with 50 rounds, and the overview's `latestGameReports` is empty (checked 2026-12-01).

## Decision
- A "Battle reports" icon in the rail, shown when the library has BF3 or BF4, opens a page with every
  report of every account, newest first, grouped by day ("Today", "Yesterday", weekday, then the date). Chips filter
  by game (only games that have reports), a dropdown by soldier when there is more than one. A click shows the report
  on the right: map art, result, soldier, kills, deaths, K/D, score and a link to the full report on Battlelog.
- Each Battlelog game page shows its last five reports under "Recent battles". A row opens the Reports page on that
  report; "All n" opens it filtered to the game.
- `BattleReportService` keeps one Battlelog session per account for ten minutes (a sign-in takes about 3 s, a
  request 0.1 to 0.7 s); when a reused session fails, or answers with a web page instead of data, it signs in again
  once.
- Each game's list is read on its own, so one game failing doesn't hide the others. A web page instead of data (an
  error or maintenance page) is reported with its title, not as a JSON parse error, but only for a game the account
  has archived reports of. Battlelog also answers with a web page for a game the account never played; that is no
  error, so it stays quiet (asked for one game, Snow says the account has no reports there). Until 10 Dec 2026 an
  account without a BF3 or BF4 soldier got a "try again later" warning on every refresh.
- `BattleReportCache` holds the list for two minutes, shared by both places, and keeps each report's details once
  loaded. Details load only for the report that is opened.
- Battle reports are for BF3 and BF4 only (`BattleReports.Games`). Hardline's were dropped on 10 Dec 2026: Battlelog
  has stored none since June 2025 (see the amendment below), and asking for them only brought warnings for accounts
  without a Hardline soldier. Its game page has no "Recent battles", the rail shows Battle reports only with BF3 or
  BF4 in the library, and Hardline reports archived before are no longer shown.

- "Full scoreboard" replaces the list with the battle's teams, shown with the server browser's team table
  (`TeamsList`, shared with the Servers tab): rank icons, squads, score, K/D, friends and the player's own accounts
  marked, and the same player menu (add as friend, withdraw a request, Battlelog profile, copy name, block), without
  "Join their squad" and without ping. Players who left early are marked "left". Friend requests, withdrawals and
  avatars live in `PlayerRequests`, used by both pages. It comes from the same report request as the stats (`BattleReports.ParseDetails`).
- Battlelog keeps a report's content for about two weeks (2026-11-20 still there on 2026-12-01; 2025-07 and older gone)
  while its list still names the battle. Such a report answers `isBrokenBattleReport: true`; Snow says the report is
  no longer kept and offers no Battlelog link, since Battlelog's page would only say "Battle Report no longer available".
  Rows older than 14 days are dimmed before they are opened; opening one still asks Battlelog.
- The result comes from the list, and from the details once they are loaded. BF4's winner is read from
  `teams[].isWinner`. When the player is not in a report, the page says that Battlelog has no details for it.

## Consequences
- Opening the page costs one sign-in and one list request per game and account; opening a report after that costs
  only its own request.
- Many BF4 rows show no result ("–") because Battlelog stores none for them.

## Where
- `src/Snow.Gui/Services/BattleReportCache.cs`, `src/Snow.Gui/ViewModels/ReportsViewModel.cs`, `src/Snow.Gui/ViewModels/ReportRows.cs`, `src/Snow.Gui/Views/ReportsView.axaml`
- `GameViewModel.LoadBattlesAsync` and "Recent battles" in `GameView.axaml`
- `BattleReports.ParseDetails` in Snow.Core, `BattleReportService` in Snow.App

## Amendment (2026-12-05): Hardline's list comes from "load more"

Battlelog's own soldier page asks `/bfh/warsawbattlereportspopulate/{personaId}/8192/1/` first, and for Hardline that
answers "You need to play a multiplayer match first" (`useAgora: true`) for every soldier, signed in or not, even one
with 27,000 rounds. Its "Load more" button asks `/bfh/warsawbattlereportspopulatemore/{personaId}/8192/1/{timestamp}/`
for the reports older than `timestamp`, and that one works: with the current time it answers the newest ten reports in
BF4's format (`gameReportId`, `createdAt`, `map`, `gameMode`, `winner`, `playerTeam`, `name`). Each report opens
with the same `loadgeneralreport` and `loadplayerreport` requests as BF4, with `teams[].isWinner` and per-player kills,
deaths and `combatScore`. Snow reads Hardline's list from the "load more" request with the current time.

Battlelog stopped storing Hardline reports around 2025-06-05: none of 23 players on Hardline servers on 2026-12-05
had a report after 2025-06-05 02:55 CEST, while their old reports (back to 2024) still list and open. Rounds played
since then never show up, so for the two Snow accounts (0 Hardline rounds in Battlelog's overview) the list is empty.
The overview's `latestGameReports` doesn't exist for Hardline. The game page says no reports have been stored since
June 2025 instead of saying Hardline has none.

Superseded on 2026-12-10: Snow no longer reads Hardline battle reports at all.
