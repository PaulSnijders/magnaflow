---
title: "Cockpit: a spec kit card on the index page that runs kit-update in every project"
status: done
created: 2026-12-16
specs:
  - docs/specs/cockpit/index.md
decisions:
  - docs/decisions/0031-kit-skills-are-kit-owned.md
attempts: 1
---

## Context

Cmd 0058 gives every MagnaFlow project a manual action `kit-update`
that updates its spec kit unattended. This cmd adds one place to see
which projects run an old kit and to request that action in all of
them at once.

The spec is edited ahead and is the contract: `docs/specs/cockpit/index.md`,
section `## Spec kit {#kit}` (plus the intro line and the keyboard
order). Read it before you start; where this cmd and the spec differ,
the spec wins. This cmd does not depend on 0058 being executed: a
project without the action simply shows "no kit-update action".

## Task

1. **Request helper.** Extract the request write from
   `POST /api/projects/{name}/actions/{action}/run`
   (`tools/mf-cockpit/src/MagnaFlow.MfCockpit/Api/ActionsEndpoints.cs`):
   the known-name check, the watcher check, the pending check, writing
   `.magnaflow/actions/<name>.request` and the wake file. Return a small
   result (requested, or a refusal reason). The existing endpoint uses
   it and keeps its exact statuses and bodies.
2. **Versions.** A small static reader (e.g. `Config/KitVersion.cs`):
   - latest from `KIT.md` in `CockpitConfig`'s `NewProject.SpecKit`
     (first line `# spec-kit — version X`; null when unset, missing or
     unparsable);
   - installed from a project's `docs/specs/README.md`, the comment
     `spec-kit version: X` or `mf-spec kit version: X` in its first
     lines; null when absent;
   - comparison numeric per dot-separated part (`1.10 > 1.9`); either
     side null → not behind.
3. **Endpoints** in a new `Api/KitEndpoints.cs` (`MapKitApi`, mapped in
   `Program.cs` next to `MapReleaseApi()`): `GET /api/kit` and
   `POST /api/kit/update`, shapes, reasons and rules exactly as
   `index.md#kit`. The GET is file I/O only (no git, no mf-run); the
   last run comes from `.magnaflow/actions/kit-update.last.yml` the way
   the Actions card reads it. A project whose path is missing is left
   out of GET and is `path missing` in the POST's skipped list. The POST
   goes through the helper of step 1 per project and never answers 409
   as a whole.
4. **Card.** In the index page module (`assets/pages/`), a card below
   the projects card and above the release cards, per the spec: header
   with the latest version and **Update all**, one row per project,
   behind marked in the `ready` colour, the last run styled as on the
   project page, *queued* while pending. The confirm dialog lists what
   will be requested and what is skipped with the reason; after
   confirming, the card shows the POST answer until the next refetch.
   Refetch on SSE kinds `actions` and `projects`. Keyboard per the spec
   (shared `keynav.js`, dialog rules). Reuse the status/result styling
   and dialog pieces that `assets/ui.js` and the release card already
   have; no new CSS beyond what the card needs.
5. **Tests** (xUnit, cockpit tests):
   - `KitVersion`: both stamp forms, no stamp, `1.10` vs `1.9`, equal,
     unset or missing `KIT.md`.
   - `KitApiIntegrationTests.cs`, modelled on the actions API tests: GET
     with a project with stamp and action, one with only a stamp, one
     with neither (not listed); POST with a requestable project (request
     and wake file written), one without the action, one without a
     watcher, one already queued, and that one refusal does not stop the
     others.
   - The existing actions run endpoint tests stay green unchanged.
6. **Spec bookkeeping.** Add `KitEndpoints.cs` and `KitVersion.cs` to
   the `Code:` line of `index.md` if it has one, and whatever the
   implementation had to decide to `#kit`, in the same commit.

## Must not change

- The project page's Actions card and the per-project run endpoint:
  same statuses, bodies and behaviour.
- The cockpit never edits `actions.yml` and never runs an update
  itself; it only writes request files.
- No new dependency.

## Verify

- `node scripts/spec_lint.mjs` green; the cockpit solution builds and
  its tests are green.
- In the browser against a throwaway cockpit from source (see
  `cc-review`): the card at 1280 and 800 px wide, the confirm dialog by
  keyboard, a request landing as a file in a scratch project with a
  fake running watcher.
- By the human, after the self-update rolled out and 0058 is released:
  open the cockpit index, check the versions per project, press
  **Update all**, and watch the rows go from *queued* to a result.

## Not in scope

- A schedule or a version condition for `kit-update`.
- Running other actions in all projects: only `kit-update` has a reason
  to exist everywhere for now.
