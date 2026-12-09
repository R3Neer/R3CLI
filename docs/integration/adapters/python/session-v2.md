---
type: concept
---

# Python session protocol v2

This is the implementation specification for the Python presentation facade. The v2 bridge uses authenticated local transport for nested views, task completion and state bindings. Inherited stdout and stderr support interactive rendering on eligible terminals. File and redirected output use stable snapshots. PowerShell uses the same v2 transport for standard-channel output, mounted views and stages, task completion and batched bindings. The [[docs/integration/adapters/nushell/README|Nushell adapter]] uses this same transport for mounted views, task completion, batched bindings and standard-channel output. See the [v2 JSON Schema](../../../schemas/adapter-session-v2.schema.json) and [[docs/integration/adapters/python/session-v2-examples|validated exchanges]].

## Responsibilities

| Owner | Responsibility |
|---|---|
| Python facade | Launch the bridge, own Python objects and callbacks, and map client keys to remote handles and binding slots |
| Bridge connection | Authenticate the local channel, correlate requests and replies, and scope identifiers to one connection |
| C# output session | Mount components, apply atomic logical changes, choose terminal capabilities and render or repaint |
| Application | Own data and task outcomes and choose the human output destination |

## Example

```python
from r3_cli.presentation import ActivityDisplay, Session, StagesDisplay, State, Text, View

remaining = State(2)
status = View(Text.bind(remaining, lambda count: f"{count} files remaining"))
stages = StagesDisplay("Delivery", ActivityDisplay("Verify files"))

with Session(output="stdout") as session:
    root = session.show(stages, status)
    status.handle.update(Text.bind(remaining, lambda count: f"{count} files remaining"))
    remaining.value = 0
    stages.stage_at(0).succeed()
    root.close()
```

`View.handle` and `StagesDisplay.stage_at(index)` identify their reserved placements before mounting. Operations on them require a successful mount. A single TaskDisplay shown directly exposes a TaskHandle. A group or general view exposes a ViewHandle. Both handles provide `close()` and `remove()`. TaskHandle adds `update(task)`, `succeed(*, progress=None)`, `fail(diagnostic=None, *, progress=None)` and `cancel(*, progress=None)`.

`Text.bind`, `Subtext.bind`, `ColoredText.bind`, `ColoredText.bind_from_token`, `Field.bind` and `View.bind` mirror their corresponding C# factories. Their callbacks run in Python. `State.value` assignment is the change boundary. Mutating a referenced Python object without assignment causes no update. `to_json()` reads the current authored values when called and creates no subscription.

## Rules

### Transport and output

1. Python listens on an ephemeral port bound to IPv4 loopback `127.0.0.1` and launches one C# child. The child inherits the actual stdout and stderr handles. Python sends the selected port and a fresh 32-byte random token as one [bootstrap object](../../../schemas/adapter-session-v2.schema.json#/$defs/bootstrap) over the child's private stdin pipe, then closes that pipe. Paths, tokens and credentials stay out of process arguments.
2. C# connects to loopback and sends [hello](../../../schemas/adapter-session-v2.schema.json#/$defs/hello) as its first socket frame. Python authenticates the token before accepting frames or sending a request. Close unrelated connections and stop listening after the accepted connection. Startup has a single ten-second deadline. On failure, cancel the pending startup, close the listener and reap the child.
3. Python sends `open` as the first session request. Its output object chooses inherited `stderr`, inherited `stdout`, or a new file opened exclusively. Python defaults to stderr. `Session(output_file=path)` selects the file destination and is incompatible with `output="stdout"`. The optional config object supplies an absolute TOML path and/or a host-provided default terminal RGB. Omitted settings use defaults. Normalize platform paths before sending them. A failed open leaves the connection unopened and sends an error before any presentation is emitted.
4. C# evaluates the selected channel through the core output API. The same stdout selection uses repaint and colour on an eligible terminal and stable output when redirected. A file uses stable UTF-8 output. Both console channels carry application output only. Successful and failed protocol replies travel over the socket, including launch-time configuration errors after authentication. Structured command results retain their separate [[docs/integration/structured-results|result contract]].

Use one UTF-8 JSON object without BOM per line, separated by LF. Accept CRLF. Reject duplicate object properties. The line limit is 8 MiB of UTF-8 excluding the line ending. Python allows one request outstanding, including requests triggered by state assignments. Start IDs at 1 and increase strictly within the range defined by the schema. Each accepted request receives exactly one reply with its ID. Repaints and spinner ticks emit no protocol frames.

`close-session` releases views, bindings, timers and file ownership before acknowledging and closing the socket. EOF, an invalid handshake or fatal framing error ends the connection and releases the same resources. Python stops using all handles and bindings on disconnect and reaps the child. A transport failure after sending a request leaves its outcome unknown to the caller. The facade never retries that request automatically.

### Operations

| Request | Successful reply |
|---|---|
| `open` | Opens the configured output session |
| `show` | Returns a new root handle and committed changes |
| `update` | Returns the same target handle and committed changes |
| `finish-task` | Publishes the final task outcome, closes its view and returns committed changes |
| `bind-update` | Publishes a batch of binding values and returns committed changes |
| `close` | Freezes the view and returns committed changes |
| `remove` | Removes the view and returns committed changes |
| `close-session` | Acknowledges release of session resources |

### Component inputs and placement

`show` and `update` carry ordered `inputs` using [[docs/integration/component-input|Component input]]. An empty group is valid. `show.rootKind` selects `view` or `task`. A task root accepts exactly one ActivityDisplay or ProgressDisplay. Updating a task handle also requires exactly one of those displays. Updating a general view replaces its ordered content.

Optional `mounts` and `bindings` annotate nodes in description inputs. A path starts with the zero-based input index, then follows property names and zero-based array indices inside `document.component`. For example, `[0,"children",1]` addresses the second child in the first description. These annotations belong to the session request. Existing presentation exports, table column categories and structured results retain their own schemas.

A mount entry pairs a client key with a View path. A path to an explicit View creates a general handle. A path to a StagesDisplay stage View gets the typed handle of that existing stage. Python annotates all public explicit View handles and all stage handles once per mounted occurrence. A task root itself is addressed by the root handle in the reply. The bridge materializes annotated composition through the existing C# view tree. Replaying a description alone does not reserve a handle for every visual node.

A client key identifies a placement independently of its path. On Update, an existing key under the same enclosing mounted view retains the C# View and its current content, even if its sibling position changes. Retained subtrees are opaque to that request. Python may repeat their root key but supplies no annotations below it, and C# ignores the replayed contents of the retained View. Update an existing child's own handle to change its contents. Keys for dropped or removed View instances cannot be mounted again. Duplicate keys, conflicting paths and moves to another mounted parent fail before presentation.

### Committed changes

Every successful mutation returns a `changes` object. Arrays remain present when empty.

| Field | Contents |
|---|---|
| `mounted` | Newly mounted child Views as client key, remote handle and kind |
| `attached` | Newly attached binding occurrences as client key and remote binding ID |
| `closed` | Handle IDs newly frozen by this action, including affected descendants |
| `removed` | Handle IDs newly removed, including affected descendants |
| `detached` | Binding IDs that no longer receive values |

`show` returns the new root separately. `update` returns the original target handle separately. Retained descendants keep their previous IDs. Remote handles and binding IDs are opaque and are never reused on the connection. Binding keys identify occurrences, so reusing one binding expression in two places creates two entries.

Close freezes the current subtree and detaches its bindings. It is idempotent on a known already-closed or removed handle. Remove invalidates the target and descendants. Removing a known removed handle acknowledges with empty changes. A child of a closed group cannot be removed individually, but removing the closed group itself is allowed. Earlier text on an append-only destination stays visible. An update to a closed target, a removed target or an unknown ID fails with the matching View error. A handle from a different or disconnected session cannot be used. The C# output session remains responsible for safety when the terminal stops owning the editable region.

### Task completion

`finish-task` accepts `succeeded`, `failed` or `cancelled`. A failed outcome may carry a diagnostic component. If no diagnostic is supplied, the task retains its current diagnostic. The bridge uses the same C# completion operation as `TaskHandle` on the addressed view. It keeps the latest title and detail and changes the marker and closed state in the same logical operation. The optional `progress` object replaces the final counts, requires a known total, and can complete an activity as a determinate task. Omitting it retains the latest counts. A completed task therefore cannot continue updating its spinner. General View handles reject `finish-task` with `Task.Expected`. The bridge does not infer a result from progress counts, calling Close or removing a task.

### Binding updates

At mount time, Python evaluates the binding and includes its initial rendered node plus its annotation. The annotation states the required kind. `view-content` marks the visual content inside the reserved View returned by `View.bind`; it can compose existing presentation components. The containing View supplies the addressable identity. Content produced inside a binding is a snapshot and cannot introduce independent mount or subscription declarations. Declare independent Views or bindings in the surrounding composition when they need their own lifetimes.

The bridge attaches the remote binding to the nearest mounted view, or to the root when no nested view encloses it. A binding can update only its registered position and kind. A `bind-update` entry supplies a description input for one rendered value, including any associated table alignment metadata. The bridge validates the full batch before publishing any slot. Public callbacks and native Python state never cross the process boundary. C# reuses its bound presentation and refresh machinery, and paints the affected region once per accepted batch.

Python groups the bindings triggered by one assignment by session and sends one batch per affected connection. Assignment is synchronous with respect to the resulting acknowledgements. A single connection's batch is logically atomic. A state can be observed by several sessions; they commit independently. When a callback raises, its session receives no batch for that assignment. If one session fails to publish, its last accepted presentation stays in effect and the setter reports the failure. The assigned Python value remains available and another assignment can retry. Python serializes request publication and reconciles subscriptions before sending more work, so closing, removing or replacing a view cannot resurrect a binding. A render callback may build components but may not reenter session mutations; the facade reports that as a local error.

### Errors and validation

The [schema](../../../schemas/adapter-session-v2.schema.json#/$defs/error-response) defines error shape and codes. `path`, when present, is a JSON Pointer into the request. A recoverable operation error returns the request ID, sets `fatal` to false and commits no logical changes. Invalid framing, an unsupported version or an invalid request ID is fatal. Use a valid correlated ID if it can be recovered, otherwise use null. Stop processing after a fatal reply.

The schema validates message shape. The bridge also validates cross-message identity, path resolution, type compatibility, unique keys and binding IDs, owner state and atomic publication. In particular, standard JSON Schema `uniqueItems` cannot express uniqueness by just one property. An I/O failure during painting may already have written characters. The last committed logical state remains authoritative and the renderer can abandon repaint ownership if needed.

## Verification coverage

The adapter tests exercise retained nested views, invalid moves, typed tasks, bound text in a table, bound View content, callback failure, atomic batch validation, and cleanup on replacement, close and remove. They validate wire exchanges with the schema and test stdout with stderr redirected in a Windows pseudoconsole. Dropcheck’s terminal tests verify that the spinner is replaced and the progress metrics stay visible while the files are checked.
