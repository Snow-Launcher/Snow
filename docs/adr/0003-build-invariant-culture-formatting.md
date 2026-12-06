# Formatting is culture-explicit everywhere, with System.Globalization imported globally

Status: Accepted

## Context
Snow builds protocol strings, hashes, URLs and file contents that must not change with the user's
locale. Analyzer rule CA1305 flags formatting calls that do not pass an `IFormatProvider`, and warnings
are errors.

## Decision
Formatting passes `CultureInfo.InvariantCulture` explicitly, and `Directory.Build.props` adds a global
`using System.Globalization` so every project can do so without a per-file import.

## Consequences
Output is the same on every locale; code must keep passing the culture explicitly.

## Where
- `Directory.Build.props` (`<Using Include="System.Globalization" />`)
