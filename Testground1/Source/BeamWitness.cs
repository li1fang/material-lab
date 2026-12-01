using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        // Independent witness: intersect the rendered triangles at a measured chip exit.
        // This query does not consult the adhesion samples or a patch's detached flag.
        static bool CoversExit(BeamSheet sheet,Transform wall,Vector3 exit){
            var origin=wall.TransformPoint(exit+Vector3.back*.07f);
            var direction=wall.forward;
            return RenderedCover(sheet.VisibleMeshes(),new Ray(origin,direction),.092f);
        }
        static bool RenderedCover(IEnumerable<MeshFilter> filters,Ray ray,float distance){
            foreach(var mf in filters){
                if(!mf.GetComponent<Renderer>().bounds.IntersectRay(ray,out float near)||near>distance)continue;
                var mesh=mf.sharedMesh;var verts=mesh.vertices;var indices=mesh.triangles;
                var local=mf.transform.worldToLocalMatrix;
                var o=local.MultiplyPoint3x4(ray.origin);var d=local.MultiplyVector(ray.direction);
                for(int i=0;i<indices.Length;i+=3){
                    var a=verts[indices[i]];var e1=verts[indices[i+1]]-a;var e2=verts[indices[i+2]]-a;
                    var p=Vector3.Cross(d,e2);float det=Vector3.Dot(e1,p);
                    if(Mathf.Abs(det)<1e-9f)continue;
                    var s=o-a;float u=Vector3.Dot(s,p)/det;if(u<0||u>1)continue;
                    var q=Vector3.Cross(s,e1);float v=Vector3.Dot(d,q)/det;if(v<0||u+v>1)continue;
                    float t=Vector3.Dot(e2,q)/det;if(t>=0&&t<=distance)return true;
                }
            }
            return false;
        }
        IEnumerator ExerciseBeam(){
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(villageOutput);
            var h=village.Single();var cap=headers["front-s"];var sheet=beamSheets[cap.Wall];
            var history=new List<object>();var idle=new List<double>();var active=new List<double>();
            int frames=0;
            var previous=new Dictionary<int,Vector3>();var exit=new Dictionary<int,Vector3>();
            float plane=-facade.wallDepth/2-.012f;
            void Observe(){
                foreach(var p in cap.Wall.Pieces){
                    if(!p.Chip || exit.ContainsKey(p.Id))continue;
                    var now=cap.transform.InverseTransformPoint(p.Chip.position);
                    if(!previous.TryGetValue(p.Id,out var last))last=cap.transform.InverseTransformPoint(p.ChipStart);
                    if(last.z>=plane && now.z<plane)exit[p.Id]=Vector3.LerpUnclamped(last,now,(plane-last.z)/(now.z-last.z));
                    previous[p.Id]=now;
                }
            }
            void Advance(int n,List<double> samples){
                accessStepping=true;
                try{for(int i=0;i<n;i++){FixedUpdate();frames++;samples.Add(sheet.LastMs);Observe();}}
                finally{accessStepping=false;}
            }
            void Camera(){
                var target=cap.transform.TransformPoint(new Vector3(.30f,.17f,0));
                var pos=cap.transform.TransformPoint(new Vector3(.58f,.50f,-1.87f));
                eye.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(target-pos));
            }
            double P95(List<double> v)=>v.OrderBy(x=>x).ElementAt((int)Math.Ceiling(v.Count*.95)-1);
            Advance(64,idle);
            int fresh=sheet.Attached;
            Camera();yield return new WaitForEndOfFrame();SaveHouseFrame("beam-before");
            // Same original window-side light tap as the approved house.
            AimAction(new Ray(h.Front.transform.TransformPoint(new Vector3(-1.5f,1.31f,-.78f)),h.Front.transform.forward),1,0);
            Advance(30,idle);int light=finish.Count(t=>t.mesh.name.StartsWith("front-s/face/",StringComparison.Ordinal)&&t.release>=0);
            var schedule=new[]{new Vector2(.49f,.29f),new Vector2(.61f,.28f),new Vector2(.68f,.26f),new Vector2(-.42f,.18f)};
            int shot=0;
            foreach(var pos in schedule){
                var ray=new Ray(cap.transform.TransformPoint(new Vector3(pos.x,pos.y,-.8f)),cap.transform.forward);
                AimAction(ray,8,0);Advance(5,active);
                Camera();yield return new WaitForEndOfFrame();SaveHouseFrame("beam-hit-"+(++shot));
                Advance(22,active);
                history.Add(new{shot,x=pos.x,y=pos.y,power=8,tick=frames,struck=sheet.struck.ToArray(),
                    chips=cap.Wall.Pieces.Where(p=>p.Chip).Select(p=>p.Id).ToArray(),sheet.Exits,sheet.Blocked,sheet.Attached,sheet.Torn,sheet.Extended});
            }
            Advance(40,active);Camera();yield return new WaitForEndOfFrame();SaveHouseFrame("beam-rest");
            var chipExit=exit.OrderBy(pair=>pair.Key).Select(pair=>new{id=pair.Key,x=pair.Value.x,y=pair.Value.y,
                covered=CoversExit(sheet,cap.transform,pair.Value)}).ToArray();
            var result=new{mode=beamMode,light,fresh,history,chipExit,sheet.Exits,sheet.Blocked,sheet.Attached,sheet.MultiHost,
                sheet.Torn,sheet.Extended,sheet.PartialPeak,exitSources=sheet.exitSources.OrderBy(x=>x).ToArray(),idleP95=P95(idle),activeP95=P95(active),frames};
            File.WriteAllText(Path.Combine(villageOutput,"beam.json"),JsonConvert.SerializeObject(result,Formatting.Indented));
            HouseRequire(light==1 && fresh==sheet.Total && sheet.Exits>0 && sheet.StrikeCount>=2 && sheet.Attached>0 &&
                (beamMode=="legacy"?sheet.Blocked>0:sheet.Blocked==0 && sheet.Attached<fresh) &&
                chipExit.Length>=2 && (beamMode=="legacy"?chipExit.Any(e=>e.covered):chipExit.All(e=>!e.covered)) &&
                (beamMode!="cracks" || sheet.Torn>=2 && sheet.Extended>=1),"Lintel criteria failed; see beam.json");
            File.WriteAllText(Path.Combine(villageOutput,"witness.json"),"{\"passed\":true}");
            Application.Quit(0);
        }
    }
}

