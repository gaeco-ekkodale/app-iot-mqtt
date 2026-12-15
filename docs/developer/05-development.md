# Development

Starting the app next to the local platform with `start.bat`: [README](../../README.md#develop-locally).

## Server alone

```bash
docker run -d --name iotmqtt-dev-appdb -e POSTGRES_USER=iotmqtt -e POSTGRES_PASSWORD=iotmqtt -e POSTGRES_DB=iotmqtt -p 5494:5432 postgres:18
docker run -d --name iotmqtt-dev-mqtt -p 1883:1883 eclipse-mosquitto:2.0.23 mosquitto -c /mosquitto-no-auth.conf
cd Server/Api && dotnet run --launch-profile http                  # http://localhost:5684, Swagger /swagger
cd Server/Simulator && dotnet run -- scenarios/local-hq.json       # publishes to localhost:1883
dotnet test Gaeco.IotMqtt.sln                                      # from the repository root
```

`appsettings.Development.json` uses the client `app-iot-mqtt` with its local dev secret, Kafka on
`localhost:9092`, Keycloak on `localhost:9345`, MQTT on `localhost:1883` and the database on
`localhost:5494`. The client exists once the PluginHost (local mode) has seen a labelled container of
the app. Migrations run at startup; a new one:
`cd Server && dotnet tool restore && dotnet ef migrations add <Name> -p Infrastructure -s Api -o Migrations`.

The `Gaeco.*` packages come from the gaeco feed (`nuget.config`); the Docker build gets it as the
secret `_docker/nuget.config`.

## Client alone

```bash
cd Client
cp .env.example .env       # VITE_API_URL=http://localhost:5684
npm install
npm run dev                # standalone on http://localhost:3184
npm run build && npm run lint && npm test -- --run
```

With `VITE_KEYCLOAK_AUTHORITY` empty the standalone app runs without sign-in, against a server started
with `Keycloak__RequireAuthentication=false`.

## Simulator scenarios

A scenario is one edge node in a JSON file under `Server/Simulator/scenarios/`; a new scenario is a new
file, no code change. Values follow a daily curve with noise, meters rise monotonically, presence follows
office hours.

| File | Content |
|---|---|
| `ekkodale-hq.json` | the default of the image: 16 devices of an office building, climate (temperature °C, humidity %, CO₂ ppm) and presence; one device drops out every 15 min for 90 s (DDEATH/DBIRTH) |
| `local-hq.json` | the local default: the sensors of the demo seed (`testdata/local-sensors.json`), plus one device without `gaecoNodeId` (assigned in the app) and one with an unknown `gaecoNodeId` |

## Tests and tools

| Path | What |
|---|---|
| `Server/Api.Tests` | xUnit: codec (round trip of every scalar type, signed values, properties, host STATE), topics, session (sequence, alias, bdSeq), planner and rights, throttle, the services against in-memory repositories, the simulator scenarios |
| `Client` | `npm test -- --run`: formatting, search, error texts, rendering of the views |
| `_docker/demo/seed.py` | the demo seed of `start.bat demo`: rights of the group Admin in the demo use case, ten `IfcSensor` nodes in the demo building (ids as in `local-hq.json`), their data points in the demo use case |
| `tools/seed-iot.py` | `python -I tools/seed-iot.py [rights] [verify]`: Write on `mont:IotDataPoint` and Read on the target classes for the group Admin in the use cases of `GAECO_USE_CASES` |
| `tools/e2e_local.py` | end-to-end run with its own edge node against the local platform; it still reads the topic `ekkodale.gaeco.graph.public.changes`, which no longer exists, so its graph checks fail |
| `tools/MontIot/`, `tools/MontIotGuideline/` | generators of the ontology and the guideline: [../../ontology/README.md](../../ontology/README.md) |

## Troubleshooting

- **A data point does not reach the graph**: it has no use case (choose one under "Zuordnung"), its use
  case is no longer assigned, or the use case lacks Write on `mont:IotDataPoint`. `GET /api/status`
  counts data points without a use case (`withoutUseCase`); rejected batches are in the plugin
  **Event Router**.
- **Data points stay "not assigned"**: the gateway's `gaecoNodeId` is not in the graph of an assigned use
  case, or not a sensor, space, storey or building.
- **Never expose the anonymous package broker** outside a developer machine; for real gateways point
  `IOTMQTT_MQTT_HOST` and its credentials at the site broker.
