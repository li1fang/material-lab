"""Expand a small arrangement of independent wall sections into local placements."""
import math
import re

SCENE = "material-lab.wall-layout/v1"
LOCK = "material-lab.wall-lock/v1"
STEEL = ("bare-steel", "fence")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def num(value, lo, hi, label):
    require(type(value) in (float, int) and math.isfinite(value) and lo <= value <= hi, label)
    return value


def vector(value, bounds, label):
    require(isinstance(value, list) and len(value) == len(bounds), label)
    return [num(v, *bound, label) for v, bound in zip(value, bounds)]


def points(values, lo, hi, minimum):
    require(isinstance(values, list) and minimum <= len(values) <= 40, "Invalid steel coordinate count")
    for v in values:
        num(v, lo, hi, "steel coordinate out of range")
    require(all(b-a >= .05 for a,b in zip(values,values[1:])), "Steel coordinates must increase by at least 0.05 m")
    return values


def expand(recipe):
    require({"schema","id","parts"} <= set(recipe) <= {"schema","id","parts","testPassage"} and recipe["schema"] == SCENE, "Invalid wall layout")
    require(type(recipe.get("testPassage",False)) is bool, "testPassage must be boolean")
    identifier = r"[A-Za-z][A-Za-z0-9_-]{0,47}"
    require(isinstance(recipe["id"],str) and re.fullmatch(identifier,recipe["id"]), "Invalid layout ID")
    parts = recipe["parts"]
    require(isinstance(parts,list) and 1 <= len(parts) <= 64, "Expected 1–64 wall parts")
    if recipe.get("testPassage"):
        require(isinstance(parts[0],dict) and parts[0].get("core") in (*STEEL,"s-brick"), "Passage probe expects a steel or S wall first")
    expanded, ids = [], set()
    for part in parts:
        require(isinstance(part,dict), "Expected wall part")
        core, name = part.get("core"), part.get("id")
        require(isinstance(name,str) and re.fullmatch(identifier,name) and name not in ids,"Invalid or repeated part ID")
        ids.add(name)
        allowed = {"id","core","at","yaw"}
        at = vector(part.get("at",[0,0,0]),[(-1000,1000),(-100,100),(-1000,1000)],"Invalid bottom centre")
        yaw = num(part.get("yaw",0),-360,360,"Invalid yaw")
        common = dict(id=name,core=core,at=at,yaw=yaw)
        if core in STEEL:
            allowed |= {"columns","rails","heightM","widthM","spacingM"}
            require(at[1] == 0, "Steel feet require local ground level")
            require("columns" not in part or not ({"widthM","spacingM"} & part.keys()), "Use columns or width/spacing")
            if part.keys() & {"columns","rails","heightM","widthM","spacingM"}:
                height=num(part.get("heightM",1.88),.5,3.2,"Invalid height")
                width=num(part.get("widthM",3.52),.5,5,"Invalid width")
                spacing=num(part.get("spacingM",.30),.12,2,"Invalid spacing")
                n=math.ceil(width/spacing)
                columns=points(part.get("columns",[width*(i/n-.5) for i in range(n+1)]),-2.5,2.5,2)
                rails=points(part.get("rails",[round(height*.27,5),round(height*.82,5)]),.04,height-.04,1)
                # Retain intermediate bend nodes even between widely spaced rails.
                edges=[0,*rails,height]
                rows=[a+(b-a)*i/math.ceil((b-a)/.23) for a,b in zip(edges,edges[1:]) for i in range(math.ceil((b-a)/.23))]+[height]
                common.update(columns=columns,rows=rows,rails=rails)
        elif core in ("concrete","corner-post","reinforced-concrete"):
            if "sections" in part:
                allowed |= {"sections","heightM","align"}
                require(core!="corner-post","Post cannot have sections")
                sections=part["sections"]
                require(isinstance(sections,list) and 1<=len(sections)<=16,"Invalid wall section count")
                dims=[vector(pair,[(.3,5),(.15,.6)],"Expected [length, depth]") for pair in sections]
                height=num(part.get("heightM",2),1,3.2,"Invalid wall height")
                align=part.get("align","center")
                require(align in ("front","back","center"),"Invalid alignment")
                station=-sum(length for length,_ in dims)/2
                angle=math.radians(yaw)
                for i,(length,depth) in enumerate(dims):
                    x=station+length/2
                    z={"front":depth/2,"back":-depth/2,"center":0}[align]
                    pos=[at[0]+math.cos(angle)*x+math.sin(angle)*z,at[1],at[2]-math.sin(angle)*x+math.cos(angle)*z]
                    expanded.append(dict(common,id=f"{name}/{i+1}",at=pos,sizeM=[length,height,depth]))
                    station+=length
                common=None
            else:
                allowed.add("sizeM")
                common["sizeM"]=vector(part.get("sizeM",[.4,2,.4] if core=="corner-post" else [3.52,1.959,.23]),[(.25,5),(1,3.2),(.15,.6)],"Invalid concrete dimensions")
        else:
            require(core=="s-brick","Unknown wall section material")
        require(not (set(part)-allowed), f"{name}: unsupported fields {sorted(set(part)-allowed)}")
        if common:
            expanded.append(common)
    require(len(expanded)<=64,"Maximum 64 expanded wall sections")
    return expanded
def layout_schema():
    number = {"type":"number"}
    position = {"type":"array","items":number,"minItems":3,"maxItems":3}
    coords = {"type":"array","items":number,"maxItems":40}
    part = {"type":"object","required":["id","core"],"additionalProperties":False,
            "properties":{"id":{"type":"string","pattern":"^[A-Za-z][A-Za-z0-9_-]{0,47}$"},
                          "core":{"enum":["bare-steel","fence","s-brick","concrete","reinforced-concrete","corner-post"]},
                          "at":position,"yaw":number,"columns":coords,"rails":coords,"widthM":number,
                          "spacingM":number,"heightM":number,"sizeM":position,
                          "align":{"enum":["front","center","back"]},
                          "sections":{"type":"array","minItems":1,"maxItems":16,
                                      "items":{"type":"array","minItems":2,"maxItems":2,"items":number}}}}
    return {"type":"object","required":["schema","id","parts"],"additionalProperties":False,
            "description":"Use validate for material-specific limits and combinations. Units: metres; yaw: degrees.",
            "properties":{"schema":{"const":SCENE},"id":part["properties"]["id"],"testPassage":{"type":"boolean"},
                          "parts":{"type":"array","items":part,"minItems":1,"maxItems":64}}}
