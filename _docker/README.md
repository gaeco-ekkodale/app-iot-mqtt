# IoT-MQTT

Receives sensor data via MQTT Sparkplug B and links one data point per metric to sensors, spaces,
storeys and buildings of the gaeco graph (`mont:IotDataPoint` —`mont:isAbout`→ node). The last value
goes to the graph (throttled), the history stays in the app.

- **App** "IoT-MQTT" in the menu: values per place, every data point, assigning data points without a
  known place, devices, system status.
- **Viewer** "Messwerte" in the viewer bar: the values at the selected sensor, space, storey or
  building, for every data point linked there, whichever source made the link.
- **Model** under `gaeco/`: `mont-iot.ttl` and `mont-iot.guideline`, installed with the package.

| Service | Purpose |
|---|---|
| `iot-mqtt-server` | REST API at `iotmqtt.api.<DOMAIN>`, Sparkplug host application; reads the graph and the rights of its use cases, writes its inbox; client `app-iot-mqtt` |
| `iot-mqtt-client` | the App (module `IotApp`, route `IOTMQTT_MOUNT_ROUTE`, default `/iotmqtt`) |
| `iot-mqtt-viewer` | the Viewer (module `IotViewer`), same image |
| `iot-mqtt-postgres` | the app's database (data points, history, projections) |
| `iot-mqtt-mosquitto` | MQTT broker for the simulator: anonymous, internal network only |
| `iot-mqtt-simulator` | Sparkplug edge node simulator for demos: sends the scenario of its image to the package broker |

The shared variables (`DOMAIN`, Keycloak, Kafka) come from the environment; the client secret and the
database password are generated.

After the install an admin assigns use cases to the app (Platform Config) and gives them Write on
`mont#IotDataPoint` and Read on the classes a data point may be about: IfcSensor, IfcSpace,
IfcBuildingStorey, IfcBuilding, IBPDI Building (Access rights). A data point is written only into an
assigned use case and only with the properties that use case may write; the rest follows once it may.

For real gateways set `IOTMQTT_MQTT_HOST`, `IOTMQTT_MQTT_PORT`, `IOTMQTT_MQTT_USERNAME` and
`IOTMQTT_MQTT_PASSWORD` to the site broker. The simulator publishes only to the package broker, so its
values never reach a server that listens to a site broker. Never expose the anonymous package broker
outside a developer machine.

Documentation: https://github.com/gaeco-ekkodale/app-iot-mqtt/tree/main/docs
