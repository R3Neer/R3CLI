---
type: concept
---

# Python session v2 examples

These exchanges follow [[docs/integration/adapters/python/session-v2|the v2 session contract]] and its [JSON Schema](../../../schemas/adapter-session-v2.schema.json).

## Responsibilities

Illustrate authentication, placement, task completion and error handling with request and reply frames.

## Rules

Each exchange starts a separate connection. The file path and bootstrap token are example values for the host shown. Requests and replies are validated against the v2 schema.

## Example

### Bootstrap and authentication

Python writes the first line to the child's bootstrap stdin. C# writes the second line to the socket before Python sends the first request. The token shown is illustrative. A real startup uses a fresh random token.

```jsonl
{"version":2,"port":51324,"token":"0000000000000000000000000000000000000000000000000000000000000000"}
{"version":2,"op":"hello","token":"0000000000000000000000000000000000000000000000000000000000000000"}
```

### Interactive stdout with stages and bindings

After authentication, messages alternate between Python and C#. The stage and status View have separate handles. One state assignment updates two binding occurrences in a batch. Updating the status View detaches its old bindings; removing it then invalidates its handle.

```jsonl
{"version":2,"id":1,"op":"open","output":{"kind":"stdout"}}
{"version":2,"id":1,"ok":true,"op":"open"}
{"version":2,"id":2,"op":"show","rootKind":"view","inputs":[{"mode":"description","document":{"version":1,"component":{"kind":"stages-display","title":"Delivery","stages":[{"kind":"view","children":[{"kind":"activity-display","title":"Verify files","state":"running"}]}]}}},{"mode":"description","document":{"version":1,"component":{"kind":"view","children":[{"kind":"text","text":"2 files remaining"},{"kind":"subtext","text":"Working"}]}}}],"mounts":[{"key":"verify","path":[0,"stages",0]},{"key":"status","path":[1]}],"bindings":[{"key":"remaining","path":[1,"children",0],"kind":"text"},{"key":"caption","path":[1,"children",1],"kind":"subtext"}]}
{"version":2,"id":2,"ok":true,"op":"show","handle":"h1","changes":{"mounted":[{"key":"verify","handle":"h2","kind":"task"},{"key":"status","handle":"h3","kind":"view"}],"attached":[{"key":"remaining","binding":"b1"},{"key":"caption","binding":"b2"}],"closed":[],"removed":[],"detached":[]}}
{"version":2,"id":3,"op":"bind-update","updates":[{"binding":"b1","input":{"mode":"description","document":{"version":1,"component":{"kind":"text","text":"0 files remaining"}}}},{"binding":"b2","input":{"mode":"description","document":{"version":1,"component":{"kind":"subtext","text":"Complete"}}}}]}
{"version":2,"id":3,"ok":true,"op":"bind-update","changes":{"mounted":[],"attached":[],"closed":[],"removed":[],"detached":[]}}
{"version":2,"id":4,"op":"finish-task","handle":"h2","outcome":"succeeded"}
{"version":2,"id":4,"ok":true,"op":"finish-task","changes":{"mounted":[],"attached":[],"closed":["h2"],"removed":[],"detached":[]}}
{"version":2,"id":5,"op":"update","handle":"h3","inputs":[{"mode":"description","document":{"version":1,"component":{"kind":"text","text":"See the delivery report."}}}]}
{"version":2,"id":5,"ok":true,"op":"update","handle":"h3","changes":{"mounted":[],"attached":[],"closed":[],"removed":[],"detached":["b1","b2"]}}
{"version":2,"id":6,"op":"remove","handle":"h3"}
{"version":2,"id":6,"ok":true,"op":"remove","changes":{"mounted":[],"attached":[],"closed":[],"removed":["h3"],"detached":[]}}
{"version":2,"id":7,"op":"close","handle":"h1"}
{"version":2,"id":7,"ok":true,"op":"close","changes":{"mounted":[],"attached":[],"closed":["h1"],"removed":[],"detached":[]}}
{"version":2,"id":8,"op":"close-session"}
{"version":2,"id":8,"ok":true,"op":"close-session"}
```

### Failed task with partial progress

The task reports two checked files out of five. Its failed completion sets the final count to three, shows a diagnostic and closes the handle. A later update receives a recoverable error with its request ID.

```jsonl
{"version":2,"id":1,"op":"open","output":{"kind":"stderr"},"config":{"terminalBackground":"#1e1e2e"}}
{"version":2,"id":1,"ok":true,"op":"open"}
{"version":2,"id":2,"op":"show","rootKind":"task","inputs":[{"mode":"description","document":{"version":1,"component":{"kind":"progress-display","title":"Verify files","state":"running","progress":{"completed":2,"total":5,"unit":"files"}}}}]}
{"version":2,"id":2,"ok":true,"op":"show","handle":"h1","changes":{"mounted":[],"attached":[],"closed":[],"removed":[],"detached":[]}}
{"version":2,"id":3,"op":"finish-task","handle":"h1","outcome":"failed","progress":{"completed":3,"total":5,"unit":"files"},"diagnostic":{"kind":"diagnostic","level":"error","code":"Delivery.Missing","message":"A file is missing."}}
{"version":2,"id":3,"ok":true,"op":"finish-task","changes":{"mounted":[],"attached":[],"closed":["h1"],"removed":[],"detached":[]}}
{"version":2,"id":4,"op":"update","handle":"h1","inputs":[]}
{"version":2,"id":4,"ok":false,"error":{"code":"View.Closed","message":"The view is closed.","fatal":false,"path":"/handle"}}
{"version":2,"id":5,"op":"close-session"}
{"version":2,"id":5,"ok":true,"op":"close-session"}
```

### File output

This is the opening exchange for a file capture. The path is absolute for the host shown. The bridge opens an exclusive new file and writes stable human output to it.

```jsonl
{"version":2,"id":1,"op":"open","output":{"kind":"file","path":"D:/Reports/verification.log"}}
{"version":2,"id":1,"ok":true,"op":"open"}
```

### Fatal framing error

The bridge cannot recover a request ID and closes the connection after this reply.

```jsonl
{"version":2,"id":null,"ok":false,"error":{"code":"Protocol.InvalidJson","message":"Expected one UTF-8 JSON object.","fatal":true}}
```
