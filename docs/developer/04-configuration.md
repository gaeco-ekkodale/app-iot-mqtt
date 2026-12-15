# Configuration

## Identity and labels

The label `app.client: app-iot-mqtt` on server, App and Viewer; the server also `app.client.kafka` and
`app.client.inbox`. The server reads `KEYCLOAK_CLIENT_ID` and `KEYCLOAK_CLIENT_SECRET`, logs in to Kafka
with SASL/OAUTHBEARER and accepts only user tokens with `app-iot-mqtt` in `aud` and its client role
`user`.

## Server environment

Set by `_docker/docker-compose.yml` (defaults from `appsettings.json`):

| Variable | Default | Note |
|---|---|---|
| `KEYCLOAK_CLIENT_ID`, `KEYCLOAK_CLIENT_SECRET` | – (required) | the client `app-iot-mqtt`: Kafka login and the audience of user tokens |
| `Kafka__Address`, `Kafka__TokenEndpoint` | `gaeco-broker:29092`, Keycloak in the network | from `KAFKA_ADDRESS`, `KEYCLOAK_URL` |
| `Mqtt__Host`, `__Port`, `__Username`, `__Password`, `__UseTls` | `iot-mqtt-mosquitto`, 1883, – | from `IOTMQTT_MQTT_HOST`, `_PORT`, `_USERNAME`, `_PASSWORD`; anonymous only for the package broker |
| `Mqtt__HostId` | `gaeco-iotmqtt` | from `IOTMQTT_HOST_ID`: the Sparkplug host id (STATE topic) |
| `Mqtt__MaxPayloadBytes` | `262144` | larger messages are dropped unread |
| `Mqtt__RequestRebirth` | `true` | NCMD rebirth on gaps and unknown aliases |
| `Throttle__IntervalSeconds` | `60` | at most one last value per data point and interval |
| `Throttle__Deadband` | `0` | the numeric change needed for a new last value |
| `Throttle__FlushPeriodSeconds` | `5` | how long values are collected into one batch |
| `History__RetentionDays` | `0` | values older than this are deleted once an hour; `0` keeps every value |
| `Keycloak__ServerUrl`, `Keycloak__Realm`, `Keycloak__Authority` | see `appsettings.json` | where the metadata is fetched from, and the issuer accepted |
| `Keycloak__RequireAuthentication` | `true` | `false` lets every endpoint run anonymously (local only) |
| `Database__Host`, `__Port`, `__Name`, `__User`, `__Password` | `iot-mqtt-postgres`, 5432, `iotmqtt` | |
| `Graph__*` | `Domain/Graph/GraphVocabulary.cs` | target classes and structure relations |

Fixed in code (derived from the client id): the inbox, the consumer groups `app-iot-mqtt.graph`,
`app-iot-mqtt.usecase` and `app-iot-mqtt.access`, the transactional id `app-iot-mqtt.writer`.

## Simulator

The simulator reads `MQTT_HOST` (default `localhost`; the image sets `iot-mqtt-mosquitto`), `MQTT_PORT`
and `SIMULATOR_SCENARIOS`: comma-separated scenario files; the image defaults to
`/app/scenarios/ekkodale-hq.json`, the local override to `local-hq.json`; set but empty switches the
simulator off.
