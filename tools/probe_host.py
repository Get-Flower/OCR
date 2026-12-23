"""Probe installed ZWCAD host assemblies and write tools/host-matrix.json."""

import json
import os
import re
import sys
import winreg

TFM_PATTERNS = [
    re.compile(rb"\.NETFramework,Version=v([0-9.]+)"),
    re.compile(rb"\.NETCoreApp,Version=v([0-9.]+)"),
]

ASSEMBLIES = [
    "ZwDatabaseMgd.dll",
    "ZwDatabaseMgdBrep.dll",
    "ZwManaged.dll",
    "ZcWindows.dll",
    "ZdWindows.dll",
    "ZwGeoManaged.dll",
]

REGISTRY_KEYS = [
    (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\ZWSOFT\ZWCAD\2026\zh-CN"),
    (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\WOW6432Node\ZWSOFT\ZWCAD\2026\zh-CN"),
]


def find_zwcad_location():
    for hive, key in REGISTRY_KEYS:
        try:
            with winreg.OpenKey(hive, key) as handle:
                value, _ = winreg.QueryValueEx(handle, "Location")
                if value and os.path.isdir(value):
                    return value
        except OSError:
            continue
    return None


def detect_tfm(path):
    with open(path, "rb") as handle:
        data = handle.read()
    result = {}
    netfx = set(m.group(1).decode("ascii") for m in TFM_PATTERNS[0].finditer(data))
    netcore = set(m.group(1).decode("ascii") for m in TFM_PATTERNS[1].finditer(data))
    if netfx:
        result["netframework"] = sorted(netfx)
    if netcore:
        result["netcoreapp"] = sorted(netcore)
    return result


def main():
    location = find_zwcad_location()
    if not location:
        print("FAIL ZWCAD 2026 installation not found in registry")
        return 1

    assemblies = {}
    for name in ASSEMBLIES:
        path = os.path.join(location, name)
        if os.path.isfile(path):
            assemblies[name] = {"present": True, "tfm": detect_tfm(path)}
        else:
            assemblies[name] = {"present": False, "tfm": {}}

    report = {
        "host": "ZWCAD",
        "series": "2026",
        "location": location,
        "runtime": "native (no CLR header on ZWCAD.exe)",
        "adapter_tfm": "net48",
        "platform": "x64",
        "ribbon_namespace": "ZwSoft.Windows",
        "ribbon_assembly": "ZdWindows.dll",
        "assemblies": assemblies,
    }

    out_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "host-matrix.json")
    with open(out_path, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2, ensure_ascii=True)
        handle.write("\n")

    print("OK wrote " + out_path)
    print("   location: " + location)
    return 0


if __name__ == "__main__":
    sys.exit(main())
