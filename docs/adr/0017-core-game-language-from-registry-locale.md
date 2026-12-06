# A game's language is its registry Locale, passed on at launch

Status: Accepted

## Context
EA games ship every language they have. The one they use is the registry value `Locale` under the game's key (or its
WOW6432Node twin), set by its installer and by the EA app. It is passed to the game at launch as `EAGameLocale` and
over LSX (`INSTALLED_LANGUAGE`). Locales are EA's form, `de_DE`. A game's languages are in `installerdata.xml`
(`<locales>`, or BF3's `<localeInfo locale=...>`). On Windows the keys are under HKLM and need admin rights.

## Decision
- The default is the system UI language as an EA locale; a wanted language the game lacks falls back to the same
  language in another region, then `en_US`, then the game's first.
- Launches only read `Locale`. It is written only when the user picks a language whose files are on disk, and only in
  keys that exist and differ. On Windows, keys that are denied are written by one elevated `reg.exe` run (one UAC
  prompt, `/reg:64` or `/reg:32` per view); a declined prompt is a failure. Under Wine, `reg add`.

## Where
- `src/Snow.Core/Game/GameLanguage.cs` (`GameLanguage`)
