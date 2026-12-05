"""Prepare the two snow-cover implementations side by side in a disposable build tree."""
import argparse
import hashlib
from pathlib import Path
import shutil
import subprocess
import urllib.request

HERE=Path(__file__).resolve().parent
REF="9e4543a904ecde1ea3bdde27e39f11284d5b143a"
REF_HASH="f336f17199d08a2a8285326a5be1d2138981d6ed9b113c23400bc9ab0707d0d3"
def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("output",type=Path)
    args=ap.parse_args()
    output=args.output.resolve()
    if output.exists():
        ap.error("Choose an empty destination which does not yet exist.")
    src=HERE.parent
    raw=urllib.request.urlopen(f"https://raw.githubusercontent.com/li1fang/material-lab/{REF}/SnowHouse/Runtime/BuildingSnow.cs",timeout=45).read()
    if hashlib.sha256(raw).hexdigest()!=REF_HASH:
        raise ValueError("Reference source checksum mismatch")
    shutil.copytree(src.parent/"Testground1",output/"Testground1")
    for name in ("CAD","Runtime","Weather"):
        shutil.copytree(src/name,output/"SnowHouse"/name)
    shutil.copy2(src/"build.py",output/"SnowHouse")
    runtime=output/"SnowHouse/Runtime"
    old=raw.decode("utf-8-sig").replace("BuildingSnow","ReferenceBuildingSnow").replace('Load<Shader>("ReferenceBuildingSnow")','Load<Shader>("BuildingSnow")')
    (runtime/"ReferenceBuildingSnow.cs").write_text(old,encoding="utf-8")
    for file in runtime.glob("*.cs"):
        file.write_bytes(file.read_text(encoding="utf-8-sig").encode("utf-8"))
    # Make the temporary root explicit, including when this folder is inside another Git checkout.
    subprocess.run(["git","init","-q",output],check=True)
    subprocess.run(["git","-C",output,"apply","--ignore-space-change",HERE/"same-world.patch"],check=True)
    print(output)
if __name__=="__main__":
    main()
