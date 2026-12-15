# Data model

The data point class and its properties, and their generators: [../../ontology/README.md](../../ontology/README.md).

## Mapping

| Sparkplug | gaeco |
|---|---|
| a metric of a device (DBIRTH) or of the edge node (NBIRTH) | one `mont:IotDataPoint`, id = UUIDv5(`6c1d7a3e-9b2f-5e8d-a5c7-0f3e2d1b4a96`, `group/edge/device/metric`) |
| metric property `gaecoNodeId` | `mont:isAbout` → that node, when the graph shows it active and it is a valid target |
| metric property `engUnit` (or `unit`) | `mont#iotUnit` |
| DDATA / NDATA | a measurement in the app database; the last value to the graph through the throttle |
| DDEATH / NDEATH | `mont#iotStatus = offline`, one batch for the edge node or device |
| DBIRTH | `online`; new metrics become new nodes; metrics missing from a rebirth stay as they are |

Valid targets (`GraphVocabulary`, the range of `mont:isAbout` in `mont-iot.ttl`): `IfcSensor` and its
predefined types, `IfcSpace` and its predefined types, `IfcBuildingStorey`, `IfcBuilding`,
`ibpdi:Building`.

## Storage

The app's PostgreSQL holds the data points (`data_point`), every value (`measurement`) and the three
projections (graph, use cases, access rights). Migrations run at startup. `History__RetentionDays`
deletes older values once an hour; `0` keeps every value.
