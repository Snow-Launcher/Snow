# Two analyzer rules are switched off where they don't fit

Status: Accepted

## Context

The build runs the .NET analyzers at `latest-recommended` with warnings as errors. Two rules disagree with names
and conventions Snow uses on purpose.

## Decision

- `CA1720` (identifier contains a type name) is off everywhere. "Guid" is Battlelog's own name for a server id
  (`BflistServer.Guid`, a join's guid), not the `System.Guid` type.
- In `tests/`, `CA1707` (underscores in names), `CA1816` (`Dispose` calling `GC.SuppressFinalize`) and `CA1861`
  (constant arrays as arguments) are off. Underscore names (`Save_then_load_roundtrips`) are the xUnit
  convention, test classes are never derived from, and inline expected arrays read better than hoisted fields.

## Consequences

Server ids keep Battlelog's name. Test code follows xUnit habits instead of library rules.

## Where

- `.editorconfig`
