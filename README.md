<div align="center">
  <img src="https://raw.githubusercontent.com/gaeco-ekkodale/.github/main/assets/gaeco_logo_horizontal_color.png" width="200" alt="gaeco logo">

  # app-iot-mqtt

  <em>Sensor data via MQTT Sparkplug B, linked to sensors, spaces, storeys and buildings of the gaeco graph.</em>

  [![License](https://img.shields.io/badge/license-fair--code-blue.svg)](LICENSE.md)
  [![Version](https://img.shields.io/github/v/release/gaeco-ekkodale/app-iot-mqtt)](../../releases)

  [gaeco-ekkodale Organization](https://github.com/gaeco-ekkodale) · [All Repos](https://github.com/orgs/gaeco-ekkodale/repositories)
</div>

---

gaeco (Graphs for Architecture, Engineering, Construction, Operations) is an event-driven microservice platform for BIM data management. It translates external building-industry standards (IFC, IBPDI, Brick Schema, ASHRAE 223 and others) into a shared, versioned classification and relationship model (Guideline + Ontology) and exposes consistent, graph-based building data (Instance) across use cases and departments — without forcing every consumer onto one rigid schema. Built for organizations managing building/portfolio data across disconnected departmental systems (construction, facilities management, leasing, accounting) that need automatic, reliable data propagation instead of manual, error-prone hand-offs.

> This project is licensed under the [Source Available](LICENSE.md). Source code is viewable and usable; commercial use is restricted.

# IoT-MQTT

IoT-MQTT receives sensor data as a **Sparkplug B host application** (Eclipse Sparkplug 3.0, ISO/IEC
20237:2023). For each Sparkplug metric it writes a data point node `mont:IotDataPoint` into the gaeco
graph, linked with `mont:isAbout` to a sensor, space, storey or building, keeps the last value
(throttled) in the graph and the full history in its own database. A data point is written only into a
use case assigned to the app, and only with the properties that use case may write. The viewer
**Messwerte** shows values and history at the selected sensor, space, storey or building, for every
data point linked there with `mont:isAbout`, whichever source made the link. An MQTT broker and a
Sparkplug simulator come with the package, so it runs without hardware.

## Run it

IoT-MQTT is an app of the gaeco platform: the AppOrchestrator installs it as a package, and it needs the
platform running. Start with the [gaeco quick start](https://github.com/gaeco-ekkodale/gaeco). After the
install an admin assigns use cases to the app (Platform Config) and gives them Write on
`mont#IotDataPoint` and Read on the classes a data point may be about (Access rights). For real
gateways point `IOTMQTT_MQTT_HOST` at the site broker ([_docker/README.md](_docker/README.md)).

## Develop locally

With the gaeco platform running locally (PlatformConfig Server in local mode), from the repository root:

| Command | Effect |
|---|---|
| `start.bat 1 [channel]` | starts the app from images without a build, uploads the models |
| `start.bat 2` | builds the images from the local source, starts the app, uploads the models |
| `start.bat 3` | builds the images only |
| `start.bat nobuild` | mode 1 with the tags in `_docker/.env` |
| `start.bat models` | only uploads the models (`_docker/gaeco/`) |
| `start.bat demo` | demo data: rights of the group Admin and ten sensors in the demo building, whose data points the simulator sends |

`start.bat demo` takes the stack's values from the `.env` of the gaeco repository and the helper
`gaeco_demo` from its `demodata/lib`: set `GAECO_EXT_DIR` to the gaeco repository (default `../gaeco`,
then `../gaeco-ext`).

The channel picks the images of mode 1: `1` latest-dev, `2` latest-test, `3` latest, `4` the tags in
`_docker/.env`. Missing arguments are asked for; modes 1 and 2 offer a clean start that deletes the
app's data. A missing `_docker/.env` is created from `.env.example`, which sets
`IMAGE_BASE_PATH=local` (images built by mode 2); channels 1–3 need a registry there. Before the first build copy
`_docker/nuget.config.example` to `_docker/nuget.config` and paste a GitHub token with `read:packages` (the
`Gaeco.*` packages come from GitHub Packages).

The app is `_docker/docker-compose.yml` plus `_docker/docker-compose.override.yml` (local ports, build
from source, the simulator with the image's scenario `demo-clinic.json`):

| Service | Local address |
|---|---|
| `iot-mqtt-server` | http://localhost:5684 (Swagger `/swagger` in Development) |
| `iot-mqtt-client` (App) | http://localhost:3184 |
| `iot-mqtt-viewer` (Viewer) | – |
| `iot-mqtt-postgres` | localhost:5494 |
| `iot-mqtt-mosquitto` | localhost:1883, anonymous, local only |
| `iot-mqtt-simulator` | – |

Tests: `dotnet test Gaeco.IotMqtt.sln`; `cd Client && npm test -- --run`. Server, simulator or client
alone, configuration and tools: [docs/developer/05-development.md](docs/developer/05-development.md).

## Documentation

| | |
|---|---|
| [docs/user/](docs/user/README.md) | Finding values, assigning data points, the viewer |
| [docs/developer/](docs/developer/README.md) | Architecture, Sparkplug host, mapping, reading and writing the graph, REST API, configuration, development |
| [ontology/README.md](ontology/README.md) | The data point class and its properties, the generators |
| [_docker/README.md](_docker/README.md) | The package, as the App Registry shows it |

How to write a gaeco app: [modules guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules).

`Server/Sparkplug/Protos/sparkplug_b.proto` is from Eclipse Tahu under EPL-2.0, unchanged except for
`option csharp_namespace`.
