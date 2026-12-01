"""Resolve the approved material factory. Physics always comes from its Windows kit."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile

HERE = Path(__file__).resolve().parent
FACTORY = HERE.parent / "Testground1"
REPO = "https://api.github.com/repos/li1fang/material-lab"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def online(url):
    return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "material-lab-wall-generator"}), timeout=90)


def resolve(channel):
    if not channel:
        for root in (Path.cwd(), *Path.cwd().parents):
            pointer = root / "artifacts/playground-one/houses/material-testground-current.json"
            if pointer.is_file():
                channel = pointer
                break
    if channel:
        pointer = Path(channel).resolve(strict=True)
        lock = read(pointer)
        if not lock.get("passed") or not lock.get("materialSuiteQualified"):
            raise ValueError("Testground 1 current build is unqualified")
        kit = pointer.parents[2] / "material-generation-kit" / lock["build"] / "kit"
        meta = read(kit/"kit.json")
        if meta["build"] != lock["build"] or meta["assembly"] != lock["assemblySha256"] or sha(kit/"verification.json") != lock["contactAndCoatingSha256"].lower():
            raise ValueError("Current factory pointer differs from its kit")
        return {"build": meta["build"], "archiveSHA256": lock["kitSha256"].lower(), "assemblySHA256":meta["assembly"].lower()}, kit
    page = 1
    while True:
        with online(f"{REPO}/releases?per_page=50&page={page}") as response:
            releases = json.load(response)
        for release in releases:
            if release["draft"] or release["prerelease"] or not release["tag_name"].startswith("testground-1-v"):
                continue
            assets = [a for a in release["assets"] if a["name"].endswith("-Windows.zip") and "-Reviewed-" not in a["name"]]
            if len(assets) != 1 or not (assets[0].get("digest") or "").startswith("sha256:"):
                raise ValueError("Current official release lacks one verifiable Windows kit")
            asset = assets[0]
            return {"tag":release["tag_name"], "archiveSHA256":asset["digest"][7:], "url":asset["browser_download_url"]}, None
        if len(releases) < 50:
            raise ValueError("No approved Testground 1 release found")
        page += 1


def publish_dir(staged, final):
    # Windows scanners can briefly hold a handle to a freshly emitted player DLL.
    for attempt in range(30):
        try:
            staged.rename(final)
            return
        except OSError as error:
            if final.is_dir():
                return
            if getattr(error, "winerror", None) not in (5, 32, 33) or attempt == 29:
                raise
            time.sleep(.2)


def get_kit(ref, local, cache):
    if local is None:
        local = cache/("kit-"+ref["archiveSHA256"])
        if not local.is_dir():
            with tempfile.TemporaryDirectory(dir=cache) as tmp:
                archive = Path(tmp)/"kit.zip"
                with online(ref["url"]) as stream, archive.open("wb") as out:
                    shutil.copyfileobj(stream, out)
                if sha(archive) != ref["archiveSHA256"]:
                    raise ValueError("Downloaded factory differs from the current release")
                extracted = Path(tmp)/"kit"
                with zipfile.ZipFile(archive) as z:
                    z.extractall(extracted)
                publish_dir(extracted, local)
    meta = read(local/"kit.json")
    proof = read(local/"verification.json")
    if not proof["passed"] or (proof["assembly"], proof["build"]) != (meta["assembly"],meta["build"]):
        raise ValueError("Factory qualification does not match the player")
    digest = sha(local/"Player/Managed/Assembly-CSharp.dll")
    if digest != meta["assembly"].lower() or digest != ref.get("assemblySHA256",digest):
        raise ValueError("Factory player differs from its material lock")
    return local, meta


def build_host(kit, destination, editor):
    """Add only a host callback to a temporary copy of the verified compiler inputs."""
    with tempfile.TemporaryDirectory(dir=destination.parent) as tmp:
        stage = Path(tmp)/"sources"
        stage.mkdir()
        for name in ("Run.ps1","wall-pair.json"):
            shutil.copyfile(kit/name,stage/name)
        for name in ("compile-options.json","rebuild.py"):
            shutil.copyfile(FACTORY/name,stage/name)
        shutil.copytree(kit/"Source",stage/"Source")
        members = read(stage/"Source/members.json")
        actual = {p.name:sha(p).upper() for p in (stage/"Source").glob("*.cs")}
        if actual != members:
            raise ValueError("Factory source inventory has changed")
        hook = stage/"Source/PlasterFactory.cs"
        content = hook.read_text(encoding="utf-8-sig")
        anchor = "MountFactoryCloseout();EnableVehiclePlasterContacts();"
        if content.count(anchor)!=1 or "MountRequestedWall(" in content:
            raise ValueError("Factory scene entry changed; update the wall host adapter")
        hook.write_text(content.replace(anchor,"MountFactoryCloseout();MountRequestedWall(args);EnableVehiclePlasterContacts();"),encoding="utf-8")
        for name in ("GeneratedWall.cs","WallLayout.cs"):
            shutil.copyfile(HERE/name,stage/"Source"/name)
        steel_file=stage/"Source/SpecimenFixtures.cs"
        steel_source=steel_file.read_text(encoding="utf-8-sig")
        legacy="(!fence||y[j]==.51f||y[j]==1.54f)"
        if steel_source.count(legacy)!=1:
            raise ValueError("Steel layout integration point changed")
        steel_file.write_text(steel_source.replace(legacy,"WallLayout.HasRail(layout, y[j], "+legacy+")"),encoding="utf-8")
        routing=stage/"Source/GroundLab.cs"
        source=routing.read_text(encoding="utf-8-sig")
        old="if(TryLighthouseFrameContact(collider,point,out hit))return true;"
        if source.count(old)!=1:
            raise ValueError("Steel material contact resolver changed")
        routing.write_text(source.replace(old,old+"\n            var owner=collider.GetComponentInParent<ConcreteWallRuntime>();\n            if(owner && owner.Wall.MaterialFill==Specimen.Fill.Steel && owner.Wall.TryContactStrand(collider,point,out hit))return true;"),encoding="utf-8")
        built = Path(tmp)/"host"
        # The upstream script renames its temporary directory while Windows may
        # still be scanning the DLL. Copy into our private staging area instead.
        rebuild = stage/"rebuild.py"
        source = rebuild.read_text(encoding="utf-8-sig")
        rebuild.write_text(source.replace("staged.rename(output)", "shutil.copytree(staged, output)"), encoding="utf-8")
        command=[sys.executable,str(rebuild),"--kit",str(kit),"--output",str(built)]
        if editor:
            command += ["--editor",editor]
        result=subprocess.run(command,capture_output=True,text=True,errors="replace")
        if result.returncode:
            raise ValueError("Wall host compilation failed: "+" ".join(line for line in result.stdout.splitlines() if "error CS" in line)+result.stderr[-1000:])
        meta=read(built/"kit.json")
        (built/"wall-host.json").write_text(json.dumps({"factory":read(kit/"kit.json")["assembly"],"host":meta["assembly"]}),encoding="utf-8")
        publish_dir(built,destination)


def host(ref, local, cache):
    cache.mkdir(parents=True,exist_ok=True)
    kit,meta=get_kit(ref,local,cache)
    adapter=adapter_id()
    target=cache/("host-"+ref["archiveSHA256"][:20]+"-"+adapter[:16])
    if not target.is_dir():
        index=HERE/"host.json"
        published=read(index) if index.is_file() else {}
        if (published.get("adapter")==adapter and published.get("factory")==meta["assembly"]
                and published.get("archiveSHA256")==ref["archiveSHA256"]
                and os.getenv("MATERIAL_LAB_WALL_FROM_SOURCE")!="1"):
            with tempfile.TemporaryDirectory(dir=cache) as tmp:
                stage=Path(tmp)/"host"
                shutil.copytree(kit,stage,ignore=shutil.ignore_patterns("logs","Source","verification.json"))
                dll=stage/"Player/Managed/Assembly-CSharp.dll"
                bundled = HERE/"Testground1-WallHost.dll"
                if bundled.is_file():
                    shutil.copyfile(bundled, dll)
                else:
                    with online(published["url"]) as stream,dll.open("wb") as dest:
                        shutil.copyfileobj(stream,dest)
                if sha(dll)!=published["host"].lower():
                    raise ValueError("Downloaded wall host does not match the source distribution")
                (stage/"wall-host.json").write_text(json.dumps(published),encoding="utf-8")
                launch_meta=dict(meta,assembly=published["host"],referenceAssembly=meta["assembly"])
                (stage/"kit.json").write_text(json.dumps(launch_meta),encoding="utf-8")
                publish_dir(stage,target)
        else:
            build_host(kit,target,os.environ.get("MATERIAL_LAB_UNITY_EDITOR"))
    lock=read(target/"wall-host.json")
    if lock["factory"]!=meta["assembly"] or sha(target/"Player/Managed/Assembly-CSharp.dll")!=lock["host"].lower():
        raise ValueError("Cached wall host does not match the selected factory")
    return target, meta, lock


def adapter_id():
    h=hashlib.sha256()
    for source in (HERE/"GeneratedWall.cs",HERE/"WallLayout.cs",Path(__file__),FACTORY/"rebuild.py",FACTORY/"compile-options.json"):
        h.update(hashlib.sha256(source.read_text(encoding="utf-8-sig").encode()).digest())
    return h.hexdigest()
