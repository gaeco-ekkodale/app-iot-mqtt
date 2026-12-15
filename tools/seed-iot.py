# Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
#
# This file is part of the gaeco platform system.
#
# Use of this file is governed by the terms of the license
# in LICENSE.md at the root of this repository.
# Unauthorized copying, modification, distribution, or use of this file,
# via any medium, is strictly prohibited except as expressly permitted
# under that license.

"""Gives a running local gaeco v3 stack the access rights the IoT-MQTT app needs, PBI 10018.

    python -I tools/seed-iot.py [rights] [verify]      (default: both)

The models (mont-iot.ttl, mont-iot.guideline) are not seeded: they ship in the package under
_docker/gaeco/ and the platform installs them with the app; mont itself is a core model.

  rights   Admin group, in the use cases 3-IoT / Sensors, 1-Portfolio and Demo (those that exist):
           a Write class rule on mont:IotDataPoint, which the app writes, and a Read class rule on the
           classes a data point may be about (IfcSensor, IfcSpace, IfcBuildingStorey, IfcBuilding, the
           IBPDI Building; their predefined types inherit the rule). One rule per guideline that holds the
           class (PATCH api/AccessRules/usecase/{id}/usergroup/{id}; the AccessService expands and publishes
           it). A use case "contains" a classification exactly through such rights: the event router takes a
           batch of the app only if the use case may write mont:IotDataPoint and read the other end of each
           mont:isAbout, and publishes to the use case only the nodes it may read. A class rule of the group
           that grants at least the needed right is left alone, so nothing is lowered. Waits until the guidelines
           have reached the AccessService; the app package must be installed (models uploaded).
  verify   per use case and class the rights of the group Admin as the AccessService expands them

Both steps go the way the browser goes: the admin's token of the PluginHost's login client is exchanged by
the PluginHost (POST api/plugins/{client}/token) for one of the AccessService's client (core-access); the
AccessService changes rules only for its client role admin, which the group Admin holds.

Idempotent; stdlib only. Settings via environment: GAECO_KEYCLOAK, GAECO_PLUGINHOST, GAECO_ACCESS,
GAECO_USE_CASES (comma separated names), GAECO_ADMIN_GROUP. Without Python on the host, in a container on
the Docker network of the gaeco stack (locally gaeco-local), with the addresses of that network:

    docker run --rm --network gaeco-local -v <repository>/tools:/w:ro
      -e GAECO_KEYCLOAK=http://keycloak-server:8080 -e GAECO_PLUGINHOST=http://pluginhost-server
      -e GAECO_ACCESS=http://access-server python:3.15-slim python -I /w/seed-iot.py
"""

import json
import os
import sys
import time
import urllib.parse
import urllib.request
from urllib.error import HTTPError

KEYCLOAK = os.environ.get("GAECO_KEYCLOAK", "http://localhost:9345")
PLUGINHOST = os.environ.get("GAECO_PLUGINHOST", "http://localhost:5240")
ACCESS = os.environ.get("GAECO_ACCESS", "http://localhost:5131")
ACCESS_CLIENT = "core-access"
# The use cases that get the classes (UC-12: 3-IoT / Sensors for the HQ sensors, 1-Portfolio for the Deka
# buildings; locally both are in Demo). Names that do not exist are skipped.
USE_CASE_NAMES = [n.strip() for n in os.environ.get(
    "GAECO_USE_CASES", "3-IoT / Sensors,1-Portfolio,Demo").split(",") if n.strip()]
ADMIN_GROUP = os.environ.get("GAECO_ADMIN_GROUP", "afc11091-e386-4490-9ea9-00eb02fe6b7f")  # /Admin in the shipped realm
WRITE, READ = "Write", "Read"

MONT = "https://gaeco.ekkodale.com/ontology/mont#"
IFC = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/"
DATA_POINT = MONT + "IotDataPoint"
# What a data point may be about (GraphVocabulary of the server); read only, the app never writes them.
TARGETS = [IFC + "IfcSensor", IFC + "IfcSpace", IFC + "IfcBuildingStorey", IFC + "IfcBuilding",
           "https://ibpdi.org/ontology/2.0/Building"]
CLASSES = {DATA_POINT: WRITE, **{cls: READ for cls in TARGETS}}

_token = {"value": None, "at": 0.0}
_exchanged = {}


def token():
    if _token["value"] and time.time() - _token["at"] < 120:
        return _token["value"]
    form = urllib.parse.urlencode({
        "grant_type": "password", "client_id": "core-plugin-host-client",
        "username": "admin", "password": "admin"}).encode()
    with urllib.request.urlopen(f"{KEYCLOAK}/realms/gaeco/protocol/openid-connect/token", form) as r:
        _token.update(value=json.load(r)["access_token"], at=time.time())
    return _token["value"]


def exchanged_token(client):
    """A token of the service's client, exchanged by the PluginHost for the admin's; kept for two minutes."""
    value, at = _exchanged.get(client, (None, 0.0))
    if value and time.time() - at < 120:
        return value
    # No body, so no content type: the token to exchange is the one in the header.
    req = urllib.request.Request(f"{PLUGINHOST}/api/plugins/{client}/token", method="POST",
                                 headers={"Authorization": f"Bearer {token()}"})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            value = json.load(r)["access_token"]
    except HTTPError as e:
        raise SystemExit(f"token of {client}: HTTP {e.code} {e.read().decode('utf-8', 'replace')[:300]} "
                         "- is the PluginHost up and admin in the group Admin?")
    _exchanged[client] = (value, time.time())
    return value


def call(url, method="GET", body=None, timeout=120):
    data = json.dumps(body).encode() if body is not None else None
    headers = {"Authorization": f"Bearer {exchanged_token(ACCESS_CLIENT)}"}
    # Only with a body: the FastEndpoints services answer a GET that names a JSON body with 400.
    if data is not None:
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            text = r.read().decode("utf-8-sig")
            return json.loads(text) if text.strip()[:1] in "[{" else text
    except HTTPError as e:
        raise SystemExit(f"{method} {url}: HTTP {e.code} {e.read().decode('utf-8', 'replace')[:500]}")


def use_case_ids():
    known = {u["name"]: u["id"] for u in call(f"{ACCESS}/api/UseCases")}
    found = [(n, known[n]) for n in USE_CASE_NAMES if n in known]
    for n in USE_CASE_NAMES:
        if n not in known:
            print(f"use case {n}: not on this platform, skipped")
    if not found:
        raise SystemExit(f"none of the use cases {USE_CASE_NAMES} found - is the stack seeded?")
    return found


def holders():
    """{class: [ids of the guidelines that hold it]} as the AccessService knows them."""
    held = {}
    for _ in range(60):  # the guidelines reach the AccessService through Kafka
        held = {}
        for g in call(f"{ACCESS}/api/Guidelines"):
            for c in call(f"{ACCESS}/api/Guidelines/{g['id']}/classes"):
                if c["id"] in CLASSES:
                    held.setdefault(c["id"], set()).add(g["id"])
        if len(held) == len(CLASSES):
            return held
        time.sleep(5)
    missing = sorted(set(CLASSES) - set(held))
    if DATA_POINT in missing:
        raise SystemExit(f"no guideline of the AccessService holds {DATA_POINT} - package not installed "
                         "(start.bat models) or not propagated yet?")
    print(f"note: no guideline holds {', '.join(c.rsplit('/', 1)[-1] for c in missing)} - data points cannot "
          "be about them")
    return held


def rights(name, uc, held):
    rules = call(f"{ACCESS}/api/AccessRules/usecase/{uc}")["rules"]
    # The class rules of the group; the right as a name (Write = 1, Read = 2).
    have = {(r["guidelineId"].lower(), r["classificationId"]): {1: WRITE, 2: READ}.get(r["right"], r["right"])
            for r in rules if r.get("classificationId") and not r.get("propertyId")
            and r["userGroupId"].lower() == ADMIN_GROUP.lower()}

    def enough(right, needed):
        return right == WRITE or (right == READ and needed == READ)

    changes = [{"guidelineId": g, "classificationId": cls, "right": needed}
               for cls, needed in CLASSES.items() for g in sorted(held.get(cls, ()))
               if not enough(have.get((g.lower(), cls)), needed)]
    if not changes:
        print(f"{name}: Admin already has the rules on all {len(held)} classes")
        return
    result = call(f"{ACCESS}/api/AccessRules/usecase/{uc}/usergroup/{ADMIN_GROUP}", "PATCH",
                  {"changes": changes}, timeout=300)
    print(f"{name}: {len(changes)} class rules for Admin set "
          f"({', '.join(c['classificationId'].rsplit('/', 1)[-1] + ' ' + c['right'] for c in changes)}; "
          f"{result.get('added', 0)} added, {result.get('changed', 0)} changed); "
          "the AccessService expands and publishes them")


def verify(name, uc):
    for cls, needed in CLASSES.items():
        quoted = urllib.parse.quote(cls, safe="")
        count = {}
        for r in call(f"{ACCESS}/api/AccessRights/usecase/{uc}/usergroup/{ADMIN_GROUP}/classification/{quoted}"):
            count[r["right"]] = count.get(r["right"], 0) + 1
        ok = count.get(WRITE) if needed == WRITE else count.get(WRITE) or count.get(READ)
        print(f"  {'ok' if ok else 'MISSING':7} {name} {cls.rsplit('/', 1)[-1]} (needs {needed}): "
              + (", ".join(f"{n} properties {r}" for r, n in sorted(count.items())) or "no rights"))


if __name__ == "__main__":
    steps = sys.argv[1:] or ["rights", "verify"]
    ucs = use_case_ids() if {"rights", "verify"} & set(steps) else []
    held = holders() if "rights" in steps else {}
    for name, uc in ucs:
        if "rights" in steps:
            rights(name, uc, held)
        if "verify" in steps:
            verify(name, uc)
