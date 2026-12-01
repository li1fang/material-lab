using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using MaterialDestruction.Campus;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DormPlay
{
    // Consume parts from a validated wall lock. The origin is the layout's ground datum.
    public static class WallLayout
    {
        static readonly ConditionalWeakTable<Specimen.SteelLayout, HashSet<float>> rails = new();
        internal static bool HasRail(Specimen.SteelLayout layout,float y,bool fallback) =>
            layout!=null && rails.TryGetValue(layout,out var selected) ? selected.Contains(y) : fallback;

        public static ConcreteWallRuntime Mount(JObject part, Transform parent, Vector3 origin,
            Quaternion rotation, int layer, Shader shader)
        {
            string id=(string)part["id"],core=(string)part["core"];
            var pos=part["at"].ToObject<float[]>();
            var at=origin+rotation*new Vector3(pos[0],pos[1],pos[2]);
            var facing=rotation*Quaternion.Euler(0,(float)part["yaw"],0);
            var obj=new GameObject(id);
            obj.transform.SetParent(parent,false);
            var runtime=obj.AddComponent<ConcreteWallRuntime>();
            try {
                if(core=="fence" || core=="bare-steel"){
                    if(pos[1]!=0)throw new ArgumentException("Raised steel needs actual supports");
                    Specimen.SteelLayout grid=null;
                    if(part["columns"]!=null){
                        grid=new Specimen.SteelLayout(part["columns"].ToObject<float[]>(),part["rows"].ToObject<float[]>());
                        rails.Add(grid,new HashSet<float>(part["rails"].ToObject<float[]>()));
                    }
                    runtime.Mount(at,facing,layer,shader,Specimen.Fill.Steel,fence:core=="fence",steelLayout:grid);
                    Physics.SyncTransforms();
                    foreach(var foot in runtime.Wall.Pieces.Where(node=>node.Foot>0)){
                        var sole=runtime.transform.TransformPoint(foot.Rest);
                        bool grounded=Physics.RaycastAll(sole+Vector3.up*.035f,Vector3.down,.07f)
                            .Any(h=>!h.collider.isTrigger && !h.collider.attachedRigidbody &&
                                !h.collider.GetComponentInParent<ConcreteWallRuntime>() && h.normal.y>.95f);
                        if(!grounded)throw new ArgumentException(id+": steel foot lacks permanent ground");
                    }
                    runtime.Wall.AdmitBareRodShotColliders();
                    runtime.Wall.UseLooseRodResistance=true;
                    runtime.Wall.RebarFloorY=at.y;
                }else if(core=="s-brick"){
                    runtime.Mount(at,facing,layer,shader,Specimen.Fill.Masonry,new CampusKit(),Specimen.MasonryForm.SoftWall);
                }else{
                    if(core!="corner-post" && core!="concrete" && core!="reinforced-concrete")throw new ArgumentException(core);
                    var s=part["sizeM"].ToObject<float[]>();
                    runtime.Mount(at,facing,layer,shader,core=="reinforced-concrete"?Specimen.Fill.Reinforced:Specimen.Fill.Concrete,
                        concreteDimensions:new Vector3(s[0],s[1],s[2]));
                }
                return runtime;
            }catch{obj.SetActive(false);UnityEngine.Object.Destroy(obj);throw;}
        }
    }

    public sealed partial class GroundLab
    {
        void MountLayout(JObject design,string[] args)
        {
            var origin=new Vector3(-13,0,29);
            var mounted=new List<(JObject part,ConcreteWallRuntime wall)>();
            foreach(JObject part in design["expanded"]){
                var w=WallLayout.Mount(part,field,origin,Quaternion.identity,0,shader);
                fixtures.Add(w);
                if(w.Wall.IsSoftMasonry)extraBrick.Add(w);
                if(w.Wall.IsConcrete)ObserveCompressionFeedback(w);
                if(w.Wall.MaterialFill==Specimen.Fill.Steel)w.Wall.ImpactSteelVehicle=vehicle;
                mounted.Add((part,w));
            }
            var first=mounted[0].wall.transform;
            string id=(string)design["id"];
            galleryStops.Add((id,first.position-first.forward*3.8f+Vector3.up*.04f,first.eulerAngles.y));
            string output=GetHouseArg(args,"--wall-measure");
            if(output!=null)accessProof=true;
            StartCoroutine(Finish());
            IEnumerator Finish(){
                yield return null;
                try{
                    GalleryGo(galleryStops.Count-1);
                    Physics.SyncTransforms();
                    Debug.Log("WALL_GENERATOR_READY "+id);
                    if(output==null)yield break;
                    villageOutput=output;
                    Directory.CreateDirectory(output);
                    var rows=new List<object>();
                    bool passed=true;
                    foreach(var (p,w) in mounted){
                        var t=w.transform;
                        var shape=w.GetComponentsInChildren<Collider>().Where(c=>c.enabled && !c.isTrigger).ToArray();
                        var bounds=new Bounds();
                        bool initialized=false;
                        foreach(var c in shape){
                            var b=c.bounds;
                            if(!initialized){bounds=b;initialized=true;}else bounds.Encapsulate(b);
                        }
                        bool valid=initialized;
                        var dim=p["sizeM"];
                        if(dim!=null){
                            var d=Triple(dim.ToObject<float[]>());
                            var right=t.right;var forward=t.forward;
                            var extent=new Vector3(Mathf.Abs(right.x)*d.x+Mathf.Abs(forward.x)*d.z,d.y,
                                Mathf.Abs(right.z)*d.x+Mathf.Abs(forward.z)*d.z);
                            valid &= (bounds.size-extent).magnitude<.012f && (bounds.center-t.position-Vector3.up*d.y/2).magnitude<.01f;
                        }
                        if(p["rails"]!=null)
                            foreach(float h in p["rails"].ToObject<float[]>())
                                valid &= shape.Any(c=>Mathf.Abs(Vector3.Dot(c.transform.up,t.right))>.99f && Mathf.Abs(t.InverseTransformPoint(c.bounds.center).y-h)<.002f);
                        passed &= valid;
                        var nodes=w.Wall.MaterialFill==Specimen.Fill.Steel?w.Wall.Pieces:null;
                        var columns=nodes?.Select(n=>n.Rest.x).Distinct().OrderBy(x=>x).ToArray();
                        var railsMeasured=nodes==null?null:shape.Where(c=>Mathf.Abs(Vector3.Dot(c.transform.up,t.right))>.99f)
                            .Select(c=>Mathf.Round(t.InverseTransformPoint(c.bounds.center).y*10000)/10000).Distinct().OrderBy(y=>y).ToArray();
                        rows.Add(new{id=(string)p["id"],columns,rails=railsMeasured,colliders=shape.Length,size=LighthouseXYZ(bounds.size),centre=LighthouseXYZ(bounds.center-origin),valid});
                    }
                    object passage=null;
                    if((bool?)design["testPassage"]==true){
                        var wall=mounted[0].wall;
                        var t=wall.transform;
                        Vector3 dir=t.forward;
                        bool isMetal=wall.Wall.MaterialFill==Specimen.Fill.Steel;
                        var eye=t.TransformPoint(new Vector3(.076f,.915f,-.65f));
                        bool visible=!Physics.RaycastAll(eye,dir,1.2f).Any(h=>h.collider.transform.IsChildOf(t));
                        float Walk(){
                            walker.Warp(t.position-dir*1.1f+Vector3.up*.018f);
                            for(int i=0;i<65;i++)walker.Capsule.Move(dir*.04f-Vector3.up*.009f);
                            return Vector3.Dot(walker.Foot-t.position,dir);
                        }
                        float intact=Walk();
                        var others=mounted.Skip(1).Select(m=>m.wall.Wall.LiveRodCount).ToArray();
                        float after=intact;int hits=0;
                        for(int sweep=0;sweep<12 && after<.70f;sweep++){
                            walker.Warp(t.position-dir*2);
                            for(int y=0;y<10;y++)for(int x=-5;x<=5;x++){
                                Vector3 ray=t.TransformPoint(new Vector3(x*.139f,.10f+y*.19f,-1.0f));
                                if(isMetal){
                                    if(wall.TryImpactStrand(ray,dir,.09f,2.2f,10,out _))hits++;
                                }else if(Physics.Raycast(ray,dir,out var h,2.3f) && wall.TryImpact(h,dir,10))hits++;
                            }
                            for(int i=0;i<24;i++)NextStep();
                            after=Walk();
                        }
                        bool independent=others.SequenceEqual(mounted.Skip(1).Select(m=>m.wall.Wall.LiveRodCount));
                        passed &= visible==isMetal && intact<0 && after>.70f && hits>0 && independent;
                        passage=new{visible,intact,after,hits,independent};
                    }
                    NextReport(new{passed,id,rows,passage});
                    Application.Quit(passed?0:1);
                }catch(Exception e){RejectVillage(e);}
            }
        }
    }
}
