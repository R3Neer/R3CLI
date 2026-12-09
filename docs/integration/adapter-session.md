---
type: concept
---

# Shell adapter session protocol v1

An adapter uses one duplex connection for one C# presentation session. The [version 1 session schema](../schemas/adapter-session-v1.schema.json) defines the session implemented by the checked-in PowerShell and Nushell facades. Python uses the [[docs/integration/adapters/python/session-v2|v2 session protocol]].

## Responsibilities

| Owner | Responsibility |
|---|---|
| Adapter client | Open the connection, correlate responses and expose local view handles |
| C# session host | Validate requests, route them to the owning session and release resources on close or disconnect |
| Output session | Own mounted views, repaint permissions, subscriptions and scheduled refreshes |
| Nushell plugin | Keep the C# connection alive across separate shell command invocations |

## Rules

### Framing and lifecycle

One UTF-8 JSON object without a byte order mark occupies each line. Send LF as the separator and accept CRLF. On the local child-process transport, stdin carries requests and stdout carries responses. Human output uses inherited stderr. Automatic frames do not create protocol responses. The one-shot command result has its own [[docs/integration/structured-results|structured result]] contract.

The client sends Open first with protocol version 1 and requests stderr as the human output channel. This opens a session on the existing connection. Keep one request outstanding per connection. Request IDs are positive integers unique on that connection. Each valid request receives one response with the same ID. Successful responses identify the operation. An error carries a stable code, human message and an optional JSON Pointer to the associated request field. If a protocol error prevents recovery of the request ID, its error ID is null and the connection closes. A regular operation error leaves the session open.

| Operation | Request fields after the common envelope | Successful response |
|---|---|---|
| `open` | `output` set to `stderr` | Acknowledges the opened session |
| `show` | Ordered `inputs` | Returns a new opaque root handle |
| `update` | `handle` and ordered `inputs` | Returns the same handle |
| `close` | `handle` | Acknowledges freezing the group |
| `remove` | `handle` | Acknowledges removing the group |
| `close-session` | Common envelope | Acknowledges release of session resources and ends the connection |

Inputs follow [[docs/integration/component-input|Component input]], including the construction and description modes. Empty Show creates a zero-height handle. Empty Update clears an active group. The originating connection defines the handle's lifetime. Apply the public [[docs/presentation/output/sessions-and-handles|view actions]] to it, including repeated known Close or Remove and failure when updating a closed handle. Validate a mutation before writing. A successful response acknowledges the session operation.

Close-session releases the session, its view handles, bound-content subscriptions and automatic refreshes. The host writes the final response and stops processing messages on that connection. End of input or a broken connection releases the same resources. Handles from a disconnected session stay invalid even after the client opens a replacement.

### Nushell's implicit session

The Nushell facade uses a module for component construction and a plugin to own the C# connection. The first `r3cli show` opens the default session and sends Open before Show. Further Show calls use that connection, and handle operations route to the connection from which their handles originated. The plugin maps Nushell values to the protocol and serializes calls on the connection. In stdio mode, inherit stderr through to the backend and reserve each stdout for its own protocol.

Nushell's plugin collector does not keep a plugin alive just because a handle is stored in a variable. The plugin disables idle collection for itself while its session is open and re-enables it when the session closes. This policy lives in the plugin. The default session lasts until Nushell or the plugin shuts down. Send Close-session on orderly shutdown, and use end-of-input cleanup if the host stops unexpectedly. Close on a view freezes that view while leaving the session available. There is no idle timeout that invalidates a stored handle.

The connection can outlive an editable region. In an interactive shell the prompt or other output can interrupt cursor ownership between calls. In that case the same logical handle can receive updates through stable output. See [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]].

### Version 1 coverage

The protocol exposes the root handle returned by Show. Construction input supports Warning and Table. Versioned presentation exports can be replayed through the description mode. Mapping nested views to public remote handles, additional construction shapes and in-flight cancellation are follow-on work. End-to-end verification covers the host and adapter lifetimes as well as schema validation.

## Example

The following exchange alternates one request and its response.

```jsonl
{"version":1,"id":1,"op":"open","output":"stderr"}
{"version":1,"id":1,"ok":true,"op":"open"}
{"version":1,"id":2,"op":"show","inputs":[{"mode":"construct","component":{"kind":"warning","body":{"kind":"text","text":"Checking files"}}}]}
{"version":1,"id":2,"ok":true,"op":"show","handle":"v1"}
{"version":1,"id":3,"op":"update","handle":"v1","inputs":[{"mode":"description","document":{"version":1,"component":{"kind":"success","body":{"kind":"text","text":"12 files checked"}}}}]}
{"version":1,"id":3,"ok":true,"op":"update","handle":"v1"}
{"version":1,"id":4,"op":"close","handle":"v1"}
{"version":1,"id":4,"ok":true,"op":"close"}
{"version":1,"id":5,"op":"update","handle":"v1","inputs":[]}
{"version":1,"id":5,"ok":false,"error":{"code":"View.Closed","message":"The view is closed.","path":"/handle"}}
{"version":1,"id":6,"op":"remove","handle":"v1"}
{"version":1,"id":6,"ok":true,"op":"remove"}
{"version":1,"id":7,"op":"close-session"}
{"version":1,"id":7,"ok":true,"op":"close-session"}
```

The Update replaces the warning with a success message. Close freezes that view. The next Update receives a correlated error, after which the same client can close the session normally.

The illustrated Nushell calls let the plugin start and stop the session automatically.

```nu
let view = (r3cli warning "Checking files" | r3cli show)
r3cli success "12 files checked" | r3cli update $view
r3cli close $view
```

## References

- [Nushell plugin protocol](https://www.nushell.sh/contributor-book/plugin_protocol_reference.html)
- [Nushell plugin lifetime](https://www.nushell.sh/contributor-book/plugins.html#plugin-garbage-collection)
