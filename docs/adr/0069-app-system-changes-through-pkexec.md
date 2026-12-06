# System changes games need on Linux are made through pkexec; Snow itself never runs as root

Status: Accepted

## Context
BF3 and BF4 ping servers through Wine, which needs unprivileged ICMP sockets. The kernel allows them only to groups in
`net.ipv4.ping_group_range`, which some distributions (Linux Mint) leave empty, so in-game ping shows nothing. The
Gravatar relay also needs a hosts entry and port 80. A Flatpak cannot change the system from inside.

## Decision
- Snow asks for the admin password through polkit (`pkexec`, the system's own dialog) to write
  `/etc/sysctl.d/60-snow-ping.conf` with `net.ipv4.ping_group_range = 0 2147483647` (and to remove it again, resetting
  to `1 0`), and to apply the Gravatar relay's change. pkexec exit codes 126/127 mean the dialog was closed or refused.
- Under Flatpak, or where pkexec is missing, Snow shows the commands to run by hand instead.
- Distribution packages set these at install time instead.

## Consequences
No part of Snow runs as root; each change is a small, removable file under `/etc/sysctl.d`.

## Where
- `src/Snow.App/SystemFixes.cs` (`SystemFixes`)
