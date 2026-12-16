# Project rules — deviations from the spec kit

The kit's files are replaced on every update: `docs/specs/README.md`,
`docs/CLAUDE.md`, `/spec`, `/spec-drift`, `/cmd-go` and every skill the
kit ships (`specs`, `architect`, `brainstorm`, `cc-review`,
`magnaflow`). What this project does differently goes here, under a
heading named after what it changes: a README section (`## Branches`),
a file (`## cmd-go`, `## docs/CLAUDE.md`) or a skill (`## cc-review`).
Where this file and a kit file disagree, this file wins. No update
touches it.

State the rule, not the diff: "Every cmd gets its own branch
`feat/NNNN-short-name`" rather than "change the default in Branches".
Rules every session needs, whatever it works on, go in the root
`CLAUDE.md` instead, outside the kit's markers.

A project that needs a kit skill of its own, not the kit's with a few
rules, lists it under `## Own variants` as `- <skill>: own variant`;
the update then leaves that installed skill alone and stops bringing
it the kit's improvements.

Nothing yet.

## Own variants

None.
