"""Compile the square light's metre recipe. Unity Y up, CadQuery Z up (millimetres)."""
import argparse
import json
from pathlib import Path
from xml.etree import ElementTree as ET


def layout(r):
    if r["units"] != "m" or r["schema"] != "material-lab.lighthouse-design.v1":
        raise ValueError("Unknown lighthouse CAD units or schema")
    m = r["masonry"]
    w, h, t = (m[k] for k in ("width", "height", "thickness"))
    if (w, h, t) != (3.52, 1.959, .23):
        raise ValueError("The S wall must be instantiated at its qualified scale")
    if not (.60 < r["windowWidth"] <= 1.5 and .60 < r["doorWidth"] <= 1.5
            and 1 <= r["sillCourses"] <= 5 and r["shaftHeight"] > 0):
        raise ValueError("Opening or storey dimensions exceed the installed material")
    parts = []
    def add(name, kind, x, y, z, size, yaw=0, paint="", opening=0, courses=0, mobile=True):
        parts.append(dict(id="lighthouse/"+name, material=kind, bottom=[round(v, 6) for v in (x,y,z)],
                          size=[round(v, 6) for v in size], yaw=yaw, paint=paint,
                          openingWidth=opening, sillCourses=courses, mobile=mobile))
    faces = (("south",0,-1,0), ("west",-1,0,90), ("north",0,1,180), ("east",1,0,270))
    radius = (w + t)/2
    lintel = r["lintelHeight"]
    for side, nx, nz, yaw in faces:
        opening = r["windowWidth"] if side == "south" else r["doorWidth"] if side == "west" else 0
        courses = r["sillCourses"] if side == "south" else 0
        add(side+"-wall", "s-wall", nx*radius, 0, nz*radius, (w,h,t), yaw,
            opening=opening, courses=courses,mobile=False)
        name = "south-window-head" if side == "south" else side+"-head"
        add(name, "concrete", nx*radius,h+.001,nz*radius,(w,lintel,t),yaw,"CEC7AB")
    for x in (-1,1):
        for z in (-1,1):
            add(f"foundation-pier-{x}-{z}", "concrete", x*radius,0,z*radius,
                (t,h+lintel,t),paint="AEA898",mobile=False)
    belt_y = h+lintel+.002
    belt_width = w+2*t+.14
    add("lower-cornice","concrete",0,belt_y,0,(belt_width,r["beltHeight"],belt_width),paint="B6AB91")
    shaft_y = belt_y + r["beltHeight"]+.001
    sw, st, sh = r["shaftWidth"], r["shaftWallThickness"], r["shaftHeight"]
    if not (0 < 2*st < sw < belt_width):
        raise ValueError("Upper shaft must fit its cornice and retain a hollow interior")
    for side, nx, nz, yaw in faces:
        add("shaft-"+side,"concrete",nx*(sw-st)/2,shaft_y,nz*(sw-st)/2,
            (sw if nx==0 else sw-2*st,sh,st), yaw, "E3DFCC")
    deck_y=shaft_y+sh+.001
    deck_width=sw+.42
    add("gallery-deck","concrete",0,deck_y,0,(deck_width,r["lanternDeckThickness"],deck_width),paint="696C65")
    lantern_y=deck_y+r["lanternDeckThickness"]+.001
    pw=r["lanternPanelWidth"]
    if pw!=1.16 or r["lanternHeight"]!=1.55:
        raise ValueError("Glass and steel use the full-size Testground pane")
    # A low weather sill surrounds the lantern. Eight steel-framed lights sit over it.
    sill_thickness=.12
    steel_half_depth=.033/2+.008
    sill_radius=pw+steel_half_depth+r["lanternSillClearance"]+sill_thickness/2
    if sill_radius+sill_thickness/2>=deck_width/2 or r["lanternSillClearance"]<=0:
        raise ValueError("Lantern sill must clear the steel and rest entirely on the gallery")
    for side,nx,nz,yaw in faces:
        add("lantern-sill-"+side,"concrete",nx*sill_radius,lantern_y,nz*sill_radius,
            (2*pw,.53,sill_thickness),yaw,"804B43")
        for i,offset in enumerate((-.5*pw,.5*pw)):
            x=nx*pw+(offset if nx==0 else 0)
            z=nz*pw+(offset if nz==0 else 0)
            add(f"light-{side}-{i+1}","steel-glass",x,lantern_y,z,(pw,1.55,.009),yaw,"28605A")
    # Roof weight has four real posts. Panes carry no roof weight.
    for x in (-1,1):
        for z in (-1,1):
            add(f"lantern-post-{x}-{z}", "concrete", x*(pw+.125),lantern_y,z*(pw+.125),
                (.23,r["lanternHeight"],.23),paint="4D645C")
    roof_y=lantern_y+r["lanternHeight"]+.001
    for i,(width,depth) in enumerate(((2*pw+.69,.16),(2.26,.15),(1.73,.14),(1.09,.13),(.50,.16))):
        add(f"lantern-roof-{i+1}","concrete",0,roof_y,0,(width,depth,width),paint="95564B")
        roof_y+=depth+.001
    add("lamp-base","concrete",0,lantern_y,0,(.53,.64,.53),paint="606760")
    add("lamp","concrete",0,lantern_y+.641,0,(.41,.46,.41),paint="FFD99A")
    return dict(schema="material-lab.lighthouse-parts.v1",units="m",origin=r["origin"],
                reference=r["reference"],parts=parts)


def draw_section(plan, path):
    root=ET.Element("svg",xmlns="http://www.w3.org/2000/svg",viewBox="0 0 840 700")
    def node(kind, **kw):
        return ET.SubElement(root,kind,{k.replace("_","-"):str(v) for k,v in kw.items()})
    def text(x,y,label,size=15,color="#34474b"):
        el=node("text",x=x,y=y,fill=color,font_family="Segoe UI,Microsoft YaHei,sans-serif",font_size=size)
        el.text=label
    node("rect",x="0",y="0",width="840",height="700",fill="#f7f4e9")
    text(36,45,"灯塔 · 南窗至北墙纵剖面",27)
    text(36,76,"以 Derby Wharf Light 方身与灯室为参考。尺寸为本试场的设计值。")
    base_y,scale,cx=640,77,285
    def rect(x,y,w,h,fill):
        node("rect", x=cx+x*scale, y=base_y-(y+h)*scale,width=w*scale,height=h*scale,
             fill=fill, stroke="#435452",stroke_width=".7")
    for part in plan["parts"]:
        x,y,z=part["bottom"]
        w,h,d=part["size"]
        if abs(part["yaw"])%180==90: w,d=d,w
        if abs(x)>w/2+.0001:continue
        if part["material"]=="s-wall":
            if part["openingWidth"]>0:h=.245*part["sillCourses"]
            if h:rect(z-d/2,y,d,h,"#b77a60")
        elif part["material"]=="steel-glass":
            rect(z-.011,y+.55,.022,.80,"#94c8c6")
        else:
            rect(z-d/2,y,d,h,"#"+part["paint"])
    node("line",x1="50",y1=str(base_y),x2="490",y2=str(base_y),stroke="#3a5552",stroke_width="2")
    parts={p["id"].split("/")[-1]:p for p in plan["parts"]}
    for part_id,label in (("lantern-roof-5","灯室顶"),("gallery-deck","灯室承台"),
                          ("lower-cornice","层间承台"),("south-window-head","南窗过梁")):
        p=parts[part_id]
        elevation=p["bottom"][1]+p["size"][1]
        line_y=base_y-elevation*scale
        node("line",x1="460",x2="530",y1=str(line_y),y2=str(line_y),stroke="#767f76",stroke_width="1")
        text(540,line_y+5,f"{elevation:.2f} m   {label}")
    window=parts["south-wall"];door=parts["west-wall"]
    text(510,567,f"南窗净宽 {window['openingWidth']:.2f} m，窗台 {window['sillCourses']} 皮砖。")
    text(510,597,f"西门在剖面之外，净宽 {door['openingWidth']:.2f} m。")
    text(150,673,"南 · 窗",14);text(382,673,"北",14)
    path.write_bytes(ET.tostring(root,encoding="utf-8",xml_declaration=True))


def export_step(plan,out):
    import cadquery as cq
    assembly=cq.Assembly(name="Testground-Lighthouse")
    solid_count=0
    envelope_volume=0
    for p in plan["parts"]:
        w,h,d=[v*1000 for v in p["size"]]
        x,y,z=[v*1000 for v in p["bottom"]]
        body=cq.Solid.makeBox(w,d,h,cq.Vector(-w/2,-d/2,0))
        if p["openingWidth"]:
            opening=p["openingWidth"]*1000
            sill=p["sillCourses"]*245
            body=body.cut(cq.Solid.makeBox(opening,d+2,h-sill+1,cq.Vector(-opening/2,-d/2-1,sill)))
        if p["material"]=="steel-glass":
            body=cq.Solid.makeBox(w,d,800,cq.Vector(-w/2,-d/2,550))
        body=body.rotate((0,0,0),(0,0,1),-p["yaw"]).translate((x,z,y))
        assembly.add(body,name=p["id"].replace("/","-"))
        solid_count+=len(body.Solids())
        envelope_volume+=body.Volume()
    assembly.save(str(out/"lighthouse.step"))
    restored=cq.importers.importStep(str(out/"lighthouse.step")).solids().vals()
    actual_volume=sum(s.Volume() for s in restored)
    if len(restored)!=solid_count or not all(s.isValid() for s in restored) or abs(actual_volume-envelope_volume)>1:
        raise ValueError("Invalid STEP envelope readback")
    receipt=dict(parts=len(plan["parts"]),solids=solid_count,envelopeM3=actual_volume*1e-9,
                 volumeDifferenceMm3=actual_volume-envelope_volume,units="mm",passed=True)
    (out/"cad-readback.json").write_text(json.dumps(receipt,indent=2)+"\n",encoding="utf-8")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--recipe",type=Path,default=Path(__file__).with_name("recipe.json"))
    parser.add_argument("--out",type=Path,required=True)
    parser.add_argument("--step",action="store_true")
    args=parser.parse_args()
    args.out.mkdir(parents=True,exist_ok=True)
    plan=layout(json.loads(args.recipe.read_text(encoding="utf-8")))
    (args.out/"lighthouse.json").write_text(json.dumps(plan,indent=2)+"\n",encoding="utf-8")
    draw_section(plan,args.out/"section.svg")
    if args.step:export_step(plan,args.out)
