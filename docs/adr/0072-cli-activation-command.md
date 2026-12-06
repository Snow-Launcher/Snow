# `snow activate` takes the content id and install folder from EA's catalog, and can check the machine hash against a real license

Status: Accepted

## Context
Origin Online Activation (OOA) writes a `{contentId}.dlf` license keyed to the machine. The content id (Battlefield 3
is `71067`) and the install folder are per game; hardcoding them in profiles goes stale. The machine hash is computed
from hardware data; from license version 2 on, the GPU id is part of it, and a machine can have several video
controllers, so it is not known in advance which one EA used. An existing license's `MachineHash` is ground truth for
the machine it was issued on.

## Decision
- `activate [game] [dir]` resolves the content id and install folder from the catalog (cached for offline use);
  `--content <id>` and a directory override them. Flag values are not taken as positional arguments.
- With no flag it performs a full activation (fetch the license, write `{contentId}.dlf`); `--inspect` decrypts and
  prints an existing license; `--restore` puts back the backed-up original license.
- `--verify` compares the hash Snow computes for this PC (the one recipe in `Snow.Activation`, per license version) with
  an existing license's `MachineHash` and says match or mismatch (exit code 1); on a mismatch it lists the hashed
  fields that could not be read. `--dump` also prints the hashed input. There is no sweep over recipe variants.

## Consequences
- A mismatch is a finding to report, not something the CLI tries to work around.

## Where
- `src/Snow.Cli/Commands/ActivationCommands.cs` (`ActivateAsync`)
