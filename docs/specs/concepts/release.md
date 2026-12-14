# Technical

A release is a project's own chain of environments (test, the next
version, production, the previous version) and the steps that move a
build along it. It is an optional extension: a project without a
`release:` section in `.magnaflow/config.yml` behaves exactly as before.
MagnaFlow only shows the chain and starts the steps. The steps are the
project's own [actions](actions.md), and their scripts are the only
guard: they refuse what cannot be done, such as going live with the
commit production already runs. Only the cockpit reads the section
([dashboard](../cockpit/index.md#release)); mf-worker, mf-watch and
mf-run ignore it.

## The section

```yaml
release:
  environments:                 # drawn in this order, left to right
    - name: test
      label: Test
      url: http://127.0.0.1:7310                      # probed: <url>/health
      link: http://host.tailnet.ts.net:7310/app/      # optional: what the label opens
    - name: prod-next
      label: Next version
      url: http://127.0.0.1:7313
    - name: prod
      label: Production
      url: http://127.0.0.1:7311
    - name: last-prod
      label: Previous version
      url: http://127.0.0.1:7312
  steps:
    - action: prepare            # an action in .magnaflow/actions.yml
      label: Prepare
      from: test
      to: prod-next
      confirm: "Test becomes the next version. Continue?"   # optional
    - action: go-live
      label: Go live
      from: prod-next
      to: prod
    - action: rollback
      label: Roll back
      from: last-prod
      to: prod
```

- An environment has `name` (`[a-z0-9][a-z0-9-]*`, unique), `label`
  and `url` (absolute `http` or `https`, the base the cockpit probes;
  for a server on the cockpit's own machine write `127.0.0.1`, not
  `localhost`: on Windows a probe of `localhost` tries `::1` first and
  can run out of its 2 s against a server that listens on IPv4 only),
  and an optional `link` (absolute `http` or `https`). Without `link`
  the label opens `url`. They are two fields because the probe goes to
  the machine itself and the link is what a browser elsewhere opens.
- A step has `action`, `label`, `from` and `to`, and an optional
  `confirm`. `action` names a valid action in `actions.yml`. `from` and
  `to` name two different environments that are neighbours in the
  order, in either direction: a step sits on the arrow between them.
  What else the script moves (the old production becoming the previous
  version) is not drawn.
- Every step asks before it starts. Without `confirm` the question is
  `<label>: <from label> → <to label>?`.
- A step's action needs no `tree: none`. Without it a request waits for
  the next poll like any action; with it, it starts within about 1 s
  ([beside a worker run](actions.md#when-an-action-runs)).
- Validation is per item, as for actions. An environment or step that
  breaks a rule above keeps its place and shows its error; the others
  work. A step whose `from` or `to` is invalid is shown with its error
  and no button. A `release:` that is not a mapping, or whose
  `environments` or `steps` is not a list, is an error for the whole
  section.
- Both lists may be empty or missing; an empty chain shows nothing to
  do.

## Health

Each environment answers `GET <url>/health` with a JSON object. The
cockpit reads one field, `commit` (a string; the card shows its first
7 characters). Anything else in the object (an `environment` name, a
`schemaVersion`) is passed through untouched for clients that want it.

- The cockpit's server probes every environment of the project at
  once, on every request, each with a 2 s limit. It keeps nothing
  between requests.
- **Reachable**: the answer is 200 or 503 and its body is a JSON object
  of at most 4 KB. A 503 is reachable (the process runs, a dependency
  such as the database does not) and is shown as such.
- Anything else is unreachable, with a short reason: `timeout`,
  `refused` (no connection), `HTTP <code>`, `no JSON`.
- The cockpit does not check that the answer comes from the
  environment it asked: it shows what it got.

## The endpoint {#endpoint}

`GET /api/projects/{name}/release`, for the dashboard and for a
project's own app (no auth of its own; the perimeter is the network,
as for every cockpit endpoint).

```json
{
  "configured": true,
  "error": null,
  "watcher": true,
  "busy": false,
  "environments": [
    { "name": "test", "label": "Test",
      "url": "http://127.0.0.1:7310", "link": "http://host.tailnet.ts.net:7310/app/",
      "error": null,
      "health": { "reachable": true, "status": 200, "reason": null,
                  "body": { "environment": "test", "commit": "3f2a9c1e…", "schemaVersion": "…" } } }
  ],
  "steps": [
    { "action": "prepare", "label": "Prepare", "from": "test", "to": "prod-next",
      "confirm": "Test becomes the next version. Continue?", "error": null,
      "pending": false,
      "last": { "runAt": "2026-12-14T10:02:11+01:00", "trigger": "manual",
                "result": "ok", "durationSeconds": 42 },
      "lastLine": "[12s] migrated" }
  ]
}
```

- Unknown project: 404. No `release:` section: 200 with
  `{ "configured": false }`. A section-level error: 200 with `error`
  and empty lists.
- `link` is always filled (`url` when not written). `confirm` is always
  filled (the default question when not written).
- `health` is null for an invalid environment, which is not probed.
  `status` is null when there was no HTTP answer; `body` is null when
  unreachable.
- `pending`, `last` and `watcher` mean what they mean for the
  [actions endpoint](../cockpit/project.md#actions): `pending` is true
  while `.magnaflow/actions/<action>.request` exists, which mf-watch
  deletes only when the run has ended, so it covers waiting and
  running. `last` is the action's `last.yml`, null when it never ran.
  `watcher` is the same check that disables Run.
- `busy` is true while any valid step is `pending`.
- `lastLine` is the last non-empty line of the newest run block in
  `.magnaflow/actions/<action>.log` that does not start with `===`.
  It is null when the step is `pending` and the newest block already
  has its result line (the new run has not written its header yet), and
  when there is no such line.
- Starting a step is the existing
  `POST /api/projects/{name}/actions/{action}/run`. There is no release
  write endpoint.

Code: tools/mf-cockpit/src/MagnaFlow.MfCockpit/Api/ReleaseEndpoints.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/ReleaseConfigReader.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Release/HealthProbe.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Release/ReleaseLastLine.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/pages/index.js
