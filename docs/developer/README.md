# IoT-MQTT for developers

IoT-MQTT is a gaeco app: a .NET Sparkplug B host application with a React app and viewer. It turns
Sparkplug metrics into data point nodes `mont:IotDataPoint` of the gaeco graph, keeps every value in its
own database and comes with an MQTT broker and a simulator. The platform rules for apps (identity,
inbox, reading, rights, UI) are in the
[modules guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules).

## Pages

- [Architecture](01-architecture.md): parts, data flow, client, the platform behaviour the app relies on
- [Interfaces](02-interfaces.md): Kafka, reading and writing the graph, progress hub, REST API
- [Data model](03-data-model.md): mapping Sparkplug to the graph, valid targets, storage
- [Configuration](04-configuration.md): identity and labels, server and simulator environment
- [Development](05-development.md): server, simulator and client alone, scenarios, tests, tools, troubleshooting
- [Sparkplug B host application](06-sparkplug-host.md): sessions, rebirth, limits, the codec
