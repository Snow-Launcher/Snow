# Downloads leave out unused languages using the game's installerdata.xml locale rules

Status: Accepted

## Context
Games carry large per-language files that most players never use. A game's `__Installer/installerdata.xml` (also
inside its download archive) says which files belong to which language, in one of two forms:
- newer games (BF4, The Sims 4): `<localeFilters><includes locale="de_DE"><include>/Data/Win32/Loc/de*.*</include>`,
  the files of each language; a file no language names is shared by all;
- older games (BF3, Hardline): `<localeInfo locale="de_DE"><exclude>...</exclude>`, the files to leave out for that
  language.

Patterns are paths from the game folder with `*` and `?` wildcards and are matched ignoring case. A pattern ending in
`/` names a whole folder (Jade Empire `/post/cs_CZ/movies/`, Dragon Age `/modules/.../vo/de-de/`); `*` stays within
one folder level, which is why Jade Empire lists `/post/cs_CZ/*` and its subfolders separately.

## Decision
`LocaleFilter` reads both forms. Patterns become anchored regular expressions (`*` matches within one path segment,
a trailing `/` matches everything below that folder, backslashes are treated as slashes, case-insensitive;
`ManifestPathPattern`). A file is kept when it is shared, when it belongs to a chosen
language (include form), or unless every chosen language excludes it (exclude form). A game without either form
cannot be filtered and is downloaded whole. Downloads default to the user's language; `--languages`/`--all-languages`
override it, and `language <game> <locale>` fetches a missing language's files before switching.

## Consequences
- Installs are smaller, and switching to another language means a further download.
- Updates and repairs only touch the languages on disk.

## Where
- `src/Snow.Content/Install/LocaleFilter.cs` (`Parse`, `Keep`, `IsLanguageFile`)
- `src/Snow.Core/Game/ManifestPathPattern.cs` (`ToRegex`)
- `src/Snow.Cli/Commands/GameFileCommands.cs` (`DownloadAsync`, `LanguageCommandAsync`, `UpdateCommandAsync`)
