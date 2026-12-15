# Sparkplug B host application

- Subscription `spBv1.0/#`. Host id `gaeco-iotmqtt`: `spBv1.0/STATE/gaeco-iotmqtt`, retained, QoS 1,
  JSON `{"online":bool,"timestamp":ms}`; the will carries `online:false`.
- One session per edge node (`EdgeNodeSession`): bdSeq of the NBIRTH (a stale NDEATH is ignored),
  sequence number 0–255 shared by node and devices, aliases per device from the births. A gap, data
  without a birth, or an unknown alias or metric → NCMD `Node Control/Rebirth = true`, at most every 30 s
  per edge node. Payloads that cannot be decoded are dropped and counted.
- Messages are processed one at a time (bounded channel); every data point change holds one lock
  (`DataPointLock`).
- Broker lost: the host reconnects with a backoff of 2 to 60 s; a data point's status stays until an
  edge node death arrives.
- Control metrics (`bdSeq`, `Node Control/*`, `Device Control/*`, `Properties/*`) are not data points.
- Limits: a payload above `Mqtt__MaxPayloadBytes` (256 KiB) is dropped unread and counted as a decode
  error; a topic id, metric name or unit longer than 256 characters is ignored; a value longer than 1024
  characters is not stored.

The codec is its own, on the Tahu protobuf definition with Google.Protobuf and MQTTnet 5: the host
logic needed (subscribe, decode births, data and deaths, host `STATE` with will, rebirth by NCMD) is
small, and the decoder sits behind `ISparkplugDecoder`.

How a metric becomes a graph node: [Data model](03-data-model.md#mapping).
