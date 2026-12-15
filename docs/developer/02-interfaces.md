# Interfaces

## Kafka

| Kafka | Value |
|---|---|
| Inbox | `ekkodale.gaeco.graph.inbox.app-iot-mqtt` |
| Consumer groups | `app-iot-mqtt.graph`, `app-iot-mqtt.usecase`, `app-iot-mqtt.access` |
| Transactional id | `app-iot-mqtt.writer` |

MQTT (Sparkplug B): [Sparkplug B host application](06-sparkplug-host.md).

## Reading the graph

- **Use cases**: those an admin assigned to the app in Platform Config; the client `app-iot-mqtt` may
  read only their state topics. `Gaeco.Graph.Projection` reads them
  (`IGraphProjectionProgress.Current.UseCases`, complete once `Listed`), `AssignedUseCases` passes them
  on, `Gaeco.UseCase.Projection` gives their names. A use case whose topic the client no longer sees is
  hidden: its `graph_*` rows stay until it is assigned again or deleted, and the app shows, searches,
  counts and writes nothing of it.
- `ProjectionRepository` reads the active nodes and the relations with both ends active, of the
  assigned use cases; a node seen by several use cases counts once. The target search runs in SQL over
  the values, optionally in one use case.
- **Rights**: `Gaeco.Access.Projection` (tables in the app database) holds the rights of every user
  group per use case. The server uses them for what a use case may write (below) and for what a user may
  assign.
- **Viewer**: the data points at a node are those the app linked there and those any other source
  linked there with `mont:isAbout` (e.g. by hand in the Instance service), found through the incoming
  `isAbout` edges of the graph projection; a space also shows those of its sensors, a building those of
  everything below it. A point linked by another source has no target of the app's own: the app shows
  that source and offers no unlink.

## Writing the graph

All writes go into the inbox `ekkodale.gaeco.graph.inbox.app-iot-mqtt` (CloudEvents headers) as
change batches (`Mode: Changes`), one Kafka transaction each (`GraphWriter`).

- **Only with a use case**: a data point is written into one use case (`DataPoint.UseCaseId`), set
  automatically when only one fits (the only assigned use case that sees the gateway's target, else the
  only one assigned), otherwise chosen by the user under "Zuordnung". A data point without a use case,
  or whose use case is no longer assigned, is not written; the app shows it as its own Sparkplug record
  and `GET /api/status` counts it (`withoutUseCase`). A use case once set is not replaced
  automatically; moved to another use case, the node is stated there in full with its link.
- **Only with write rights**: the event router refuses a whole change when the use case may not write
  the classification or one of its properties. So the planner sends only the properties the use case may
  write (over all its user groups, from the access projection); the others stay pending. Without Write on
  `mont:IotDataPoint` nothing is sent, and the `isAbout` edge waits for the node. When the rights on
  `mont:IotDataPoint` change, every data point is planned again once the access projection has saved
  them.
- **Planner** (`DataPointGraph.Plan`): compares the wanted properties with what the graph has from the
  app (`SentProperties`) and the linked target. It sends only differences: `NodeUpserted` (changed
  values; `null` = empty), then `RelationDeleted` of an old link (withdraws the app's statement), then
  `RelationUpserted mont:isAbout`. Nothing differs: nothing is sent, so a repeated birth or a broker
  replay sends nothing. Only data point nodes and their own `isAbout` edges are written.
- **One batch per action and use case**: a birth, a death, an assignment (with the user's `sub` as
  `Actor`), a flush of last values. The assignment returns the batch id; `GET /api/batches/{batchId}`
  answers once the projection holds its `BatchApplied`. Rejected batches are shown in the Event Router.
- **Assignment by a user**: the target must be active in the use case, and one of the user's groups
  needs Write on every `mont:IotDataPoint` property there (`403` otherwise).
- **Last value** (`LastValuePolicy`): at most one write per data point and `Throttle__IntervalSeconds`,
  and only when the value moved more than `Throttle__Deadband` from the one in the graph (any change for
  text and booleans).
- **No polling** (`GraphSync`, `GraphSyncService`): stored values wake the sync, which collects for
  `Throttle__FlushPeriodSeconds` and writes the due last values; it wakes again only when the next value
  is due. Each time the graph projection is caught up it links data points whose target appeared,
  unlinks those whose target was archived (status `not assigned`) and records `confirmedAt` for the
  nodes the graph shows. After a start, a change of the assigned use cases, and a failed write every data
  point is planned again; a failed write is retried after 30 s, growing to 5 minutes.

## Progress

`/hubs/progress` (SignalR, anonymous) sends `ProgressChanged` with the streams `graph` and `useCases`
on connect and on change, at most every 500 ms.

## REST API

Base `/api`, JWT bearer of `app-iot-mqtt` with the role `user`.

| Method | Route | Purpose |
|---|---|---|
| GET | `/datapoints?status=&q=&limit=` | data points with value and status (`online`, `offline`, `not assigned`; `needs attention`: not assigned or without an assigned use case) |
| GET | `/datapoints/{id}` | one data point with its target and location chain |
| GET | `/datapoints/{id}/history?from=&to=&limit=` | values (default the last 24 h), oldest first |
| PUT | `/datapoints/{id}/target` | `{targetId, useCaseId}` assigns, `targetId: null` unassigns; answers `{dataPoint, batchId, useCaseId}`. `403` no group of the user may write data points in the use case, `404` unknown, `409` no use case chosen or not assigned to the app, `422` wrong class or not in the use case, `503` use cases not read yet or the graph not writable yet |
| GET | `/batches/{batchId}` | the applied batch with its counts; `404` while not applied |
| GET | `/nodes/{id}/datapoints` | viewer: the node, its ancestors and the data points about it and below it, linked by any source |
| GET | `/targets/search?q=&useCaseId=` | sensors, spaces, storeys and buildings for the assignment |
| GET | `/usecases` | the use cases assigned to the app with their names; `listed` false while they are still read |
| GET | `/devices` | Sparkplug devices with online state and counts |
| GET | `/status` | broker, sessions, counters, graph projection progress |

Outside `/api`: `/health` (anonymous, no details), `/hubs/progress`, `/swagger` in Development.
