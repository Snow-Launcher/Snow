# Code has no comments; decisions live in ADRs

Status: Accepted

## Context

Snow's code had about 4,200 comment lines. Most repeated the code, some had gone stale, some excused shortcuts, and
some recorded real decisions where nobody looking for them would find them.

## Decision

- Comments are not allowed in C# or `.axaml`. The `SNOW0001` analyzer (`src/Snow.Analyzers`) reports them, and the
  build treats it as an error.
- A file that still has comments is listed in `comments.baseline` (`path<TAB>allowed`). The number may only go
  down: `SNOW0002` fails the build while an entry is higher than the file needs, and `tools/comment-ratchet.sh`
  lowers it.
- Decisions go into `docs/adr`. A shortcut that once needed an excuse gets an issue instead.
- The `/delete-comment` skill (`.claude/skills/delete-comment`) repeats the clean-up.

## Consequences

Names, types and tests carry what the code does. Why it does it is in an ADR, found through `docs/adr/README.md`.
Raising a baseline entry or running `comment-ratchet.sh init` is a deliberate, reviewed change.

## Where

- `src/Snow.Analyzers/NoCommentsAnalyzer.cs`
- `Directory.Build.targets`, `comments.baseline`, `tools/comment-ratchet.sh`
