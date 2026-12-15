# Architecture

## Parts

| Part | Path | Tech | Compose service | Local port |
|---|---|---|---|---|
| Server | `Server/Api`, `Domain`, `Infrastructure` | .NET 10, FastEndpoints, EF Core (PostgreSQL), MQTTnet 5, `Gaeco.Graph.Contracts`, `Gaeco.Graph.Projection`, `Gaeco.UseCase.Projection`, `Gaeco.Access.Projection` | `iot-mqtt-server` | 5684 |
| Sparkplug codec | `Server/Sparkplug` | Google.Protobuf on `sparkplug_b.proto` (Eclipse Tahu); shared with the simulator | – | – |
| App (MFE) | `Client/` | React 19, Vite, `@module-federation/vite`, module `IotApp` | `iot-mqtt-client` | 3184 |
| Viewer (MFE) | `Client/` (same image) | module `IotViewer`, the viewer "Messwerte" | `iot-mqtt-viewer` | – |
| Database | – | PostgreSQL 18 | `iot-mqtt-postgres` | 5494 |
| MQTT broker | – | Eclipse Mosquitto 2.0, anonymous, internal network | `iot-mqtt-mosquitto` | 1883 (local only) |
| Simulator | `Server/Simulator` | .NET 10 console, Sparkplug edge nodes from scenario files | `iot-mqtt-simulator` | – |

Server projects: `Sparkplug` (codec, `SparkplugTopic`, `EdgeNodeSession`, `ISparkplugDecoder`), `Api`
(endpoints, `Mqtt/SparkplugHostService`, `Messaging/GraphWriter`, `DataPointService`, `GraphSync`,
`ViewService`, `ProgressHub`), `Domain` (entities, `Iot/IotVocabulary`, `Iot/DataPointGraph` planner and
throttle, `Graph/GraphVocabulary` targets), `Infrastructure` (`IotMqttDbContext` with the tables of the
projection packages, migrations, repositories), `Api.Tests` (xUnit).

## Data flow

```text
Sensor → gateway or simulator (Sparkplug edge node) → MQTT broker → IoT-MQTT host application
   → app database (data point, every value)                 → REST API → App and Viewer
   → ekkodale.gaeco.graph.inbox.app-iot-mqtt → event router → ekkodale.gaeco.graph.public.<useCaseId>.current
   ← graph projection (app database, tables graph_*) ←──────────┘
   ← access projection (rights of the user groups, Gaeco.Access.Projection)
```

## Client

A Module Federation remote `assets/remoteEntry.js` with two modules, each served by its own container:

- `IotApp` (`iot-mqtt-client`, menu entry "IoT-MQTT", route `IOTMQTT_MOUNT_ROUTE`, default `/iotmqtt`).
  Views by `?view=`: Messwerte (start), `datapoints`, `assign`, `devices`, `status`. A node the host
  selects (also `?node=<id>`) is shown in Messwerte; picking a data point selects it in the host, so the
  viewer bar follows.
- `IotViewer` (`iot-mqtt-viewer`, title "Messwerte") for `IfcSensor*`, `IfcSpace`, `IfcBuildingStorey`,
  `IfcBuilding`, `ibpdi:Building` and `mont#IotDataPoint`; its indicator counts the incoming
  `mont:isAbout`.

Measured quantities are shown in plain German (`metricLabel`), unknown names as sent. Values refresh
every 15 to 30 s. Colours come from the host (`--app-color-*`).

## Platform behaviour the app relies on

| Behaviour | How IoT-MQTT handles it |
|---|---|
| The event router checks rights, not values or relations against the ontology | the app checks the target and its class itself |
| The event router refuses a change with a property the use case may not write | only writable properties are sent, the rest when the rights arrive |
| Relations are checked by an exact lookup of the classes, widened only along `rdfs:subClassOf` | the range of `mont:isAbout` lists every target class explicitly |
| Datatype properties with `rdfs:range` become relations | the TTL declares them without range |
| A node without a `/Name` property is named after its neighbour | `…/mont/IotDataPoint/Name` = device / metric |
| `mont:isAbout` is shared with other apps and with links made by hand | the viewer follows every incoming `isAbout` to a data point of the app |
| A birth can arrive before the graph shows its target | linked once the projection has caught up |
