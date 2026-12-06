# Test builds update to the final release and download their app by their full tag

Status: Accepted

## Context
Releases such as `v0.1.0-test2` are built with `-p:Version=0.1.0-test2`, so the build's informational version is
`0.1.0-test2+<commit>`. Versions are compared without suffixes (0066), so a test build saw the final `v0.1.0` as the same
version and never updated to it. A downloaded Snow that installs itself fetches its app from its own release, and asked
for `v0.1.0` instead of `v0.1.0-test2`, which does not exist.

## Decision
- A release is newer when its version is higher, or when it has the same version, the running build is a test build
  (a `-` suffix) and the release is not.
- A build's own release tag is `v` plus its informational version without the `+<commit>` part.
- When a release has no app for this system and an app is installed, the update warns that the app stays at the old
  version. It still updates `snow`.

## Consequences
- `releases/latest` never returns a pre-release, so one test build is not offered the next test build.

## Where
- `src/Snow.App/SelfUpdate.cs` (`IsNewer`, `TagFor`, `ApplyAsync`)
