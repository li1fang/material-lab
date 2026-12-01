"""Compare ordinary Unity material-suite receipts, including the geometry actually rendered."""
import argparse
import hashlib
import json
from pathlib import Path
from statistics import median


def read_run(path, kit=None):
    receipt = json.loads((path/"witness.json").read_text(encoding="utf-8-sig"))
    if kit is None:
        origin = json.loads((path/"run.json").read_text(encoding="utf-8-sig"))
    else:
        origin = json.loads((kit/"kit.json").read_text(encoding="utf-8-sig"))
        with (kit/"Player/Managed/Assembly-CSharp.dll").open("rb") as player:
            if hashlib.file_digest(player, "sha256").hexdigest().upper() != origin["assembly"]:
                raise ValueError(f"Player differs from its release lock: {kit}")
        # The distributed Run.ps1 checks the exit status before returning a witness.
        origin["exit"] = 0 if receipt["passed"] else 1
    if not receipt["passed"] or origin["exit"] or origin["build"] != receipt["build"] or receipt["geometryControl"]:
        raise ValueError(f"Not a normal, passing material-suite run: {path}")
    state = {k:receipt[k] for k in ("visited","stationCount","fill","ornament","walls","curve","glass","projectile","geometry")}
    state["cutPhases"] = [{k:p[k] for k in ("piece","shot","rim","removedM3","remainingM3")} for p in receipt["cutPhases"]]
    bench = receipt["clippingBenchmark"]
    metrics = {"build":origin["build"],"assembly":origin["assembly"],"cutsPerBatch":bench["attempts"],
               "repetitions":bench["repeats"],"batchMedianMs":bench["optimized"]["ms"],
               "batchAllocatedBytes":bench["optimized"]["bytes"],
               "simulationP95Ms":receipt["timings"]["simulationStep"]["p95Ms"],
               "cutAndMeshP95Ms":receipt["timings"]["cutAndMesh"]["p95Ms"]}
    return state,metrics


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline",nargs="+",type=Path,required=True)
    parser.add_argument("--release",nargs="+",type=Path,required=True)
    parser.add_argument("--baseline-kit",type=Path,help="Extracted reviewed Windows kit when using distributed Run.ps1")
    parser.add_argument("--release-kit",type=Path,help="Extracted release Windows kit when using distributed Run.ps1")
    parser.add_argument("--output",type=Path,required=True)
    args=parser.parse_args()
    reference=None
    report={}
    for label,folders in (("baseline",args.baseline),("release",args.release)):
        if len(set(f.resolve() for f in folders))<2:
            raise ValueError("Two independent processes per build are required.")
        report[label]=[]
        for folder in folders:
            state,metrics=read_run(folder,getattr(args,label+"_kit"))
            if reference is None:
                reference=state
            if state!=reference:
                raise ValueError(f"Gameplay or geometry changed in {folder}: {[k for k in state if state[k]!=reference[k]]}")
            report[label].append(metrics)
    for key in ("cutsPerBatch","repetitions"):
        if len({r[key] for group in report.values() for r in group})!=1:
            raise ValueError("The benchmark changed the number of operations.")
    report["geometrySHA256"]=reference["geometry"]
    report["identicalCutEvents"]=len(reference["cutPhases"])
    report["percentReduction"]={k:100*(1-median(r[k] for r in report["release"])/median(r[k] for r in report["baseline"]))
                                for k in ("batchMedianMs","batchAllocatedBytes")}
    args.output.write_text(json.dumps(report,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
