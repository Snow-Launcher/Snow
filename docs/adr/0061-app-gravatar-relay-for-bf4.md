# BF4's Battlelog avatars are restored by an opt-in local Gravatar relay on port 80

Status: Accepted

## Context
BF4's built-in Battlelog pages load profile pictures from `http://www.gravatar.com/avatar/...`. Gravatar now answers
plain HTTP only with a redirect to HTTPS, which BF4's 2013 client does not follow, so the pictures are missing for
everyone, the EA app included. `secure.gravatar.com` is not redirected. A player without a Gravatar is redirected to
Battlelog's default picture at `http://i1.wp.com/...`, an HTTPS-to-HTTP downgrade that HttpClient will not follow (nor
can BF4). On Linux, ports below 1024 need root unless `net.ipv4.ip_unprivileged_port_start` is lowered.

## Decision
- With a one-time, opt-in, admin-rights change, `www.gravatar.com` points to `127.0.0.1` in the hosts file (a marked line,
  so it can be removed) and on Linux `/etc/sysctl.d/60-snow-gravatar.conf` sets `ip_unprivileged_port_start=80`.
  `snow gravatar off` undoes both.
- The app's switch makes the change itself: on Windows it starts `snow-app.exe --gravatar-system-on|off` with a UAC
  prompt (as for the EA stub), on Linux it uses pkexec. Only a Flatpak, or Wine without pkexec, is told to use the
  terminal. The relay starts and stops at once with the switch, not only at Snow's next start.
- The relay listens on `127.0.0.1:80`, answers only `GET /avatar/<hash>[.ext][?query]` (anything else gets 404), and
  fetches the same picture over HTTPS from `secure.gravatar.com`, following redirects itself and upgrading relative or
  http targets to https.

## Consequences
Avatars work in BF4 again. The hosts change affects every program on the machine for `www.gravatar.com`, which is why it
is opt-in and reversible.

## Where
- `src/Snow.App/GravatarRelay.cs` (`GravatarRelay`, `GravatarSetup`)
- `src/Snow.App/SystemFixes.cs` (`SystemFixes`)
