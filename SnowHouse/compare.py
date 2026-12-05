"""Compare complete clean-process runs, including the edited wall's actual response."""
import argparse
import json
import re
from pathlib import Path

def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("shifted", type=Path)
    args = parser.parse_args()
    home = Path(__file__).parent
    a, b = (read(home/"CAD"/name) for name in ("facade.json","shifted.json"))
    center = b["window"]["center"]
    b["window"]["center"] = a["window"]["center"]
    if a != b or center == a["window"]["center"]:
        raise ValueError("Expected exactly one window centre change")
    material = re.compile(r"S_MATERIAL_MOUNT id=(\S+) instance=\[(.*?)\] geometry=(\w+) rules=(\w+) halves=(\d+) shapes=(\d+)")
    reports = []
    mounts = []
    for directory, expected in ((args.original,a["window"]["center"]),(args.shifted,center)):
        data = read(directory/"house-snow.json")
        mounts.append(sorted(material.findall((directory/"player.log").read_text(encoding="utf-8-sig",errors="replace"))))
        if not (data["passed"] and not data["film"] and data["windowCenterM"] == expected
                and data["brokenMortar"] > 0 and data["shelteredMm"] < .01):
            raise ValueError(f"House or modified wall failed in {directory}")
        reports.append(data)
    schedule = [i for group in range(3) for i in range(group,143,5)]
    expected_walls = {"front-s","door-s","west-s","east-s","rear-west","rear-east"}
    if {row[1] for row in mounts[0]} != expected_walls or mounts[0] != mounts[1] or any(d["inputOrder"] != schedule for d in reports):
        raise ValueError("Material installation or replay input differs")
    for case, report in zip(("original","shifted"),reports):
        print(case, "roof impacts",report["acceptedHits"], "filled",report["filled"],
              "beside mm",report["shelteredMm"], "sill broken joints",report["brokenMortar"])
        for phase in report["samples"]:
            print(phase["phase"], "whole frame P95/max ms", phase["frameIntervalP95Ms"], phase["frameIntervalMaxMs"])

if __name__=="__main__":
    main()
