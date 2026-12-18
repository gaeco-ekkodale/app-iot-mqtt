# Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
#
# This file is part of the gaeco platform system.
#
# Use of this file is governed by the terms of the license
# in LICENSE.md at the root of this repository.
# Unauthorized copying, modification, distribution, or use of this file,
# via any medium, is strictly prohibited except as expressly permitted
# under that license.

"""Demo data of IoT-MQTT: sensors in the Medical Clinic, whose values the simulator sends.

Run by start.bat demo after the core demo seed of the gaeco repository.

1. Rights of the group Admin in the demo use case: Write on every property of IfcSensor, of the foreign object
   detection sensor and of mont:IotDataPoint (what the app writes, and what a user needs to assign data points).
2. Ten IfcSensor nodes in the clinic's IFC model, as one snapshot batch into the app's inbox (source demo): each
   contained (containsElement) in its space, storey or the IFC building, one without a place. Their ids are
   UUIDv5 of the codes below, the gaecoNodeId of the devices in Simulator/scenarios/demo-clinic.json, so the app
   links the simulator's data points to them. Sent only while a sensor is missing in the Instance Service, and
   again when the event router does not apply it (e.g. it got the batch before the rights).
3. The data points of these devices in the demo use case: the app links them itself once the sensors reach its
   projection. A data point the app writes to another use case is moved, and one without a use case (its sensor
   is in several use cases of the app) is put into the demo use case, the way a user assigns it in the app.
   Waits until the graph confirms every one.
"""
import os
import uuid
from urllib.parse import quote, urlencode

os.environ.setdefault("KEYCLOAK_CLIENT_ID", "app-iot-mqtt")

import gaeco_demo as g  # noqa: E402

APP = os.environ.get("IOTMQTT_URL", "http://iot-mqtt-server").rstrip("/")
SOURCE = "demo"
BUILDING_NAME = "Medical Clinic"

IFC = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/"
PROP = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/prop/"
IBPDI_BUILDING = "https://ibpdi.org/ontology/2.0/Building"
SENSOR = IFC + "IfcSensor"
PRESENCE = IFC + "IfcSensorFOREIGNOBJECTDETECTIONSENSOR"
DATA_POINT = "https://gaeco.ekkodale.com/ontology/mont#IotDataPoint"
AGGREGATES = "https://gaeco.ekkodale.com/ontology/aggregates"
CONTAINS = "https://gaeco.ekkodale.com/ontology/containsElement"
NAMESPACE = uuid.UUID("5d0c6f0e-3a1b-5c2d-8e4f-7a9b0c1d2e3f")
SEND_ATTEMPTS = 3
APPLY_SECONDS = 90

# code (fixed: the node id derives from it), name, class, place (None, ("building",), ("storey", storey),
# ("space", storey, space)), description. Storeys and spaces by their IFC Name in the clinic's models.
SENSORS = [
    ("WAIT-T", "Central waiting temperature/humidity", SENSOR, ("space", "First Floor", "1AC1"), "Room climate: temperature and relative humidity"),
    ("WAIT-CO2", "Central waiting CO2", SENSOR, ("space", "First Floor", "1AC1"), "Air quality: CO2"),
    ("WAIT-MULTI", "Central waiting multisensor", SENSOR, ("space", "First Floor", "1AC1"), "Temperature, humidity, CO2"),
    ("WAIT-FOD", "Central waiting presence", PRESENCE, ("space", "First Floor", "1AC1"), "Presence detector (foreign object detection)"),
    ("LAB-T", "Lab temperature/humidity", SENSOR, ("space", "First Floor", "1B04"), "Room climate: temperature and relative humidity"),
    ("LAB-CO2", "Lab CO2", SENSOR, ("space", "First Floor", "1B04"), "Air quality: CO2"),
    ("CONF-MULTI", "Group therapy multisensor", SENSOR, ("space", "Second Floor", "2B3"), "Temperature, humidity, CO2"),
    ("FF-CORRIDOR", "First floor corridor", SENSOR, ("storey", "First Floor"), "Corridor sensor at the storey"),
    ("OUTDOOR", "Outdoor sensor", SENSOR, ("building",), "Outdoor temperature at the building"),
    ("STORE", "Store without place", SENSOR, None, "Sensor without a place"),
]


def sensor_id(code):
    return str(uuid.uuid5(NAMESPACE, f"local-sensor|{code}"))


def global_id(code):
    """22 characters like an IFC GlobalId, fixed per code."""
    return uuid.uuid5(NAMESPACE, f"global-id|{code}").hex[:22].upper()


# ---------------------------------------------------------------------------------------------
# Places in the clinic's IFC model
# ---------------------------------------------------------------------------------------------
def neighbourhood(admin, use_case, node_id):
    """({id: node}, [relation]) of the node and its direct neighbours in the Instance Service."""
    status, answer = g.call("GET", f"{g.INSTANCE}/{use_case}/Instances/{node_id}/neighbourhood?limit=2000", admin.get())
    if status != 200:
        raise SystemExit(f"ERROR: the Instance Service answered the neighbourhood of {node_id} with HTTP {status}: "
                         f"{g.short(answer)}")
    return {n["id"]: n for n in answer["instances"]}, answer["relations"]


def children(admin, use_case, parent, classification):
    """{name: id} of the nodes of the class the parent aggregates."""
    nodes, relations = neighbourhood(admin, use_case, parent)
    return {nodes[r["objectId"]]["name"]: r["objectId"] for r in relations
            if r["subjectId"] == parent and r["predicateUri"] == AGGREGATES
            and nodes.get(r["objectId"], {}).get("classificationId") == classification}


def ifc_building(admin, use_case):
    """The id of an IfcBuilding linked to the IBPDI building, or None without an IFC model. The clinic's two
    models (architecture, HVAC) have the same storeys and spaces, so either serves as the place."""
    g.find_node(admin, use_case, BUILDING_NAME, "Building")
    for building in g.find_nodes(admin, use_case, BUILDING_NAME):
        if building["name"] != BUILDING_NAME or building["classificationId"] != IBPDI_BUILDING:
            continue
        nodes, relations = neighbourhood(admin, use_case, building["id"])
        linked = [r["objectId"] for r in relations if r["subjectId"] == building["id"]
                  and nodes.get(r["objectId"], {}).get("classificationId") == IFC + "IfcBuilding"]
        if linked:
            return linked[0]
    return None


def places(admin, use_case):
    """{place of SENSORS: node id} for the places the IFC model has."""
    building = ifc_building(admin, use_case)
    if building is None:
        g.log(f"  {BUILDING_NAME} has no IFC model (the IFC Importer did not run): the sensors get no place.")
        return {}
    found = {("building",): building}
    for storey, storey_id in children(admin, use_case, building, IFC + "IfcBuildingStorey").items():
        found[("storey", storey)] = storey_id
        for space, space_id in children(admin, use_case, storey_id, IFC + "IfcSpace").items():
            found[("space", storey, space)] = space_id
    g.log(f"  IFC model: {sum(k[0] == 'storey' for k in found)} storeys, {sum(k[0] == 'space' for k in found)} spaces")
    return found


# ---------------------------------------------------------------------------------------------
# 1. Rights
# ---------------------------------------------------------------------------------------------
def rights_file(admin):
    """Write on every property of the sensor classes and of the data point."""
    rights = []
    for classification in (SENSOR, PRESENCE, DATA_POINT):
        def known(classification=classification):
            answer = g.access_get(admin, f"/api/Classifications/classification/{quote(classification, safe='')}/properties")
            return answer if isinstance(answer, tuple) or answer else ("wait", f"{classification} unknown (its guideline)")

        rights += [{"classificationId": classification, "propertyId": p["id"], "name": p.get("name"), "right": "Write"}
                   for p in g.wait_until(f"the properties of {classification.rsplit('/', 1)[-1]}", known)]
    return {"format": "gaeco.access-rights", "version": 1, "accessRights": rights}


# ---------------------------------------------------------------------------------------------
# 2. Sensors
# ---------------------------------------------------------------------------------------------
def missing_sensors(admin, use_case):
    missing = []
    for code, *_ in SENSORS:
        status, _ = g.call("GET", f"{g.INSTANCE}/{use_case}/Instances/{sensor_id(code)}", admin.get())
        if status == 404:
            missing.append(code)
        elif status != 200:
            raise SystemExit(f"ERROR: the Instance Service answered GET /Instances/{sensor_id(code)} with HTTP {status}.")
    return missing


def send_sensors(admin, use_case, found):
    nodes, relations = [], []
    for code, name, classification, place, description in SENSORS:
        nodes.append((sensor_id(code), classification, {
            PROP + "Name": name, PROP + "GlobalId": global_id(code), PROP + "Description": description, PROP + "Tag": code}))
        if place and place in found:
            relations.append((found[place], CONTAINS, sensor_id(code)))
        elif place:
            g.log(f"  {code}: the IFC model has no {' / '.join(place)}, the sensor gets no place")
    producer = g.create_producer()
    for attempt in range(1, SEND_ATTEMPTS + 1):
        batch = g.send_batch(producer, use_case, SOURCE, nodes, relations)
        g.log(f"  sent {len(nodes)} sensors and {len(relations)} places as batch {batch}, waiting for the event router ...")

        def applied():
            status, answer = app(admin, "GET", f"/batches/{batch}")
            return answer if status == 200 else ("wait", f"batch {batch} not applied yet")

        answer = g.wait_until("the event router to apply the batch", applied, timeout=APPLY_SECONDS, fatal=False)
        if answer is not None:
            g.log(f"  applied: {answer['nodes']} nodes, {answer['relations']} relations")
            return
    raise SystemExit(f"ERROR: the sensors were not applied within {APPLY_SECONDS} s. "
                     "The plugin Event Router shows whether the batch was rejected and why.")


# ---------------------------------------------------------------------------------------------
# 3. Data points
# ---------------------------------------------------------------------------------------------
def app(admin, method, path, body=None):
    status, answer = g.call(method, f"{APP}/api{path}", admin.get(), body=body)
    return status, answer


def demo_points(admin):
    status, points = app(admin, "GET", "/datapoints?limit=1000")
    if status != 200:
        return "wait", f"GET /api/datapoints: HTTP {status} {g.short(points)}"
    ids = {sensor_id(code) for code, *_ in SENSORS}
    return [p for p in points if p.get("requestedTargetId") in ids]


def projected(admin, use_case, node_id):
    """Whether the app's graph projection has the node in the use case."""
    status, found = app(admin, "GET", "/targets/search?" + urlencode({"q": node_id, "limit": 5, "useCaseId": use_case}))
    return status == 200 and any(t["id"] == node_id for t in found)


def link_points(admin, use_case):
    def devices():
        points = demo_points(admin)
        if isinstance(points, tuple):
            return points
        seen = {p["requestedTargetId"] for p in points}
        missing = [code for code, *_ in SENSORS if sensor_id(code) not in seen]
        return points if not missing else ("wait", f"no data point of the simulator for {', '.join(missing)} yet")

    g.wait_until("the simulator's data points", devices, timeout=300)

    moved = set()

    def linked():
        points = demo_points(admin)
        if isinstance(points, tuple):
            return points
        open_points = []
        for p in points:
            if p["manuallyAssigned"] and p["targetId"] != p["requestedTargetId"] and p["id"] not in moved:
                continue  # a user assigned it elsewhere
            if p["targetId"] == p["requestedTargetId"] and p["useCaseId"] == use_case:
                continue
            if p["useCaseId"] != use_case and p["id"] not in moved and projected(admin, use_case, p["requestedTargetId"]):
                status, answer = app(admin, "PUT", f"/datapoints/{p['id']}/target",
                                     {"targetId": p["requestedTargetId"], "useCaseId": use_case})
                if status != 200:
                    raise SystemExit(f"ERROR: assigning the data point {p['name']} to the use case failed with HTTP {status}: "
                                     f"{g.short(answer)}")
                moved.add(p["id"])
            open_points.append(p["name"])
        return points if not open_points else ("wait", f"{len(open_points)} data points not linked in '{g.USE_CASE}' yet")

    points = g.wait_until("the data points at the sensors", linked)
    if moved:
        g.log(f"  assigned {len(moved)} data points to '{g.USE_CASE}'")

    def confirmed():
        points = demo_points(admin)
        if isinstance(points, tuple):
            return points
        waiting = [p for p in points if p["useCaseId"] == use_case and not p.get("confirmedAt")]
        return points if not waiting else ("wait", f"{len(waiting)} data points not confirmed by the graph yet")

    points = g.wait_until("the graph to confirm the data points", confirmed)
    linked_points = [p for p in points if p["useCaseId"] == use_case and p["targetId"] == p["requestedTargetId"]]
    g.log(f"  {len(linked_points)} data points at {len({p['targetId'] for p in linked_points})} sensors, "
          f"{sum(p['online'] for p in linked_points)} online")


def main():
    admin = g.Admin(["core-use-case", "core-access", "core-instance", "app-iot-mqtt"])
    use_case = g.use_case_id(admin)
    g.wait_for_http("the IoT-MQTT server", f"{APP}/health")
    g.log(f"Demo data of IoT-MQTT in '{g.USE_CASE}' for {BUILDING_NAME}.")

    g.log("[1/3] Rights of the group Admin on sensors and data points")
    g.import_rights(admin, use_case, rights_file(admin))

    g.log("[2/3] Sensors")
    missing = missing_sensors(admin, use_case)
    if missing:
        send_sensors(admin, use_case, places(admin, use_case))
    else:
        g.log(f"  all {len(SENSORS)} sensors exist")

    g.log("[3/3] Data points of the simulator")
    link_points(admin, use_case)
    g.log(f"Done. Open http://localhost:5000, app IoT-MQTT, or the viewer Messwerte at a sensor of {BUILDING_NAME}.")


if __name__ == "__main__":
    main()
