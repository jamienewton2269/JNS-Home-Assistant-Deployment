from __future__ import annotations

import asyncio
import ipaddress
import json
import os
import re
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

from fastapi import FastAPI, WebSocket
from fastapi.responses import HTMLResponse, JSONResponse

BASE = Path("/opt/jns-netmon")
CONFIG = BASE / "config.json"
VERSION = "0.3.29"
POLL_SECONDS = 10
SYSLOG_LOKI_URL = os.getenv("JNS_SYSLOG_LOKI_URL", "http://10.10.10.160:3100/loki/api/v1/query_range")
SYSLOG_QUERY = os.getenv("JNS_SYSLOG_QUERY", '{job=~".+"}')
SYSLOG_WINDOW_SECONDS = 900
SYSLOG_LIMIT = 250
syslog_cache: dict = {"updated": 0, "messages": [], "error": None}

app = FastAPI(title="JNS Network Monitor", version=VERSION)
clients: set[WebSocket] = set()
state: dict = {"updated": 0, "version": VERSION, "devices": [], "links": [], "ip_usage": [], "policy": [], "summary": {}}
scan_cache: dict = {"updated": 0, "hosts": {}}
counter_cache: dict[tuple[str, str], tuple[float, int, int, int]] = {}

SYSNAME = ".1.3.6.1.2.1.1.5.0"
SYSDESCR = ".1.3.6.1.2.1.1.1.0"
SYSUPTIME = ".1.3.6.1.2.1.1.3.0"
IFTABLE = ".1.3.6.1.2.1.2.2.1"
IFXTABLE = ".1.3.6.1.2.1.31.1.1.1"
LLDP_REMOTE = ".1.0.8802.1.1.2.1.4.1.1"
CDP_CACHE = ".1.3.6.1.4.1.9.9.23.1.2.1.1"
BRIDGE_FDB = ".1.3.6.1.2.1.17.4.3.1.2"
BRIDGE_PORT_IFINDEX = ".1.3.6.1.2.1.17.1.4.1.2"
QBRIDGE_VLAN_STATIC = ".1.3.6.1.2.1.17.7.1.4.3.1"
QBRIDGE_PVID = ".1.3.6.1.2.1.17.7.1.4.5.1.1.1"


def run(cmd: list[str], timeout: int = 4) -> tuple[int, str]:
    try:
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout)
        return p.returncode, (p.stdout or p.stderr).strip()
    except Exception:
        return 999, ""


def snmp_get(ip: str, community: str, *oids: str) -> dict[str, str]:
    rc, output = run(["snmpget", "-v2c", "-c", community, "-On", "-t", "2", "-r", "1", ip, *oids], 6)
    if rc:
        return {}
    result = {}
    for line in output.splitlines():
        m = re.match(r"^(\.[0-9.]+)\s*=\s*([^:]+):\s*(.*)$", line.strip())
        if m:
            result[m.group(1)] = m.group(3).strip().strip('"')
    return result


def snmp_walk(ip: str, community: str, oid: str) -> dict[str, tuple[str, str]]:
    rc, output = run(["snmpwalk", "-v2c", "-c", community, "-On", "-t", "2", "-r", "1", ip, oid], 6)
    if rc:
        return {}
    result = {}
    for line in output.splitlines():
        m = re.match(r"^(\.[0-9.]+)\s*=\s*([^:]+):\s*(.*)$", line.strip())
        if m:
            result[m.group(1)] = (m.group(2).strip(), m.group(3).strip())
    return result


def text_value(value: tuple[str, str] | None) -> str | None:
    if not value:
        return None
    kind, raw = value
    if kind == "Hex-STRING":
        try:
            return bytes(int(x, 16) for x in raw.split()).decode("utf-8", "replace").strip("\x00 ")
        except Exception:
            return raw
    return raw.strip().strip('"')


def display_value(value: tuple[str, str] | None) -> str | None:
    if value and value[0] == "Hex-STRING":
        return ":".join(x.lower() for x in value[1].split())
    return text_value(value)


def int_value(value: tuple[str, str] | None, default: int = 0) -> int:
    if not value:
        return default
    raw = value[1]
    match = re.search(r"-?\d+", raw)
    try:
        return int(match.group(0)) if match else default
    except Exception:
        return default


def scan_hosts(cfg: dict) -> dict[str, dict]:
    subnet = cfg.get("scan_subnet", "10.10.10.0/24")
    rc, output = run(["nmap", "-sn", "-n", subnet, "-oG", "-"], 20)
    hosts = {}
    if rc:
        return hosts
    for line in output.splitlines():
        if line.startswith("Host: ") and line.endswith("Status: Up"):
            ip = line.split()[1]
            hosts[ip] = {"ip": ip, "reachable": True}
    return hosts


def discovered(cfg: dict) -> dict[str, dict]:
    interval = int(cfg.get("scan_interval_seconds", 60))
    if time.time() - scan_cache["updated"] >= interval:
        scan_cache["hosts"] = scan_hosts(cfg)
        scan_cache["updated"] = time.time()
    return scan_cache["hosts"]


def parse_interfaces(ip: str, community: str) -> list[dict]:
    base = snmp_walk(ip, community, IFTABLE)
    extra = snmp_walk(ip, community, IFXTABLE)
    rows: dict[str, dict] = {}
    for oid, (kind, raw) in base.items():
        match = re.match(re.escape(IFTABLE) + r"\.(\d+)\.(\d+)$", oid)
        if match:
            col, idx = match.groups()
            rows.setdefault(idx, {})["if" + col] = (kind, raw)
    for oid, (kind, raw) in extra.items():
        match = re.match(re.escape(IFXTABLE) + r"\.(\d+)\.(\d+)$", oid)
        if match:
            col, idx = match.groups()
            rows.setdefault(idx, {})["x" + col] = (kind, raw)

    result = []
    for idx, row in rows.items():
        descr = text_value(row.get("if2")) or ""
        base_name = text_value(row.get("x1")) or descr or ("if" + idx)
        alias = text_value(row.get("x18")) or ""
        name = base_name + (" · " + alias if alias else "")
        rx_item = row.get("x6") or row.get("if10")
        tx_item = row.get("x10") or row.get("if16")
        width = 64 if row.get("x6") or row.get("x10") else 32
        rx = int_value(rx_item)
        tx = int_value(tx_item)
        now = time.time()
        previous = counter_cache.get((ip, idx))
        rx_bps = tx_bps = 0.0
        if previous:
            old_time, old_rx, old_tx, old_width = previous
            elapsed = now - old_time
            if elapsed > 0 and old_width == width:
                modulus = 1 << width
                rx_delta = (rx - old_rx) if rx >= old_rx else (modulus - old_rx + rx if old_rx > modulus * 0.75 else 0)
                tx_delta = (tx - old_tx) if tx >= old_tx else (modulus - old_tx + tx if old_tx > modulus * 0.75 else 0)
                rx_bps = max(0.0, rx_delta * 8 / elapsed)
                tx_bps = max(0.0, tx_delta * 8 / elapsed)
        counter_cache[(ip, idx)] = (now, rx, tx, width)
        speed = int_value(row.get("if5"))
        if row.get("x15"):
            speed = max(speed, int_value(row.get("x15")) * 1_000_000)
        result.append({
            "index": int(idx), "name": name, "description": descr or base_name, "alias": alias,
            "admin_up": int_value(row.get("if7")) == 1,
            "oper_up": int_value(row.get("if8")) == 1,
            "speed_bps": speed, "counter_bits": width,
            "rx_bps": round(rx_bps, 1), "tx_bps": round(tx_bps, 1),
            "in_errors": int_value(row.get("if14")) if row.get("if14") else None,
            "out_errors": int_value(row.get("if20")) if row.get("if20") else None,
            "in_discards": int_value(row.get("if13")) if row.get("if13") else None,
            "out_discards": int_value(row.get("if19")) if row.get("if19") else None,
        })
    return sorted(result, key=lambda x: x["index"])


def _bitmap_ports(raw: str) -> set[int]:
    """Decode an SNMP Q-BRIDGE PortList: network bit order, bridge ports 1-based."""
    octets = []
    for token in raw.split():
        try:
            octets.append(int(token, 16))
        except ValueError:
            continue
    ports = set()
    for byte_index, octet in enumerate(octets):
        for bit in range(8):
            if octet & (1 << (7 - bit)):
                ports.add(byte_index * 8 + bit + 1)
    return ports


def parse_vlans(ip: str, community: str, interfaces: list[dict]) -> dict:
    """Read VLAN names/membership/PVID from Q-BRIDGE-MIB without changing config."""
    static = snmp_walk(ip, community, QBRIDGE_VLAN_STATIC)
    pvid_rows = snmp_walk(ip, community, QBRIDGE_PVID)
    bridge_rows = snmp_walk(ip, community, BRIDGE_PORT_IFINDEX)
    bridge_to_if = {}
    for oid, value in bridge_rows.items():
        match = re.match(re.escape(BRIDGE_PORT_IFINDEX) + r"\.(\d+)$", oid)
        if match:
            bridge_to_if[int(match.group(1))] = int_value(value, -1)
    by_index = {int(port["index"]): port for port in interfaces}
    vlans: dict[int, dict] = {}
    column_members: dict[int, set[int]] = {}
    column_untagged: dict[int, set[int]] = {}
    for oid, value in static.items():
        match = re.match(re.escape(QBRIDGE_VLAN_STATIC) + r"\.(\d+)\.(\d+)$", oid)
        if not match:
            continue
        column, vlan_text = match.groups()
        vlan_id = int(vlan_text)
        item = vlans.setdefault(vlan_id, {"id": vlan_id, "name": "VLAN " + vlan_text, "ports": []})
        if column == "1":
            item["name"] = text_value(value) or ("VLAN " + vlan_text)
        elif column == "2":
            column_members[vlan_id] = _bitmap_ports(value[1])
        elif column == "4":
            column_untagged[vlan_id] = _bitmap_ports(value[1])
    pvid_by_bridge = {}
    for oid, value in pvid_rows.items():
        match = re.match(re.escape(QBRIDGE_PVID) + r"\.(\d+)$", oid)
        if match:
            pvid_by_bridge[int(match.group(1))] = int_value(value, 0)
    port_vlans: dict[int, list[dict]] = {idx: [] for idx in by_index}
    for vlan_id in set(vlans) | set(pvid_by_bridge.values()):
        item = vlans.setdefault(vlan_id, {"id": vlan_id, "name": "VLAN " + str(vlan_id), "ports": []})
        members = column_members.get(vlan_id, set())
        untagged = column_untagged.get(vlan_id, set())
        for bridge_port in sorted(members | {bp for bp, pvid in pvid_by_bridge.items() if pvid == vlan_id}):
            ifindex = bridge_to_if.get(bridge_port, -1)
            iface = by_index.get(ifindex)
            if not iface:
                continue
            is_untagged = bridge_port in untagged or pvid_by_bridge.get(bridge_port) == vlan_id
            membership = {"id": vlan_id, "name": item["name"], "tagging": "untagged" if is_untagged else "tagged", "pvid": pvid_by_bridge.get(bridge_port) == vlan_id}
            port_vlans[ifindex].append(membership)
            item["ports"].append({"index": ifindex, "name": iface["name"], "tagging": membership["tagging"], "pvid": membership["pvid"]})
    for iface in interfaces:
        iface["vlans"] = sorted(port_vlans.get(int(iface["index"]), []), key=lambda x: x["id"])
    supported = bool(static or pvid_rows)
    return {"supported": supported, "status": "available" if supported else "not_reported", "vlans": sorted(vlans.values(), key=lambda x: x["id"])}


def health_for(role: str, up: bool, interfaces: list[dict]) -> tuple[str, dict]:
    enabled = [x for x in interfaces if x["admin_up"]]
    down_enabled = [x for x in enabled if not x["oper_up"]]
    radio = [x for x in interfaces if re.search(r"(^|[^a-z])(ra|wlan|ath|wifi|phy)", (x["name"] + " " + x["description"]).lower())]
    details = {"ports_up": sum(x["oper_up"] for x in interfaces), "ports_total": len(interfaces), "enabled_down": len(down_enabled), "radio_up": sum(x["oper_up"] for x in radio), "radio_total": len(radio)}
    if not up:
        return "offline", details
    if role == "wifi":
        if radio:
            return ("healthy" if any(x["oper_up"] for x in radio) else "degraded"), details
        return "monitoring-limited", details
    if role == "router":
        lan = [x for x in interfaces if "lan" in (x["name"] + " " + x["description"]).lower()]
        return ("healthy" if interfaces and (not lan or any(x["oper_up"] for x in lan)) else "degraded"), details
    if role == "switch":
        return ("healthy" if any(x["oper_up"] for x in interfaces) else "degraded"), details
    return "healthy" if up else "offline", details


def arp_map() -> dict[str, str]:
    result = {}
    try:
        for line in Path("/proc/net/arp").read_text().splitlines()[1:]:
            parts = line.split()
            if len(parts) >= 4 and parts[2] != "0x0":
                result[parts[3].lower()] = parts[0]
    except Exception:
        pass
    return result


def ip_mac_map() -> dict[str, str]:
    return {ip: mac for mac, ip in arp_map().items()}


def parse_neighbors(ip: str, community: str, interfaces: list[dict], by_ip: dict) -> list[dict]:
    if by_ip.get(ip, {}).get("role") != "switch":
        return []
    if_by_idx = {str(x["index"]): x for x in interfaces}
    result = []
    lldp = snmp_walk(ip, community, LLDP_REMOTE)
    groups: dict[str, dict] = {}
    for oid, value in lldp.items():
        m = re.match(re.escape(LLDP_REMOTE) + r"\.(\d+)\.(\d+\.\d+\.\d+)$", oid)
        if m:
            col, suffix = m.groups()
            groups.setdefault(suffix, {})[col] = value
    mac_to_ip = arp_map()
    remote_ips = set()
    for suffix, row in groups.items():
        parts = suffix.split(".")
        local_idx = parts[-2]
        remote_name = text_value(row.get("9")) or text_value(row.get("5")) or "LLDP neighbour"
        remote_port = display_value(row.get("7")) or text_value(row.get("8")) or "unknown port"
        local = if_by_idx.get(local_idx, {})
        remote_mac = re.sub(r"[^0-9a-f]", "", remote_port.lower())
        if len(remote_mac) == 12:
            remote_mac = ":".join(remote_mac[i:i+2] for i in range(0, 12, 2))
        remote_ip = mac_to_ip.get(remote_mac)
        if remote_ip:
            remote_ips.add(remote_ip)
        result.append({"name": remote_name, "ip": remote_ip, "remote_port": remote_port, "local_port": local.get("name", "port " + local_idx), "local_index": int(local_idx) if local_idx.isdigit() else None, "source": "LLDP", "oper_up": local.get("oper_up", True), "rx_bps": local.get("rx_bps", 0), "tx_bps": local.get("tx_bps", 0), "speed_bps": local.get("speed_bps", 0)})

    cdp = snmp_walk(ip, community, CDP_CACHE)
    groups = {}
    for oid, value in cdp.items():
        m = re.match(re.escape(CDP_CACHE) + r"\.(\d+)\.(\d+)$", oid)
        if m:
            col, ifidx, devidx = m.groups()
            groups.setdefault(ifidx + "." + devidx, {})[col] = value
    for suffix, row in groups.items():
        parts = suffix.split(".")
        local_idx = parts[0]
        remote_name = text_value(row.get("6"))
        if not remote_name:
            continue
        local = if_by_idx.get(local_idx, {})
        remote_port = text_value(row.get("7")) or "unknown port"
        result.append({"name": remote_name, "ip": None, "remote_port": remote_port, "local_port": local.get("name", "port " + local_idx), "local_index": int(local_idx) if local_idx.isdigit() else None, "source": "CDP", "oper_up": local.get("oper_up", True), "rx_bps": local.get("rx_bps", 0), "tx_bps": local.get("tx_bps", 0), "speed_bps": local.get("speed_bps", 0)})

    bridge_port_ifindex = {}
    for oid, value in snmp_walk(ip, community, BRIDGE_PORT_IFINDEX).items():
        m = re.match(re.escape(BRIDGE_PORT_IFINDEX) + r"\.(\d+)$", oid)
        if m:
            bridge_port_ifindex[m.group(1)] = str(int_value(value))
    fdb = {}
    for oid, value in snmp_walk(ip, community, BRIDGE_FDB).items():
        m = re.match(re.escape(BRIDGE_FDB) + r"\.(\d+(?:\.\d+){5})$", oid)
        if m:
            mac = ":".join(f"{int(part):02x}" for part in m.group(1).split("."))
            fdb[mac] = str(int_value(value))
    ip_to_mac = ip_mac_map()
    mapped_macs = set()
    fdb_by_ifindex: dict[str, list[str]] = {}
    for mac, bridge_port in fdb.items():
        local_idx = bridge_port_ifindex.get(bridge_port or "")
        if local_idx:
            fdb_by_ifindex.setdefault(local_idx, []).append(mac)
    for remote_ip, seed in by_ip.items():
        if remote_ip == ip or remote_ip in remote_ips:
            continue
        mac = ip_to_mac.get(remote_ip)
        bridge_port = fdb.get(mac or "")
        local_idx = bridge_port_ifindex.get(bridge_port or "")
        local = if_by_idx.get(local_idx or "")
        if not local or not local.get("name"):
            continue
        mapped_macs.add(mac)
        result.append({"name": seed.get("name", remote_ip), "ip": remote_ip, "mac": mac, "remote_port": "", "local_port": local["name"], "local_index": local.get("index"), "source": "FDB", "oper_up": local.get("oper_up", True), "rx_bps": local.get("rx_bps", 0), "tx_bps": local.get("tx_bps", 0), "speed_bps": local.get("speed_bps", 0)})

    wifi_local_indices = set()
    for remote_ip, seed in by_ip.items():
        if seed.get("role") != "wifi":
            continue
        mac = ip_to_mac.get(remote_ip)
        bridge_port = fdb.get(mac or "")
        local_idx = bridge_port_ifindex.get(bridge_port or "")
        if local_idx:
            wifi_local_indices.add(local_idx)
    for local_idx in wifi_local_indices:
        local = if_by_idx.get(local_idx, {})
        for mac in fdb_by_ifindex.get(local_idx, []):
            if mac in mapped_macs:
                continue
            result.append({"name": "Wi-Fi client " + mac[-8:], "ip": None, "mac": mac, "remote_port": mac, "local_port": local.get("name", "Wi-Fi"), "local_index": local.get("index"), "source": "FDB", "oper_up": local.get("oper_up", True), "rx_bps": 0, "tx_bps": 0, "speed_bps": 0})

    # Keep active devices visible when their IP cannot be resolved. NAS/storage
    # port aliases provide a useful identity without guessing the host address.
    for local_idx, local in if_by_idx.items():
        local_name = str(local.get("name", ""))
        if not re.search(r"\b(nas|storage)\b", local_name, re.I) or not local.get("oper_up"):
            continue
        port_macs = fdb_by_ifindex.get(local_idx, [])
        unresolved = [mac for mac in port_macs if mac not in mapped_macs]
        if unresolved:
            alias = local_name.split(" · ", 1)[-1]
            for mac in unresolved:
                result.append({"name": alias, "ip": None, "mac": mac, "remote_port": mac, "local_port": local_name, "local_index": local.get("index"), "source": "FDB", "oper_up": True, "rx_bps": local.get("rx_bps", 0), "tx_bps": local.get("tx_bps", 0), "speed_bps": local.get("speed_bps", 0)})

    return result


def collect() -> dict:
    cfg = json.loads(CONFIG.read_text())
    policy = cfg.get("ip_policy", [])
    discovered_hosts = discovered(cfg)
    configured = {d["ip"]: d for d in cfg.get("devices", [])}
    all_ips = sorted(set(discovered_hosts) | set(configured), key=lambda ip: int(ipaddress.ip_address(ip)))
    devices = []
    by_ip = configured
    neighbor_rows = []
    for ip in all_ips:
        seed = dict(configured.get(ip, {"name": ip, "ip": ip, "role": "unknown"}))
        reachable = ip in discovered_hosts
        if not reachable:
            reachable = run(["ping", "-c", "1", "-W", "1", ip], 2)[0] == 0
        community = seed.get("snmp_community")
        identity = snmp_get(ip, community, SYSNAME, SYSDESCR, SYSUPTIME) if reachable and community else {}
        sysname = identity.get(SYSNAME)
        sysdescr = identity.get(SYSDESCR)
        uptime_raw = identity.get(SYSUPTIME, "")
        ticks_match = re.search(r"\((\d+)\)", uptime_raw)
        uptime_seconds = int(ticks_match.group(1)) // 100 if ticks_match else None
        interfaces = parse_interfaces(ip, community) if sysname and community else []
        up = bool(sysname)
        vlan_config = parse_vlans(ip, community, interfaces) if up and community and seed.get("role") == "switch" else {"supported": False, "status": "not_reported", "vlans": []}
        if community and up:
            health, health_details = health_for(seed.get("role", "unknown"), up, interfaces)
        elif community:
            health = "monitoring-limited" if reachable else "offline"
            health_details = {"ports_up": 0, "ports_total": 0, "enabled_down": 0, "radio_up": 0, "radio_total": 0}
        else:
            health, health_details = ("online" if reachable else "offline"), {"ports_up": 0, "ports_total": 0, "enabled_down": 0, "radio_up": 0, "radio_total": 0}
        p = next((x for x in policy if x.get("start", 255) <= int(ip.rsplit(".", 1)[1]) <= x.get("end", 0)), {"name": "Unclassified", "start": -1, "end": -1, "allowed_roles": []})
        role = seed.get("role", "unknown")
        compliant = role in set(p.get("allowed_roles", [])) or "unknown" in set(p.get("allowed_roles", []))
        seed.update({"reachable": reachable, "snmp_ok": up, "sysname": sysname or seed.get("name", ip), "sysdescr": sysdescr, "uptime_seconds": uptime_seconds, "interfaces": interfaces, "vlan_config": vlan_config, "health": health, "health_details": health_details, "status": "online" if reachable else "offline", "policy_range": p["name"], "policy_ok": compliant, "policy_exception": seed.get("policy_exception"), "policy_status": "exception" if seed.get("policy_exception") else ("unknown" if role == "unknown" else ("ok" if compliant else "mismatch"))})
        devices.append(seed)
    # Include live scan results as FDB candidates, not only manually configured
    # devices. The switch FDB plus CT130's current ARP table can identify active
    # wired and Wi-Fi clients that have no static monitor entry.
    topology_hosts = {x["ip"]: {"name": x.get("name", x["ip"]), "role": x.get("role", "unknown")} for x in devices if x.get("reachable")}
    for device in devices:
        if device.get("snmp_ok") and device.get("role") == "switch":
            community = configured[device["ip"]]["snmp_community"]
            neighbor_rows.extend((device["ip"], row) for row in parse_neighbors(device["ip"], community, device.get("interfaces", []), topology_hosts))

    wifi_uplinks = {}
    for local_ip, row in neighbor_rows:
        remote = next((x for x in devices if x.get("ip") == row.get("ip")), None)
        if remote and remote.get("role") == "wifi" and row.get("local_index") is not None:
            wifi_uplinks[(local_ip, row["local_index"])] = remote["ip"]

    known_names = {re.sub(r"[^a-z0-9]", "", str(x.get(k, "")).lower()): x["ip"] for x in devices for k in ("name", "sysname") if x.get(k)}
    links = []
    extra_nodes = []
    for local_ip, row in neighbor_rows:
        key = re.sub(r"[^a-z0-9]", "", row["name"].lower())
        remote_id = row.get("ip") or known_names.get(key)
        ap_ip = wifi_uplinks.get((local_ip, row.get("local_index"))) if row.get("source") == "FDB" else None
        is_wifi_client = bool(ap_ip and row.get("ip") != ap_ip)
        is_nas = bool(not is_wifi_client and re.search(r"\b(nas|storage)\b", str(row.get("local_port", "")), re.I))
        if row.get("ip"):
            endpoint = next((x for x in devices if x.get("ip") == row["ip"]), None)
            if endpoint and endpoint.get("role") == "unknown":
                port_alias = str(row.get("local_port", "")).split(" · ", 1)[-1]
                endpoint["name"] = ("Wi-Fi client " + row["ip"]) if is_wifi_client else (port_alias if is_nas else row["name"])
                endpoint["sysname"] = endpoint["name"]
                endpoint["role"] = "wifi_client" if is_wifi_client else ("nas" if is_nas else "workstation")
                endpoint["health"] = "online" if (is_wifi_client or is_nas) else "neighbour"
                endpoint["status"] = "online" if (is_wifi_client or is_nas) else "neighbour"
                octet = int(row["ip"].rsplit(".", 1)[1])
                p = next((x for x in policy if x.get("start", 255) <= octet <= x.get("end", 0)), {"name": "Unclassified", "allowed_roles": []})
                endpoint["policy_range"] = p["name"]
                endpoint["policy_ok"] = endpoint["role"] in p.get("allowed_roles", [])
                endpoint["policy_status"] = "ok" if endpoint["policy_ok"] else "mismatch"
        if not remote_id:
            remote_id = "endpoint-" + key[:40]
            extra_nodes.append({"id": remote_id, "name": row["name"], "ip": row.get("ip") or "", "mac": row.get("mac"), "role": "nas" if re.search(r"\b(nas|storage)\b", row["name"], re.I) else ("wifi_client" if is_wifi_client else "endpoint"), "reachable": True, "snmp_ok": False, "status": "online" if row["source"] == "FDB" else "neighbour", "health": "online" if row["source"] == "FDB" else "neighbour", "interfaces": [], "policy_range": "FDB discovered", "policy_status": "unknown"})
        link_a = ap_ip if is_wifi_client else local_ip
        link_source = "Wi-Fi" if is_wifi_client else row["source"]
        local_device = next((d for d in devices if d.get("ip") == local_ip), {})
        local_iface = next((p for p in local_device.get("interfaces", []) if p.get("index") == row.get("local_index")), {})
        links.append({"a": link_a, "b": remote_id, "source": link_source, "local_port": "Wi-Fi client" if is_wifi_client else row["local_port"], "local_index": row.get("local_index"), "vlans": [] if is_wifi_client else local_iface.get("vlans", []), "remote_port": row["remote_port"], "oper_up": row["oper_up"], "rx_bps": 0 if is_wifi_client else row["rx_bps"], "tx_bps": 0 if is_wifi_client else row["tx_bps"], "speed_bps": 0 if is_wifi_client else row["speed_bps"]})
    # The switch FDB can reveal a client MAC behind the AP even when CT130 has
    # not resolved its IP yet. Represent it as an attached client, with no per-
    # client rate claim; the AP uplink itself retains the measured link load.
    wifi_seen = {(row.get("ip"), row.get("mac")) for _, row in neighbor_rows if row.get("source") == "FDB"}
    for local_ip, row in neighbor_rows:
        ap_ip = wifi_uplinks.get((local_ip, row.get("local_index"))) if row.get("source") == "FDB" else None
        if not ap_ip or row.get("ip") == ap_ip or row.get("ip"):
            continue
        remote_id = "wifi-mac-" + re.sub(r"[^0-9a-f]", "", str(row.get("mac", row.get("remote_port", ""))).lower())[-12:]
        if any(x.get("id") == remote_id for x in extra_nodes):
            continue
        extra_nodes.append({"id": remote_id, "name": "Wi-Fi client · " + str(row.get("mac", "unknown MAC"))[-8:], "ip": "", "mac": row.get("mac"), "role": "wifi_client", "reachable": True, "snmp_ok": False, "status": "online", "health": "online", "interfaces": [], "policy_range": "FDB discovered", "policy_status": "unknown"})
        links.append({"a": ap_ip, "b": remote_id, "source": "Wi-Fi", "local_port": "Wi-Fi client", "remote_port": row.get("mac", ""), "oper_up": True, "rx_bps": 0, "tx_bps": 0, "speed_bps": 0})

    actual_pairs = {frozenset((x["a"], x["b"])) for x in links}
    for link in cfg.get("seed_links", []):
        if frozenset((link["a"], link["b"])) not in actual_pairs:
            links.append({**link, "source": "configured", "oper_up": True, "rx_bps": 0, "tx_bps": 0, "speed_bps": 0})

    # Expose measured WAN interfaces as first-class topology links. WAN speed
    # and utilisation come directly from the router IF-MIB counters; inactive
    # but administratively enabled WANs remain visible as down links.
    router = next((x for x in devices if x.get("role") == "router"), None)
    if router and router.get("snmp_ok"):
        wan_ifaces = [
            port for port in router.get("interfaces", [])
            if re.search(r"\bwan(?:\s*[-_]?\s*\d+)?\b|vdsl|pppoe|\bdsl\b|internet", (str(port.get("name", "")) + " " + str(port.get("description", "")) + " " + str(port.get("alias", ""))).lower())
            and (port.get("oper_up") or port.get("admin_up"))
        ]
        if wan_ifaces:
            active_wan = any(port.get("oper_up") for port in wan_ifaces)
            enabled_down = any(port.get("admin_up") and not port.get("oper_up") for port in wan_ifaces)
            wan_health = "online" if active_wan else ("degraded" if enabled_down else "offline")
            extra_nodes.append({"id": "wan-internet", "name": "Internet / WAN", "ip": "", "role": "internet", "reachable": active_wan, "snmp_ok": False, "status": wan_health, "health": wan_health, "interfaces": wan_ifaces, "health_details": {"ports_up": sum(bool(p.get("oper_up")) for p in wan_ifaces), "ports_total": len(wan_ifaces), "enabled_down": sum(bool(p.get("admin_up") and not p.get("oper_up")) for p in wan_ifaces)}, "policy_range": "WAN", "policy_status": "n/a"})
            for port in wan_ifaces:
                links.append({"a": router["ip"], "b": "wan-internet", "source": "WAN", "local_port": port.get("name") or ("if" + str(port.get("index", "?"))), "local_index": port.get("index"), "remote_port": "Internet", "oper_up": bool(port.get("oper_up")), "admin_up": bool(port.get("admin_up")), "rx_bps": port.get("rx_bps", 0), "tx_bps": port.get("tx_bps", 0), "speed_bps": port.get("speed_bps", 0)})
    devices.extend({**x, "ip": x.get("ip") or ""} for x in extra_nodes)

    ip_usage = []
    for octet in range(1, 255):
        ip = "10.10.10." + str(octet)
        p = next((x for x in policy if x.get("start", 255) <= octet <= x.get("end", 0)), {"name": "Unclassified", "start": -1, "end": -1, "allowed_roles": []})
        device = next((x for x in devices if x.get("ip") == ip), None)
        ip_usage.append({"ip": ip, "octet": octet, "range": p["name"], "used": bool(device and device.get("reachable")), "name": device.get("name") if device else None, "role": device.get("role") if device else None, "policy_status": device.get("policy_status") if device else None})
    network = [x for x in devices if x.get("role") in {"router", "switch", "wifi", "printer"}]
    return {"updated": time.time(), "version": VERSION, "devices": devices, "links": links, "ip_usage": ip_usage, "policy": policy, "summary": {"network_devices": len(network), "snmp_ok": sum(bool(x.get("snmp_ok")) for x in network), "links": len(links), "ports_up": sum(int(x.get("health_details", {}).get("ports_up", 0)) for x in network)}}


async def collector() -> None:
    global state
    while True:
        try:
            state = await asyncio.to_thread(collect)
        except Exception as exc:
            state = {**state, "updated": time.time(), "version": VERSION, "collector_error": str(exc)}
        payload = json.dumps(state)
        dead = []
        for ws in list(clients):
            try:
                await ws.send_text(payload)
            except Exception:
                dead.append(ws)
        for ws in dead:
            clients.discard(ws)
        await asyncio.sleep(POLL_SECONDS)


@app.on_event("startup")
async def startup() -> None:
    global state
    state = await asyncio.to_thread(collect)
    asyncio.create_task(collector())


@app.get("/health")
async def health() -> dict:
    return {"ok": True, "service": "jns-netmon", "version": VERSION, "poll_seconds": POLL_SECONDS, "scan_age_seconds": max(0, int(time.time() - scan_cache["updated"])) if scan_cache["updated"] else None}


@app.get("/api/state")
async def api_state() -> JSONResponse:
    return JSONResponse(state)


def read_syslog() -> dict:
    """Read a bounded recent window from the existing central Loki service."""
    now = time.time()
    if now - syslog_cache["updated"] < 4.5:
        return syslog_cache
    params = urllib.parse.urlencode({
        "query": SYSLOG_QUERY,
        "start": str(int((now - SYSLOG_WINDOW_SECONDS) * 1_000_000_000)),
        "end": str(int(now * 1_000_000_000)),
        "limit": str(SYSLOG_LIMIT),
        "direction": "backward",
    })
    request = urllib.request.Request(SYSLOG_LOKI_URL + "?" + params, headers={"Accept": "application/json"})
    try:
        with urllib.request.urlopen(request, timeout=2.5) as response:
            payload = json.loads(response.read().decode("utf-8"))
        if payload.get("status") != "success":
            raise ValueError("central syslog returned an unsuccessful response")
        rows = []
        for stream in payload.get("data", {}).get("result", []):
            labels = stream.get("stream", {})
            source = next((labels.get(k) for k in ("hostname", "host", "source", "app", "job") if labels.get(k)), "syslog")
            for timestamp, line in stream.get("values", []):
                rows.append({"timestamp": timestamp, "source": source, "message": line})
        rows.sort(key=lambda row: row["timestamp"])
        result = {"updated": now, "messages": rows[-SYSLOG_LIMIT:], "error": None}
    except Exception as exc:
        reason = "central syslog is unavailable"
        if isinstance(exc, urllib.error.HTTPError):
            reason = f"central syslog returned HTTP {exc.code}"
        elif isinstance(exc, (urllib.error.URLError, TimeoutError, OSError)):
            reason = "cannot reach central syslog at 10.10.10.160"
        elif isinstance(exc, ValueError):
            reason = str(exc)
        result = {"updated": now, "messages": syslog_cache.get("messages", []), "error": reason}
    syslog_cache.update(result)
    return syslog_cache


@app.get("/api/syslog")
async def api_syslog() -> JSONResponse:
    result = await asyncio.to_thread(read_syslog)
    return JSONResponse(result)


@app.get("/")
async def root() -> HTMLResponse:
    return HTMLResponse((BASE / "index.html").read_text())


@app.websocket("/ws")
async def websocket_endpoint(ws: WebSocket) -> None:
    await ws.accept()
    clients.add(ws)
    try:
        await ws.send_text(json.dumps(state))
        while True:
            await ws.receive_text()
    except Exception:
        pass
    finally:
        clients.discard(ws)
