"""Author one playable wall from Testground 1. All commands write JSON to stdout."""
import argparse
import json
import math
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import uuid

from provider import HERE, host, resolve


def number(low,high):
    return {"type":"number","minimum":low,"maximum":high}


def fields(items,required):
    return {"type":"object","properties":items,"required":required,"additionalProperties":False}


schema_id="material-lab.wall/v1"
common={"schema":{"const":schema_id},"id":{"type":"string","pattern":"^[a-zA-Z][a-zA-Z0-9_-]{0,47}$"}}
skin={"anyOf":[{"const":0},number(.025,.08)]}
back=fields({"gapM":number(0,.5)},["gapM"])
opening=fields({"widthM":{"type":"number","exclusiveMinimum":.6,"maximum":1.5},
                "centerM":number(-1.15,1.15),"sillCourses":{"type":"integer","minimum":0,"maximum":5},
                "lintelHeightM":number(.20,.35)},
               ["widthM","sillCourses"])
dimensions={"type":"array","minItems":3,"maxItems":3,"prefixItems":[number(1,5),number(1,3.2),number(.15,.6)]}
required=["schema","id","core"]
variants=[
    fields(dict(common,core={"const":"s-brick"},backing=back,plasterM=skin),required),
    fields(dict(common,core={"const":"s-brick"},backing=back,opening=opening),required+["opening"]),
    fields(dict(common,core={"enum":["concrete","reinforced-concrete"]},plasterM=skin,sizeM=dimensions),required)]
schema={"$schema":"https://json-schema.org/draft/2020-12/schema","title":"Material Lab wall, metres","oneOf":variants,
        "description":"S opening also requires abs(centerM) + widthM/2 < 1.46 m. S module retains its factory dimensions."}
examples=[
    dict(schema=schema_id,id="brick-window",core="s-brick",opening={"widthM":1.2,"centerM":.18,"sillCourses":3,"lintelHeightM":.25}),
    dict(schema=schema_id,id="plastered-pair",core="s-brick",plasterM=.054,backing={"gapM":.30}),
    dict(schema=schema_id,id="reinforced",core="reinforced-concrete",sizeM=[4,2.3,.30],plasterM=.04)]


def check(value, rule, path):
    def fail(reason):
        raise ValueError(f"{path}: {reason}")
    if "anyOf" in rule:
        for choice in rule["anyOf"]:
            try:
                check(value,choice,path)
                return
            except ValueError:
                pass
        fail("expected zero or a supported plaster thickness 0.025–0.08 m")
    if "const" in rule and (value!=rule["const"] or type(value) is bool):
        fail(f"expected {rule['const']!r}")
    if "enum" in rule and value not in rule["enum"]:
        fail("unknown material")
    kind=rule.get("type")
    if kind=="object":
        if not isinstance(value,dict):
            fail("expected object")
        for name in rule["required"]:
            if name not in value:
                fail("missing "+name)
        for name,item in value.items():
            if name not in rule["properties"]:
                fail("unsupported property "+name)
            check(item,rule["properties"][name],path+"."+name)
    elif kind=="array":
        if not isinstance(value,list) or len(value)!=len(rule["prefixItems"]):
            fail("expected [width, height, depth] in metres")
        for i,(v,r) in enumerate(zip(value,rule["prefixItems"])):
            check(v,r,f"{path}[{i}]")
    elif kind=="string":
        if not isinstance(value,str) or not re.fullmatch(rule["pattern"],value):
            fail("expected a short ASCII identifier starting with a letter")
    elif kind in ("number","integer"):
        if type(value) not in (float,int) or not math.isfinite(value) or (kind=="integer" and value!=int(value)):
            fail(f"expected finite {kind}")
        if value<rule.get("minimum",-math.inf) or value>rule.get("maximum",math.inf) or value<=rule.get("exclusiveMinimum",-math.inf):
            fail("out of supported range")


def validate(wall):
    if not isinstance(wall,dict):
        raise ValueError("wall: expected an object")
    if wall.get("core")=="s-brick":
        variant=variants[1 if "opening" in wall else 0]
    else:
        variant=variants[2]
    check(wall,variant,"wall")
    if "opening" in wall:
        op=wall["opening"]
        if abs(op.get("centerM",0))+op["widthM"]/2>=1.46:
            raise ValueError("wall.opening: insufficient masonry beside this opening")
    return wall


def unique(items):
    result={}
    for key,value in items:
        if key in result:
            raise ValueError("Duplicate JSON key: "+key)
        result[key]=value
    return result


def write(path,obj):
    path.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.NamedTemporaryFile(mode="w",encoding="utf-8",dir=path.parent,delete=False) as f:
        try:
            json.dump(obj,f,ensure_ascii=False,indent=2,allow_nan=False)
            f.write("\n")
        except BaseException:
            f.close()
            Path(f.name).unlink(missing_ok=True)
            raise
    os.replace(f.name,path)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    sub=parser.add_subparsers(dest="command",required=True)
    sub.add_parser("schema")
    for command in ("catalog","generate","validate","verify","play"):
        p=sub.add_parser(command)
        if command!="validate":
            p.add_argument("--channel",default=os.getenv("MATERIAL_LAB_CHANNEL"),help="Local Testground 1 current certificate; default is the public stable channel")
        if command!="catalog":
            p.add_argument("input",help="JSON path, or - for stdin")
        if command=="generate":
            p.add_argument("-o","--output",type=Path,required=True)
        if command in ("verify","play"):
            p.add_argument("--cache",default=os.getenv("MATERIAL_LAB_WALL_CACHE"),type=Path)
    a=parser.parse_args()
    if a.command=="schema":
        return schema
    if a.command!="catalog":
        raw=sys.stdin.read() if a.input=="-" else Path(a.input).read_text(encoding="utf-8-sig")
        data=json.loads(raw,object_pairs_hook=unique)
        if isinstance(data,dict) and data.get("schema")=="material-lab.wall-instance/v1":
            data=data.get("wall")
        wall=validate(data)
        if a.command=="validate":
            return {"valid":True,"id":wall["id"]}
    ref,local=resolve(a.channel)
    if a.command=="catalog":
        return {"materialSource":"testground-1/current","resolved":ref,"unit":"m","cores":["s-brick","concrete","reinforced-concrete"],
                "options":["S door or sill opening","plain concrete backing","bonded front plaster","concrete dimensions"],
                "examples":examples}
    if a.command=="generate":
        product={"schema":"material-lab.wall-instance/v1","materialSource":"testground-1/current","generatedAgainst":ref,"wall":wall}
        write(a.output,product)
        return {"path":str(a.output.resolve()),**product}
    if os.name!="nt":
        raise ValueError("Unity play and verify require Windows")
    default_cache=local.parents[2]/"wall-generator/cache" if local else Path(os.environ["LOCALAPPDATA"])/"MaterialLab/WallGenerator"
    cache=(a.cache or default_cache).resolve()
    player,meta,lock=host(ref,local,cache)
    run=cache/"runs"/uuid.uuid4().hex
    design=run/"wall.json"
    write(design,wall)
    result=subprocess.run(["powershell.exe","-NoProfile","-ExecutionPolicy","Bypass","-File",str(HERE/"Play.ps1"),
                           "-HostDir",str(player),"-Recipe",str(design),"-Build",meta["build"],"-Mode",a.command],
                          capture_output=True,text=True,encoding="utf-8",errors="replace")
    if result.returncode:
        raise ValueError(f"Unity rejected the wall. Log: {run/'player.log'}; "+(result.stderr or result.stdout)[-1200:])
    info={"id":wall["id"],"factoryBuild":meta["build"],"factorySHA256":lock["factory"],"hostSHA256":lock["host"],"run":str(run)}
    if a.command=="verify":
        info["measurement"]=json.loads((run/"witness.json").read_text(encoding="utf-8-sig"))
        if not info["measurement"]["passed"] or info["measurement"]["id"]!=wall["id"]:
            raise ValueError(f"Wall acceptance failed: {run}")
    return info


if __name__=="__main__":
    try:
        print(json.dumps(main(),ensure_ascii=True,allow_nan=False))
    except (OSError,ValueError,KeyError,TypeError,OverflowError,subprocess.SubprocessError) as error:
        print(json.dumps({"error":str(error)},ensure_ascii=True),file=sys.stderr)
        sys.exit(1)
