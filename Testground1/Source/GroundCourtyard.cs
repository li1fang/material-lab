using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class YardPart {public string id,role,material; public float x,z,width,depth,bottom,height;}
        [Serializable] sealed class YardGate {public string id; public float x,z,clear; public bool acrossX;}
        [Serializable] sealed class YardPlan {public string units,axis; public YardPart[] parts; public YardGate[] gates; public float[] spawn,vehicle,flag;}
        [Serializable] sealed class GateRead { public string id,leftPart,rightPart; public float clearance,footTravel; public bool passed; }
        [Serializable] sealed class YardRead {
            public bool passed,roofVisibleBlocked,roofHiddenBlocked,roofRestored,insideReached;
            public float capsuleWidth,capsuleHeight,carWidth,carLength,settledRoofDrift;
            public int components,carRenderers;
            public string carVersion,error;
            public List<GateRead> gates=new();
        }
        bool yardMode,yardProof,yardOverview,yardHideRoof;
        YardPlan yardPlan;
        Vector2 yardMove;
        readonly List<ConcreteWallRuntime> yardRoof=new();
        readonly Dictionary<Collider,string> yardOwners=new();

        static Vector3 YardPoint(float[] point)=>new Vector3(point[0],.04f,point[1]);

        void EnterCourtyard(string recipe,string[] args){
            yardMode=true;
            int check=Array.IndexOf(args,"--verify-courtyard");
            yardProof=check>=0;
            var report=new YardRead();
            try{
                yardPlan=JsonUtility.FromJson<YardPlan>(File.ReadAllText(recipe));
                if(yardPlan.axis!="unity-y-up"||yardPlan.units!="m"||
                    yardPlan.parts.Select(p=>p.id).Distinct().Count()!=yardPlan.parts.Length)
                    throw new InvalidDataException("Invalid courtyard schedule");
                foreach(var p in yardPlan.parts){
                    var centre=new Vector3(p.x,p.bottom+p.height*.5f,p.z);
                    var size=new Vector3(p.width,p.height,p.depth);
                    if(p.role=="terrain"){
                        Shape(PrimitiveType.Cube,centre,size,Paint("809379"),true).name=p.id;
                        continue;
                    }
                    var runtime=new GameObject(p.id).AddComponent<ConcreteWallRuntime>();
                    bool roof=p.role=="roof",turned=p.depth>p.width;
                    var rotation=roof?Quaternion.Euler(90,0,0):Quaternion.Euler(0,turned?90:0,0);
                    var dims=roof?new Vector3(p.width,p.depth,p.height):turned?new Vector3(p.depth,p.height,p.width):size;
                    runtime.Mount(centre-rotation*Vector3.up*dims.y*.5f,rotation,0,shader,
                        p.material=="reinforced"?Specimen.Fill.Reinforced:p.material=="concrete"?Specimen.Fill.Concrete:
                        throw new InvalidDataException(p.id),concreteDimensions:dims);
                    foreach(var c in runtime.Targets.Keys)yardOwners.Add(c,p.id);
                    if(roof){yardRoof.Add(runtime);runtime.Wall.ReleaseWholeConcretePanel();}
                }
                var ground=yardPlan.parts.Single(p=>p.role=="terrain");
                walker=new GroundWalker(shader,YardPoint(yardPlan.spawn));
                walker.WalkingBounds=new Rect(ground.x-ground.width/2+.32f,ground.z-ground.depth/2+.32f,ground.width-.64f,ground.depth-.64f);
                vehicle=new GroundVehicle(shader,c=>{},()=>{},(h,d)=>{});
                vehicle.ResetAt(YardPoint(yardPlan.vehicle)-Vector3.up*.04f,0);
                vehicle.Driving=false;
                Shape(PrimitiveType.Cylinder,YardPoint(yardPlan.flag),new Vector3(.65f,.025f,.65f),accentPaint,false).name="Flag position";
                Physics.SyncTransforms();
                FollowYardCamera();
                if(yardProof){
                    report.components=yardPlan.parts.Length;
                    report.carWidth=vehicle.ChassisCollider.bounds.size.x;
                    report.carLength=vehicle.ChassisCollider.bounds.size.z;
                    report.carVersion=vehicle.Version;report.carRenderers=vehicle.Renderers;
                    report.capsuleWidth=walker.Capsule.radius*2;report.capsuleHeight=walker.Capsule.height;
                    previousSimulationMode=Physics.simulationMode;Physics.simulationMode=SimulationMode.Script;ownsMasonryPhysics=true;
                    var start=yardRoof.Select(r=>r.Wall.Pieces[0].Group.position.y).ToArray();
                    for(int i=0;i<60;i++)ConcreteContactPhysics.Step(.02f);
                    report.settledRoofDrift=yardRoof.Select((r,i)=>Mathf.Abs(start[i]-r.Wall.Pieces[0].Group.position.y)).Max();
                    foreach(var g in yardPlan.gates)report.gates.Add(MeasureGate(g));
                    bool RoofHit()=>Physics.Raycast(YardPoint(yardPlan.flag)+Vector3.up*.7f,Vector3.up,out var hit,4)&&
                        yardOwners.TryGetValue(hit.collider,out var id)&&yardRoof.Any(r=>r.name==id);
                    report.roofVisibleBlocked=RoofHit();SetRoofHidden(true);
                    report.roofHiddenBlocked=RoofHit()&&yardRoof.All(r=>r.GetComponentsInChildren<Renderer>().All(m=>!m.enabled));
                    SetRoofHidden(false);report.roofRestored=yardRoof.All(r=>r.GetComponentsInChildren<Renderer>().All(m=>m.enabled));
                    report.insideReached=Vector2.Distance(new Vector2(walker.Foot.x,walker.Foot.z),new Vector2(yardPlan.flag[0],yardPlan.flag[1]))<1;
                    report.passed=report.gates.All(g=>g.passed)&&report.roofVisibleBlocked&&report.roofHiddenBlocked&&report.roofRestored&&report.insideReached&&report.settledRoofDrift<.10f;
                }
                Debug.Log("COURTYARD_READY");
            }catch(Exception e){if(!yardProof)throw;report.error=e.ToString();}
            if(yardProof){File.WriteAllText(args[check+1],JsonUtility.ToJson(report,true));Application.Quit(report.passed?0:1);}
        }
        GateRead MeasureGate(YardGate g){
            var at=new Vector3(g.x,.9f,g.z);
            var across=g.acrossX?Vector3.right:Vector3.forward;
            var forward=g.acrossX?Vector3.forward:(g.id=="east"?Vector3.left:Vector3.right);
            var row=new GateRead{id=g.id};
            if(!Physics.Raycast(at,-across,out var l,9)||!Physics.Raycast(at,across,out var r,9)||
                !yardOwners.TryGetValue(l.collider,out row.leftPart)||!yardOwners.TryGetValue(r.collider,out row.rightPart))return row;
            row.clearance=l.distance+r.distance;
            var begin=new Vector3(g.x,.04f,g.z)-forward*2;
            walker.Warp(begin);yardMove=new Vector2(forward.x,forward.z);
            for(int i=0;i<25;i++)WalkYard(.04f);
            row.footTravel=Vector3.Dot(walker.Foot-begin,forward);
            row.passed=Mathf.Abs(row.clearance-g.clear)<.015f&&row.footTravel>4;
            return row;
        }
        void SetRoofHidden(bool hidden){
            yardHideRoof=hidden;
            foreach(var roof in yardRoof)foreach(var r in roof.GetComponentsInChildren<Renderer>())r.enabled=!hidden;
        }
        void WalkYard(float seconds){walker.Input(yardMove,false);walker.Advance(seconds,r=>r.origin+r.direction,(r,p,a)=>{});}
        void FollowYardCamera(){
            var target=yardOverview?new Vector3(18,0,25.5f):walker.Foot;
            eye.transform.position=target+(yardOverview?new Vector3(0,66,-37):new Vector3(0,9,-7.5f));
            eye.transform.LookAt(target);
        }
        void CourtyardInput(){
            if(yardProof)return;
            yardMove=new Vector2(Input.GetAxisRaw("Horizontal"),Input.GetAxisRaw("Vertical"));
            if(Input.GetKeyDown(KeyCode.H))SetRoofHidden(!yardHideRoof);
            if(Input.GetKeyDown(KeyCode.Tab))yardOverview=!yardOverview;
            FollowYardCamera();
        }
    }
}
