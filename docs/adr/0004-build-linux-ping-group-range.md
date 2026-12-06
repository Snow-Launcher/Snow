# Linux needs net.ipv4.ping_group_range open so games under Wine can show their ping

Status: Accepted

## Context
Battlefield 3 and 4 ping servers, and under Wine that needs pings without root (unprivileged ICMP
sockets). The kernel allows those only to the groups in `net.ipv4.ping_group_range`, which some
distributions (Mint) leave empty. systemd's own default is `0 2147483647`.

## Decision
`packaging/linux/sysctl.d/60-snow-ping.conf` sets `net.ipv4.ping_group_range = 0 2147483647`. It belongs in
`/etc/sysctl.d` (or `/usr/lib/sysctl.d`) and is applied with `sysctl --system`. Snow.App installs the same
line to `/etc/sysctl.d/60-snow-ping.conf` on request (`SystemFixes`); the release `.deb` does not ship it
yet.

## Consequences
Every user can send ICMP echo requests, as on systemd's default.

## Where
- `packaging/linux/sysctl.d/60-snow-ping.conf`
- `src/Snow.App/SystemFixes.cs` (`PingFile`, `PingLine`)
