# Views of the app

The menu entry **IoT-MQTT** has five views:

| View | What for |
|---|---|
| **Messwerte** (start) | Search a building, storey, space or sensor ("Raum 7", "Räume", a building name) and see its current values: per sensor one card per measured quantity (temperature, humidity, CO₂, presence, meters …) with value, rating, status and the last 6 h. A card opens its history (1 h to 7 days); a place in the path opens that place's values. |
| **Datenpunkte** | Every data point with its last value and status (online, offline, not assigned), searchable by quantity, place or device. |
| **Zuordnung** | Data points without a known place: pick a data point, pick a place, **Mit … verknüpfen**. The confirmation names the place in the building graph; **Zuordnung lösen…** asks before it unlinks. The number on the tab counts the open data points. |
| **Geräte** | The gateways' devices with status and the number of their (assigned) data points. |
| **Systemstatus** | Connection to the building automation, stored values, state of the building graph. |

Sparkplug address, metric name, ids and `mont:isAbout` are under "Technische Details".
