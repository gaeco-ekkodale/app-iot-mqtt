# Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
#
# This file is part of the gaeco platform system.
#
# Use of this file is governed by the terms of the license
# in LICENSE.md at the root of this repository.
# Unauthorized copying, modification, distribution, or use of this file,
# via any medium, is strictly prohibited except as expressly permitted
# under that license.

"""End-to-end tests T1-T8 of UC-12 against a running local-e2e stack with IoT-MQTT (PBI 10024).

    python -I tools/e2e_local.py

Prerequisites: tools/seed-iot.py and the demo seed (start.bat demo) ran, the app runs (local-e2e
start-apps IoT-MQTT) with the simulator scenario local-hq.json. The test plays its own edge node
(group "e2e", edge node "test-gw"): Sparkplug B payloads are encoded here (stdlib protobuf writer) and
published with mosquitto_pub inside the broker container; graph events are read back from
ekkodale.gaeco.graph.public.changes with the Kafka tools of the broker container.

  T1  same metric -> same node id (UUIDv5 group/edge node/device/metric, computed here and by the app)
  T2  DBIRTH with three metrics -> three data point nodes with mont:isAbout to the sensor, in the InstanceService
  T3  60 DDATA -> 60 stored values, at most one lastValue event within the throttle interval
  T4  DDEATH -> status offline (app and graph), DBIRTH -> online
  T5  unknown gaecoNodeId -> node without edge, status not assigned
  T6  no event of the app touches another node
  T7  the viewer API at a space returns the data points of all its sensors
  T8  the same birth again -> no duplicate node, no event (replay)

Exit code 1 when a check fails. Stdlib only. GAECO_KEYCLOAK, IOTMQTT_API (default http://localhost:5684).
"""

import json
import os
import struct
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
KEYCLOAK = os.environ.get("GAECO_KEYCLOAK", "http://localhost:9345")
API = os.environ.get("IOTMQTT_API", "http://localhost:5684")
INSTANCE = "http://localhost:5024"
BROKER = os.environ.get("GAECO_BROKER_CONTAINER", "gaeco-gaeco-broker-1")
MOSQUITTO = os.environ.get("IOTMQTT_MOSQUITTO_CONTAINER", "iot-mqtt-iot-mqtt-mosquitto-1")
CHANGES = "ekkodale.gaeco.graph.public.changes"
NAMESPACE = uuid.UUID("6c1d7a3e-9b2f-5e8d-a5c7-0f3e2d1b4a96")  # IotVocabulary.NodeIdNamespace
MONT = "https://gaeco.ekkodale.com/ontology/mont#"
GROUP, EDGE = "e2e", "test-gw"

failures = []


def check(name, ok, detail=""):
    print(f"[{'PASS' if ok else 'FAIL'}] {name}" + (f" - {detail}" if detail and not ok else ""))
    if not ok:
        failures.append(name)


# ---------------------------------------------------------------- HTTP

_token = {"v": None, "at": 0}


def token():
    if not _token["v"] or time.time() - _token["at"] > 120:
        form = urllib.parse.urlencode({"grant_type": "password", "client_id": "core-plugin-host-client",
                                       "username": "admin", "password": "admin"}).encode()
        with urllib.request.urlopen(f"{KEYCLOAK}/realms/gaeco/protocol/openid-connect/token", form) as r:
            _token.update(v=json.load(r)["access_token"], at=time.time())
    return _token["v"]


def http(method, url, body=None, auth=True):
    headers = {"Authorization": f"Bearer {token()}"} if auth else {}
    if body is not None:
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, json.dumps(body).encode() if body is not None else None, headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            raw = r.read()
            return r.status, json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode(errors="replace")[:300]


def wait_for(predicate, timeout=60, step=1.0):
    end = time.time() + timeout
    while time.time() < end:
        value = predicate()
        if value:
            return value
        time.sleep(step)
    return None


# ---------------------------------------------------------------- Sparkplug B (protobuf writer)

def varint(n):
    out = bytearray()
    while True:
        b = n & 0x7F
        n >>= 7
        out.append(b | (0x80 if n else 0))
        if not n:
            return bytes(out)


def field(number, wire, payload):
    key = varint((number << 3) | wire)
    if wire == 0:
        return key + varint(payload)
    if wire == 1:
        return key + payload
    return key + varint(len(payload)) + payload


DOUBLE, BOOLEAN, UINT64 = 10, 11, 8


def metric(name=None, alias=None, datatype=DOUBLE, value=None, ts=None, props=None):
    out = b""
    if name is not None:
        out += field(1, 2, name.encode())
    if alias is not None:
        out += field(2, 0, alias)
    out += field(3, 0, ts or int(time.time() * 1000))
    out += field(4, 0, datatype)
    if props:
        ps = b"".join(field(1, 2, k.encode()) for k in props)
        ps += b"".join(field(2, 2, field(1, 0, 12) + field(8, 2, v.encode())) for v in props.values())
        out += field(9, 2, ps)
    if value is None:
        out += field(7, 0, 1)
    elif datatype == DOUBLE:
        out += field(13, 1, struct.pack("<d", value))
    elif datatype == BOOLEAN:
        out += field(14, 0, 1 if value else 0)
    else:
        out += field(11, 0, value)
    return out


def payload(metrics, seq):
    out = field(1, 0, int(time.time() * 1000)) + b"".join(field(2, 2, m) for m in metrics)
    if seq is not None:
        out += field(3, 0, seq)
    return out


class EdgeNode:
    """A minimal Sparkplug edge node: births, data by alias, deaths, with the shared sequence number."""

    def __init__(self):
        self.seq = 0

    def publish(self, topic, body):
        result = subprocess.run(["docker", "exec", "-i", MOSQUITTO, "mosquitto_pub", "-q", "1", "-t", topic, "-s"],
                                input=body, capture_output=True, env={**os.environ, "MSYS_NO_PATHCONV": "1"})
        if result.returncode != 0:
            raise SystemExit(f"mosquitto_pub: {result.stderr.decode(errors='replace')}")

    def next(self):
        self.seq = (self.seq + 1) % 256
        return self.seq

    def nbirth(self):
        self.seq = 0
        self.publish(f"spBv1.0/{GROUP}/NBIRTH/{EDGE}", payload([metric("bdSeq", datatype=UINT64, value=1)], 0))

    def dbirth(self, device, metrics):
        self.publish(f"spBv1.0/{GROUP}/DBIRTH/{EDGE}/{device}", payload(metrics, self.next()))

    def ddata(self, device, metrics):
        self.publish(f"spBv1.0/{GROUP}/DDATA/{EDGE}/{device}", payload(metrics, self.next()))

    def ddeath(self, device):
        self.publish(f"spBv1.0/{GROUP}/DDEATH/{EDGE}/{device}", payload([], self.next()))


def end(endpoint):
    """A relation end: the bare id or the object form with the classification beside it."""
    return endpoint["id"] if isinstance(endpoint, dict) else endpoint


def node_id(device, name):
    return str(uuid.uuid5(NAMESPACE, f"{GROUP}/{EDGE}/{device}/{name}"))


# ---------------------------------------------------------------- Kafka

def kafka(tool, *args):
    cmd = ["docker", "exec", "-i", BROKER, f"/opt/kafka/bin/{tool}", "--bootstrap-server", "localhost:9092", *args]
    return subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", env={**os.environ, "MSYS_NO_PATHCONV": "1"})


def end_offsets(topic):
    out = kafka("kafka-get-offsets.sh", "--topic", topic).stdout
    return {int(p): int(o) for _, p, o in (line.rsplit(":", 2) for line in out.split() if line)}


def events_since(offsets):
    """(headers, key, payload) of every message on the changes topic after the given offsets."""
    records = []
    for partition, offset in offsets.items():
        out = kafka("kafka-console-consumer.sh", "--topic", CHANGES, "--partition", str(partition),
                    "--offset", str(offset), "--timeout-ms", "6000",
                    "--property", "print.headers=true", "--property", "print.key=true",
                    "--property", "headers.separator=|H|", "--property", "key.separator=|KEY|").stdout
        for line in out.splitlines():
            parts = line.split("|KEY|")
            if len(parts) == 3:
                headers = dict(h.split(":", 1) for h in parts[0].split("|H|") if ":" in h)
                try:
                    records.append((headers, parts[1], json.loads(parts[2])))
                except ValueError:
                    pass
    return [r for r in records if r[0].get("sourceSystem") == "IotMqtt"]


# ---------------------------------------------------------------- tests

def main():
    status, st = http("GET", f"{API}/api/status")
    if status != 200 or not st["mqttConnected"]:
        raise SystemExit(f"IoT-MQTT not ready: HTTP {status} {st}")
    sensors = json.load(open(os.path.join(HERE, "..", "testdata", "local-sensors.json"), encoding="utf-8"))["sensors"]
    sensor = next(s for s in sensors if s["code"] == "LAGER")  # the sensor without simulator traffic on its own
    room6 = next(s for s in sensors if s["code"] == "R6-T")["place"]["id"]

    check("API refuses requests without token", http("GET", f"{API}/api/datapoints", auth=False)[0] == 401)

    edge = EdgeNode()
    start = end_offsets(CHANGES)
    device = f"dev-{uuid.uuid4().hex[:6]}"
    props = {"engUnit": "°C", "gaecoNodeId": sensor["id"]}
    birth = [metric("Temperature", 1, DOUBLE, 21.0, props=props), metric("Humidity", 2, DOUBLE, 45.0, props={"engUnit": "%", "gaecoNodeId": sensor["id"]}),
             metric("CO2", 3, DOUBLE, 600.0, props={"engUnit": "ppm", "gaecoNodeId": sensor["id"]})]
    edge.nbirth()
    edge.dbirth(device, birth)
    ids = [node_id(device, n) for n in ("Temperature", "Humidity", "CO2")]

    # T1 / T2
    def ours():
        s, points = http("GET", f"{API}/api/datapoints?q={device}")
        return points if s == 200 and len(points) == 3 and all(p["confirmedAt"] for p in points) else None
    points = wait_for(ours, 300, 3)  # the InstanceService may lag behind under load
    check("T1 node id = UUIDv5(group/edge node/device/metric)", bool(points) and sorted(p["id"] for p in points) == sorted(ids))
    check("T2 DBIRTH -> three data points linked to the IfcSensor and confirmed by the graph",
          bool(points) and all(p["targetId"] == sensor["id"] and p["status"] == "online" for p in points))
    for i in ids:
        s, _ = http("GET", f"{INSTANCE}/{st['useCaseId']}/Instances/{i}")
        check(f"T2 InstanceService has data point {i[:8]}", s == 200, f"HTTP {s}")
    rel = [e for h, k, e in events_since(start) if h.get("eventType") == "relation.upserted" and end(e["subject"]) in ids]
    check("T2 relation.upserted mont:isAbout per metric", len(rel) == 3 and all(
        r["propertyUri"] == MONT + "isAbout" and end(r["object"]) == sensor["id"] for r in rel),
        json.dumps(rel)[:200])

    # T8 replay: the same birth again
    mark = end_offsets(CHANGES)
    edge.dbirth(device, birth)
    time.sleep(5)
    _, again = http("GET", f"{API}/api/datapoints?q={device}")
    replay = [e for h, k, e in events_since(mark) if k in ids]
    check("T8 the same birth again: no duplicate, no event", len(again) == 3 and not replay, f"{len(again)} points, {len(replay)} events")

    # T3 throttle: 60 values quickly, at most one lastValue event within the interval
    mark = end_offsets(CHANGES)
    temp = ids[0]
    _, before = http("GET", f"{API}/api/datapoints/{temp}/history?limit=20000")
    for i in range(60):
        edge.ddata(device, [metric(None, 1, DOUBLE, 22.0 + i * 0.1)])
    def stored():
        _, h = http("GET", f"{API}/api/datapoints/{temp}/history?limit=20000")
        return h if len(h["values"]) - len(before["values"]) >= 60 else None
    after = wait_for(stored, 60)
    check("T3 every DDATA value stored (60)", bool(after), f"{len(after['values']) - len(before['values']) if after else '?'} new")
    interval = st["throttleIntervalSeconds"]
    time.sleep(10)
    sent = sorted(h["occurredOn"] for h, k, e in events_since(start)
                  if k == temp and h.get("eventType") == "node.upserted" and MONT + "iotLastValue" in e.get("properties", {}))
    import datetime
    times = [datetime.datetime.fromisoformat(t) for t in sent]
    gaps = [(b - a).total_seconds() for a, b in zip(times, times[1:])]
    check(f"T3 at most one lastValue event per {interval} s", all(g >= interval - 1 for g in gaps), f"gaps {gaps}")

    # T4 offline / online
    edge.ddeath(device)
    off = wait_for(lambda: all(p["status"] == "offline" for p in http("GET", f"{API}/api/datapoints?q={device}")[1]) or None, 30)
    graph_off = wait_for(lambda: "offline" in json.dumps(http("GET", f"{INSTANCE}/{st['useCaseId']}/Instances/{temp}")[1]) or None, 300, 3)
    check("T4 DDEATH -> status offline", bool(off))
    check("T4 graph node shows offline", bool(graph_off))
    edge.dbirth(device, birth)
    on = wait_for(lambda: all(p["status"] == "online" for p in http("GET", f"{API}/api/datapoints?q={device}")[1]) or None, 30)
    check("T4 DBIRTH -> status online again", bool(on))

    # T5 unknown target
    mark = end_offsets(CHANGES)
    unknown_dev = f"unk-{uuid.uuid4().hex[:6]}"
    edge.dbirth(unknown_dev, [metric("Presence", 1, BOOLEAN, True, props={"gaecoNodeId": str(uuid.uuid4())})])
    unk = wait_for(lambda: (http("GET", f"{API}/api/datapoints?q={unknown_dev}")[1] or None), 30)
    check("T5 unknown gaecoNodeId -> status not assigned", bool(unk) and unk[0]["status"] == "not assigned" and unk[0]["targetId"] is None)
    time.sleep(3)
    unk_rel = [e for h, k, e in events_since(mark) if h.get("eventType") == "relation.upserted" and k == node_id(unknown_dev, "Presence")]
    check("T5 no isAbout edge for it", not unk_rel)

    # T6 no foreign node
    _, all_points = http("GET", f"{API}/api/datapoints?limit=5000")
    own = {p["id"] for p in all_points}
    foreign = []
    for h, k, e in events_since(start):
        if h.get("eventType") in ("node.upserted", "node.deleted"):
            if e["id"] not in own or (h["eventType"] == "node.upserted" and e["classificationIdentifier"] != MONT + "IotDataPoint"):
                foreign.append(e.get("id"))
        else:
            subject = end(e["subject"])
            if subject not in own or e["propertyUri"] != MONT + "isAbout":
                foreign.append(subject)
    check("T6 no event of the app touches another node", not foreign, str(foreign[:3]))

    # T7 viewer at a space
    s, view = http("GET", f"{API}/api/nodes/{room6}/datapoints")
    devices = {p["deviceId"] for p in (view or {}).get("dataPoints", [])} if s == 200 else set()
    check("T7 viewer at Raum 6 shows the data points of all its sensors", len(devices) >= 2, f"devices {sorted(devices)}")
    check("T7 viewer shows the location chain", s == 200 and any(a["kind"] == "Building" for a in view["ancestors"]))

    s, dead = http("GET", f"{API}/api/dead-letters")
    check("no rejected events (DLQ)", s == 200 and not dead, json.dumps(dead)[:200])

    print(f"\n{'all checks passed' if not failures else f'{len(failures)} check(s) failed'}")
    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
