"""Summarize the 96 rendered refill intervals per process; all listed launches count."""
from pathlib import Path
import argparse,json,math,hashlib,zipfile,re
def load(root,name):return json.loads((root/name/"house-snow.json").read_text(encoding="utf-8-sig"))
def stats(runs):
    times=sorted(f["ms"] for j in runs for f in j["samples"][-1]["trace"])
    return dict(frames=len(times),p95=times[math.ceil(.95*len(times))-1],worst=times[-1],
        perRun=[dict(p95=r["samples"][-1]["frameIntervalP95Ms"],worst=r["samples"][-1]["frameIntervalMaxMs"],open=r["openAtBothEnds"],filled=r["filled"],dryMm=r["shelteredMm"],hits=r["acceptedHits"]) for r in runs])
def analyze(root,variant):
    schedule=[i for r in range(3) for i in range(r,143,5)]
    result={}
    for cad in ("original","shifted"):
        pair={}
        for tag in ("A",variant):
            names=[f"{tag}{n}-{cad}" for n in (1,2,3)]
            data=[load(root,n) for n in names]
            assert all(r["passed"] and r["inputOrder"]==schedule and r["shelteredMm"]==0 and r["filled"]==r["openAtBothEnds"] and r["brokenMortar"]>0 and r["initialCovered"]==143 and not r["film"] and not r["checkSky"] for r in data),names
            pair[tag]=stats(data)
        result[cad]=pair
    return result
if __name__=="__main__":
    p=argparse.ArgumentParser();p.add_argument("root",type=Path);p.add_argument("variant");p.add_argument("output",type=Path)
    a=p.parse_args();a.output.write_text(json.dumps(analyze(a.root,a.variant),indent=2)+"\n")
