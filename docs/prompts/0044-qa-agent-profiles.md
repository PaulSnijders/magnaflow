
## Question (round 1)

Are settings enough for the read-only profiles, so that I implement
  them as planned above? My recommendation: **yes for a `read` profile,
  no for the builder.**
  - A `read` profile without `commands` (the chat, a reviewer that only
    answers) is a real boundary from flags alone: no tool that writes or
    runs anything exists in the session, and every read outside the
    project root is refused by the harness, symlinks included.
  - A `read` profile with `commands` (the gate agents) enforces the
    command name, and only under `dontAsk`, never in the chat. It does
    not limit what `magnaboard` does with its arguments:
    `magnaboard attach ../other-project/file` runs. If that is
    acceptable until the OS user per project exists, I keep `commands`
    in this cmd with that caveat written into agent-profiles.md. If it
    is not, say so and I leave `commands` out, as the command allows.
  - The builder gets no read boundary from settings (section 3). It
    stays on `agent.args`, and the rst proposes the OS user per project
    as the next cmd.
  - Answer with: (A) go ahead as recommended, `commands` included;
    (B) go ahead without `commands`; or (C) settings are not enough,
    stop here and do the OS user first.

**Answer**: (A) Go ahead as recommended, `commands` included. The argument caveat (`magnaboard attach <path outside the project>`) is acceptable until the OS user per project exists; write it into agent-profiles.md. The OS user per project is for later, as its own cmd.
