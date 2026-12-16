// @ts-check
// JSDoc shapes of the API responses the converted pages read. Types only: nothing here runs.
// Fields are the ones the pages use, not the full server records.

/**
 * @typedef {object} LiveState  Cockpit.live()'s onState payload.
 * @property {boolean} connected
 * @property {boolean} polling
 * @property {string} label
 * @property {number | null} lastUpdated
 */

/**
 * @typedef {object} CommandRef
 * @property {string} id
 * @property {string} title
 * @property {string} status
 */

/**
 * @typedef {object} AttentionItem
 * @property {string} id
 * @property {string} title
 * @property {string} status
 * @property {string} reason
 */

/**
 * @typedef {object} ProjectSummary  GET /api/projects/{name}, and each row of GET /api/projects.
 * @property {string} name
 * @property {boolean} exists
 * @property {Record<string, number>} counts
 * @property {boolean} watcherAlive
 * @property {CommandRef | null} running
 * @property {CommandRef | null} latest
 * @property {string | null} indicator  the project's one status pill (index.md "Status"); null for an empty lane
 * @property {AttentionItem[]} attention
 */

/**
 * @typedef {object} Overview  GET /api/overview?project=
 * @property {boolean} chatEnabled
 * @property {string[]} projects
 * @property {ProjectSummary | null} project
 */

/**
 * @typedef {object} LaneCommand  GET /api/projects/{name}/commands, one row.
 * @property {string} id
 * @property {string} title
 * @property {string} status
 * @property {boolean} malformed
 * @property {boolean} isFollowUp
 * @property {string | null} summary
 * @property {number} attempts
 * @property {number | null} maxAttempts
 * @property {number | null} durationSeconds
 * @property {string | null} branch
 * @property {"live" | "interrupted" | "unclaimed" | null} [runState]  only for a `running` command
 */

/**
 * @typedef {object} GitCommit
 * @property {string} hash
 * @property {string} message
 * @property {string} author
 * @property {string} date
 */

/**
 * @typedef {object} GitInfo  GET /api/projects/{name}/git
 * @property {boolean} available
 * @property {string | null} branch
 * @property {boolean} dirty
 * @property {number | null} ahead
 * @property {number | null} behind
 * @property {GitCommit[]} commits
 * @property {string | null} defaultCommitMessage
 */

/**
 * @typedef {object} GitBranches  GET /api/projects/{name}/git/branches[?fetch=true]
 * @property {{name: string, remoteOnly: boolean}[]} branches
 * @property {string | null} current
 * @property {string | null} fetchError
 */

/**
 * @typedef {object} ProcessResult  A write that shelled out: git pull/sync/checkout, mf-run.
 * @property {boolean} success
 * @property {number} exitCode
 * @property {boolean} timedOut
 * @property {string} output
 * @property {string[]} [conflicts]
 * @property {ProcessResult | null} [push]
 */

/**
 * @typedef {object} CommitAllResult  POST /api/projects/{name}/git/commit-all
 * @property {boolean} committed
 * @property {ProcessResult | null} push
 */

/**
 * @typedef {object} RunService  One service of GET /api/projects/{name}/run.
 * @property {string} name
 * @property {boolean} running
 * @property {number | null} pid
 * @property {boolean | null} portListening
 * @property {string | null} url
 * @property {string | null} reason
 */

/**
 * @typedef {RunService & {
 *   state: string | null, sha: string | null, dirty: boolean, at: string | null,
 *   message: string | null, link: string | null
 * }} StableService  The stable instance's row.
 */

/**
 * @typedef {object} RunStatus  GET /api/projects/{name}/run
 * @property {boolean} configured
 * @property {RunService[]} services
 * @property {StableService | null} stable
 * @property {string | null} head
 * @property {string | null} error
 */

/**
 * @typedef {object} LogTail  GET .../run/{service}/log, .../actions/{name}/log; a command's evidence logs.
 * @property {boolean} exists
 * @property {string[]} lines
 * @property {boolean} [truncated]
 */

/**
 * @typedef {object} WatchStatus  GET /api/projects/{name}/watch?tail=100
 * @property {boolean} running
 * @property {LogTail} log
 */

/**
 * @typedef {object} ActionLast
 * @property {string | null} runAt
 * @property {string | null} trigger
 * @property {string | null} result
 * @property {number | null} durationSeconds
 * @property {string | null} refusedAt
 * @property {string | null} refused
 * @property {string | null} skippedAt
 * @property {string | null} skipped
 */

/**
 * @typedef {object} Action
 * @property {string} name
 * @property {string | null} description
 * @property {string} schedule
 * @property {boolean} pending
 * @property {ActionLast | null} last
 * @property {string | null} [error]  set for an invalid action: no Run, no log, no last run
 */

/**
 * @typedef {object} ActionsStatus  GET /api/projects/{name}/actions
 * @property {boolean} exists
 * @property {boolean} ignored
 * @property {string | null} error
 * @property {Action[]} actions
 */

/**
 * @typedef {object} ReleaseHealth  one environment's GET <url>/health (concepts/release.md#health)
 * @property {boolean} reachable
 * @property {number | null} status
 * @property {string | null} reason
 * @property {Record<string, any> | null} body
 */

/**
 * @typedef {object} ReleaseEnvironment
 * @property {string | null} name
 * @property {string | null} label
 * @property {string | null} url
 * @property {string | null} link
 * @property {string | null} error
 * @property {ReleaseHealth | null} health
 */

/**
 * @typedef {object} ReleaseStep
 * @property {string | null} action
 * @property {string | null} label
 * @property {string | null} from
 * @property {string | null} to
 * @property {string} confirm
 * @property {string | null} error
 * @property {boolean} pending
 * @property {{runAt: string | null, trigger: string | null, result: string | null, durationSeconds: number | null} | null} last
 * @property {string | null} lastLine
 */

/**
 * @typedef {object} ReleaseStatus  GET /api/projects/{name}/release (concepts/release.md#endpoint);
 * a project without `release:` answers only `{configured: false}`.
 * @property {boolean} configured
 * @property {string | null} [error]
 * @property {boolean} [watcher]
 * @property {boolean} [busy]
 * @property {ReleaseEnvironment[]} [environments]
 * @property {ReleaseStep[]} [steps]
 */

/**
 * @typedef {object} KitProject  One row of GET /api/kit.
 * @property {string} name
 * @property {string | null} version
 * @property {boolean} behind
 * @property {boolean} action  a valid `kit-update` action
 * @property {boolean} watcher  `.magnaflow/mf-watch.lock` exists
 * @property {boolean} pending
 * @property {{run_at: string, result: string | null} | null} last
 */

/**
 * @typedef {object} KitStatus  GET /api/kit (cockpit/index.md#kit)
 * @property {string | null} latest
 * @property {KitProject[]} projects
 */

/**
 * @typedef {object} KitUpdateResult  POST /api/kit/update
 * @property {string[]} requested
 * @property {{name: string, reason: string}[]} skipped
 */

/**
 * @typedef {object} NewProjectInfo  GET /api/new-project
 * @property {string | null} root
 * @property {string[]} templates
 * @property {boolean} specKit
 * @property {string} separator
 */

/**
 * @typedef {object} BrowseListing  GET /api/browse
 * @property {string} path
 * @property {string | null} parent
 * @property {string[]} roots
 * @property {{name: string, path: string, git: boolean}[]} dirs
 */

/**
 * @typedef {object} AddProjectResult  POST /api/projects (201), and the 422 error body.
 * @property {string} name
 * @property {string[]} [warnings]
 * @property {string} [path]
 * @property {string} [output]
 * @property {string} [error]
 */

/**
 * @typedef {object} LaneFile  One lane file of a command detail.
 * @property {boolean} exists
 * @property {string | null} content
 */

/**
 * @typedef {object} CommandDetail  GET /api/projects/{name}/commands/{id}
 * @property {string} id
 * @property {string} title
 * @property {string} status
 * @property {number} attempts
 * @property {number | null} maxAttempts
 * @property {string | null} branch
 * @property {string | null} base
 * @property {string | null} group
 * @property {string[]} specs
 * @property {string | null} created
 * @property {boolean} malformed
 * @property {string | null} error
 * @property {LaneFile} cmd  body only; the frontmatter is the fields above
 * @property {LaneFile} pln
 * @property {LaneFile} qa
 * @property {LaneFile} rst
 * @property {LogTail} claudeLog
 * @property {LogTail} buildLog
 * @property {LogTail} testLog
 * @property {string | null} sessionId
 * @property {string | null} summary
 * @property {RunLine | null} run  only while the command is `running`
 */

/**
 * @typedef {object} RunLine  The command page's run line (docs/specs/cockpit/command.md#run-line).
 * @property {"live" | "interrupted" | "unclaimed"} state
 * @property {number | null} pid
 * @property {string | null} phase  plan | agent | build | tests | finishing
 * @property {number} attempt
 * @property {number} maxAttempts
 * @property {string | null} phaseSince
 * @property {string | null} lastOutput  the latest write of the three logs
 * @property {string | null} lastStep  the agent's last tool call, worded as in the chat
 * @property {string} now  the server's clock at the time of the response
 */

/**
 * @typedef {object} RecoverResult  POST .../commands/{id}/recover
 * @property {number} exitCode
 * @property {string} output
 * @property {boolean} timedOut
 * @property {boolean} dirtyTree
 */

/**
 * @typedef {object} CreatedCommand  POST .../commands (a draft) and POST .../commands/{id}/follow-up.
 * @property {string} id
 * @property {string} path
 * @property {boolean} [resumeSet]  follow-up only
 * @property {string | null} [warning]  follow-up only
 */

/**
 * @typedef {object} SpecsEntry
 * @property {string} name
 * @property {boolean} isDirectory
 */

/**
 * @typedef {{type: "dir", entries: SpecsEntry[]} | {type: "file", content: string}} SpecsResult
 *   GET /api/projects/{name}/specs[/{path}]
 */

/**
 * @typedef {object} CockpitConfig  GET /api/config
 * @property {boolean} chatEnabled
 * @property {string} configPath
 * @property {string} runCommand
 * @property {string} chatCommand
 * @property {string} workerCommand
 */

/**
 * @typedef {object} ConfigSummary
 * @property {string[]} buildCommands
 * @property {string[]} testCommands
 * @property {number} maxAttempts
 * @property {string[]} runServices
 */

/**
 * @typedef {object} ProjectConfig  GET /api/projects/{name}/config
 * @property {string} content
 * @property {string} hash
 * @property {ConfigSummary} summary
 */

/**
 * @typedef {object} ConfigSaveResult  PUT /api/projects/{name}/config (409 on a stale baseHash)
 * @property {string} hash
 * @property {string[]} warnings
 */

/**
 * @typedef {object} Scratchpad  GET /api/projects/{name}/scratchpad
 * @property {string} content
 * @property {string} hash
 * @property {string | null} savedAt
 */

/**
 * @typedef {object} ScratchpadSaveResult  PUT /api/projects/{name}/scratchpad (409 on a stale baseHash)
 * @property {string} hash
 * @property {string} savedAt
 */

/**
 * @typedef {object} ScratchFile  GET /api/projects/{name}/files, one row.
 * @property {string} name
 * @property {number} size
 * @property {string} uploadedAt
 */

/**
 * @typedef {object} ChatFrame  One `data:` frame of POST /api/projects/{name}/chat and .../chat/command.
 * @property {"start" | "notice" | "line" | "text" | "step" | "done"} type
 * @property {string} [chatId]
 * @property {string} [text]  "line": one raw agent output line; "text": the reply so far; "step": the agent's current step; "notice": a one-line cockpit remark
 * @property {string | null} [finalText]  "done"
 * @property {boolean} [timedOut]  "done"
 * @property {string | null} [sessionId]  "done"
 * @property {number} [exitCode]  "done"
 * @property {number} [durationMs]  "done": the whole request, server-timed
 * @property {string | null} [commandId]  "done" of Make this a command: the draft it created
 * @property {string | null} [commandError]  "done" of Make this a command: one line, why nothing was created
 */

/**
 * @typedef {object} ChatListItem  GET /api/projects/{name}/chats, one row (newest first).
 * @property {string} id
 * @property {string} title
 * @property {string} updated  ISO 8601
 * @property {string | null} [client]  the label of the app that started the chat
 */

/**
 * @typedef {object} StoredChatMessage  One entry of a stored chat's `messages`.
 * @property {"user" | "agent" | "notice"} role
 * @property {string} [text]  user and notice
 * @property {string | null} [markdown]  agent: the reply, null when there was none
 * @property {boolean} [timedOut]  agent
 * @property {number} [durationMs]  agent
 */

/**
 * @typedef {object} StoredChat  GET /api/projects/{name}/chats/{chatId}.
 * @property {string} id
 * @property {string} title
 * @property {string | null} sessionId
 * @property {string} created
 * @property {string} updated
 * @property {StoredChatMessage[]} messages
 * @property {string[]} commands  ids of the commands Make this a command created, oldest first
 * @property {string | null} [profile]  the agent profile a caller chose on the first message
 * @property {string | null} [client]  the label of the app that started the chat
 */

export {};

/**
 * @typedef {object} ChangedFile  One file row of the changes page.
 * @property {string} path
 * @property {"modified" | "added" | "deleted" | "untracked" | "conflict"} status
 * @property {number | null} added
 * @property {number | null} deleted
 * @property {boolean} binary
 */

/**
 * @typedef {object} GitChanges  GET /api/projects/{name}/git/changes
 * @property {boolean} available
 * @property {string | null} branch
 * @property {number} total  all changed files; `files` holds at most 500
 * @property {number} added
 * @property {number} deleted
 * @property {ChangedFile[]} files
 * @property {string | null} defaultCommitMessage
 * @property {string | null} error
 */

/**
 * @typedef {object} GitCommitDetail  GET /api/projects/{name}/git/commits/{sha}
 * @property {string} hash
 * @property {string[]} parents
 * @property {string} author
 * @property {string} date
 * @property {string} subject
 * @property {string} body
 * @property {number} total
 * @property {number} added
 * @property {number} deleted
 * @property {ChangedFile[]} files
 */

/**
 * @typedef {object} DiffLine
 * @property {"meta" | "hunk" | "context" | "add" | "del" | "note"} kind
 * @property {number | null} old
 * @property {number | null} new
 * @property {string} text
 * @property {boolean} cr
 */

/**
 * @typedef {object} FileDiff  GET …/git/changes/diff and …/git/commits/{sha}/diff
 * @property {DiffLine[]} lines
 * @property {number} total
 * @property {boolean} truncated
 * @property {string | null} note
 * @property {string | null} error
 */
