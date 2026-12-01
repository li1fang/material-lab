using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly Vector3 FactoryTankPosition=new(8,0,-7.2f);
        PlasterVolume factoryTank;
        bool tankCoreOnly;
        
        void MountFactoryTank(string[] args)
        {
            var recipe=ReadPlasterGallery().sculpture;
            var tank=FactoryTankPosition;
            var brick=GalleryCore("石膏 T-34/S砖芯",tank+Triple(recipe.brickCentre),recipe.brickYaw,default,true);
            var concrete=GalleryCore("石膏 T-34/混凝土芯",tank+Triple(recipe.concreteCentre),0,Triple(recipe.concreteSize),false);
            brick.Wall.Root.name=brick.name;
            concrete.Wall.Root.name=concrete.name;
            tankCoreOnly=Array.IndexOf(args,"--plaster-core-only")>=0;
            if(!tankCoreOnly){
                factoryTank=PlasterVolume.TankWithPanels(coatRoot,tank,new[]{brick,concrete},Paint("D6C4A7"),recipe.scale);
                sculptures.Add(factoryTank);
            }
            galleryStops.Add(("石膏 T-34",tank+new Vector3(-5.1f,.04f,-.55f),90));
            Debug.Log($"PLASTER_TANK_READY coreOnly={tankCoreOnly} panels={factoryTank?.Count??0} artwork={factoryTank?.ArtworkMeshes??0}");
        }

        void CutTransparentPlaster(Ball ball,float distance,int force)
        {
            if(sculptures.Count==0)return;
            long start=materialTimings!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
            ball.plasterPanels??=new HashSet<PlasterVolume.Cell>();
            var ray=new Ray(ball.t.position,ball.shot.direction);
            foreach(var volume in sculptures)volume.CutAlong(ray,distance,force,ball.shot.number,materialNext,plasterRim,
                ball.plasterPanels,materialTimings,(cut,p,n)=>{
                    PostMaterialCue("石膏","崩角",cut.piece,p,n,force,cut.removedM3);
                    PostMaterialCue("石膏","脱离",cut.piece,p,n,force,cut.removedM3);
                });
            materialTimings?.RecordThin(start);
        }

        sealed partial class PlasterVolume
        {
            readonly List<MeshRenderer> tankArt=new();
            readonly HashSet<Mesh> rebuiltTankArt=new();
            public readonly List<PanelHit> PanelHits=new();
            public sealed class PanelHit
            {
                public int ball,force,seed;
                public string panel;
                public float[] point;
                public float removedM3,errorM3,paintedM2;
                public bool rim;
            }

            public static PlasterVolume TankWithPanels(Transform parent,Vector3 origin,ConcreteWallRuntime[] core,Material fracture,float scale)
            {
                var art=new PlasterVolume(parent,core);
                var source=new RangeTankModel(Resources.Load<TextAsset>("RangeTank"));
                HouseRequire(source.Digest.Equals("2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509",StringComparison.OrdinalIgnoreCase),"Unregistered T-34 sculpture source");
                source.Pose(origin,0,0,0);
                source.Root.localScale=Vector3.one*scale;
                source.Root.SetParent(parent,true);
                art.Source=source.Digest;
                art.tankArt.AddRange(source.Root.GetComponentsInChildren<MeshRenderer>());
                art.ArtworkMeshes=art.tankArt.Count;
                art.ArtworkTriangles=art.tankArt.Sum(r=>r.GetComponent<MeshFilter>().sharedMesh.triangles.Length/3);
                art.TextureSlots=art.tankArt.Sum(r=>r.sharedMaterials.Where(m=>m).Sum(m=>m.GetTexturePropertyNames().Count(p=>m.GetTexture(p))));
                HouseRequire(art.ArtworkMeshes==203&&art.ArtworkTriangles>0&&art.TextureSlots>0,"Incomplete T-34 sculpture artwork");

                void Panel(string id,Vector3 position,Vector3 size,Vector3 outward,bool rollingGear=false){
                    var across=size.z>=size.x?Vector3.forward*(size.z*.27f):Vector3.right*(size.x*.27f);
                    var c=art.NewCell("石膏 T-34/"+id,origin+position,false,supportOffsets:new[]{-across,Vector3.zero,across});
                    var solid=new PowerWall.Cell{Faces=PowerWall.Box(size).ToArray()};
                    PowerWall.Measure(solid);
                    c.solids=new(){solid};c.skin=fracture;c.cut=fracture;
                    c.paintEnvelope=solid;c.paintNormal=outward;
                    c.rollingGear=rollingGear;
                }
                foreach(int side in new[]{-1,1}){
                    string suffix=side<0?"-left":"-right";
                    Panel("hull"+suffix,new Vector3(side*1.72f,1.33f,0),new Vector3(.18f,1.02f,6.28f),Vector3.right*side);
                    Panel("track"+suffix,new Vector3(side*1.94f,.51f,0),new Vector3(.18f,.59f,6.28f),Vector3.right*side,true);
                    Panel("turret"+suffix,new Vector3(side*1.30f,2.63f,.36f),new Vector3(.18f,1.00f,3.32f),Vector3.right*side);
                    string end=side<0?"-rear":"-front";
                    Panel("hull"+end,new Vector3(0,1.48f,side*3.16f),new Vector3(3.24f,.86f,.18f),Vector3.forward*side);
                    Panel("turret"+end,new Vector3(0,2.62f,.36f+side*1.66f),new Vector3(2.40f,.99f,.18f),Vector3.forward*side);
                }
                Panel("deck",new Vector3(0,1.93f,0),new Vector3(3.24f,.18f,6.13f),Vector3.up);
                Panel("turret-roof",new Vector3(0,3.29f,.24f),new Vector3(2.44f,.18f,3.01f),Vector3.up);
                Panel("ornament",new Vector3(-.10f,2.53f,3.41f),new Vector3(.18f,.18f,2.58f),Vector3.up);
                return art;
            }

            void StepTankPanel(Cell panel,bool moved)
            {
                var position=panel.root.position;
                var rotation=panel.root.rotation;
                bool wasFree=panel.free;
                panel.Step(Time.fixedDeltaTime,moved);
                if(wasFree||(!panel.free&&SamePlasterMotion(panel.root.position,panel.rest)&&Quaternion.Angle(panel.root.rotation,Quaternion.identity)<3f))return;
                var movedPosition=panel.root.position;
                var movedRotation=panel.root.rotation;
                // Carry the remaining exterior when its real host can no longer keep this panel in place.
                panel.root.SetPositionAndRotation(position,rotation);
                TransferTankPaint(panel,panel.paintEnvelope,panel.paintNormal,panel.root);
                panel.root.SetPositionAndRotation(movedPosition,movedRotation);
                panel.Detach(Vector3.zero);
            }

            static bool EnterPanel(PowerWall.Cell solid,Ray local,float limit,out float distance,out Vector3 normal)
            {
                float enter=float.NegativeInfinity,exit=limit;
                normal=Vector3.zero;
                foreach(var f in solid.Faces){
                    float gap=Vector3.Dot(f.Normal,local.origin-f.Loop[0]);
                    float slope=Vector3.Dot(f.Normal,local.direction);
                    if(Mathf.Abs(slope)<.000001f){if(gap>.00001f){distance=0;return false;}continue;}
                    float at=-gap/slope;
                    if(slope<0&&at>enter){enter=at;normal=f.Normal;}
                    if(slope>0)exit=Mathf.Min(exit,at);
                    if(enter>exit){distance=0;return false;}
                }
                distance=Mathf.Max(0,enter);
                return exit>=distance&&distance<=limit&&normal!=Vector3.zero;
            }

            public void CutAlong(Ray ray,float distance,int force,int ball,bool cutSolids,bool rimFracture,HashSet<Cell> seen,
                MaterialTimings timings,Action<CutReading,Vector3,Vector3> emit)
            {
                if(!Bounds.IntersectRay(ray,out float boundsAt)||boundsAt>distance)return;
                long started=timings!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
                var crossed=new List<(Cell cell,float at,Vector3 point,Vector3 normal,bool rim)>();
                var artwork=new List<(Cell cell,float at,SurfaceHit surface)>();
                foreach(var c in cells){
                    if(c.free||seen.Contains(c))continue;
                    if(c.solids==null){
                        float limit=distance;Cell chosen=null;
                        Query(ray,ref limit,ref chosen,out var surface,new[]{c});
                        if(chosen!=null)artwork.Add((chosen,limit,surface));
                        continue;
                    }
                    var local=new Ray(c.root.InverseTransformPoint(ray.origin),c.root.InverseTransformDirection(ray.direction));
                    if(EnterRemaining(c,local,distance,out float at,out var normal)){
                        crossed.Add((c,at,local.GetPoint(at),normal,false));
                    }else if(c.paintEnvelope!=null&&EnterPanel(c.paintEnvelope,local,distance,out at,out _)&&
                            TryPanelRim(c,local,at,out var edge,out normal)){
                        crossed.Add((c,at,edge,normal,true));
                    }
                }
                timings?.RecordQuery(started);
                if(crossed.Count==0&&artwork.Count==0)return;
                started=timings!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
                foreach(var hit in crossed.OrderBy(h=>h.at)){
                    if(hit.cell.free)continue;
                    seen.Add(hit.cell);
                    var localDirection=hit.cell.root.InverseTransformDirection(ray.direction);
                    if(hit.cell.paintEnvelope!=null)
                        CutPanel(hit.cell,hit.point,hit.normal,localDirection,force,ball,hit.rim,emit);
                    else if(cutSolids)
                        CutSolidStrike(hit.cell,new SurfaceHit{normal=hit.cell.root.TransformDirection(hit.normal)},
                            ray,hit.cell.root.TransformPoint(hit.point),force,ball,rimFracture,emit);
                    else hit.cell.Detach(ray.direction*.32f);
                }
                foreach(var hit in artwork.OrderBy(h=>h.at)){
                    if(hit.cell.free)continue;
                    seen.Add(hit.cell);
                    if(cutSolids)CutSolidStrike(hit.cell,hit.surface,ray,ray.GetPoint(hit.at),force,ball,rimFracture,emit);
                    else hit.cell.Detach(ray.direction*.32f);
                }
                timings?.RecordCut(started);
            }

            static bool EnterRemaining(Cell panel,Ray ray,float limit,out float distance,out Vector3 normal)
            {
                distance=limit;normal=Vector3.zero;
                foreach(var solid in panel.solids){
                    if(!EnterPanel(solid,ray,distance,out float at,out var surface))continue;
                    distance=at;normal=surface;
                }
                return normal!=Vector3.zero;
            }

            static bool TryPanelRim(Cell panel,Ray ray,float entry,out Vector3 point,out Vector3 normal)
            {
                point=Vector3.zero;
                var outward=Vector3.Dot(panel.paintNormal,ray.direction)>0?-panel.paintNormal:panel.paintNormal;
                normal=outward;
                float depth=panel.paintEnvelope.Points.Max(p=>Vector3.Dot(p,outward));
                var after=ray.GetPoint(entry);
                var skin=after+outward*(depth-Vector3.Dot(after,outward));
                bool Solid(Vector3 at)=>panel.solids.Any(s=>s.Contains(at-outward*.0015f));
                if(Solid(skin))return false;
                for(int i=panel.panelCraters.Count-1;i>=0;i--){
                    var old=panel.panelCraters[i];
                    var delta=after-old.point;
                    if(Vector3.Dot(ray.direction,old.direction)<.92f||Vector3.ProjectOnPlane(delta,ray.direction).sqrMagnitude>.13f*.13f)continue;
                    // Search actual surviving faces at the edge of a previously cut opening.
                    var tangent=Vector3.Cross(outward,Mathf.Abs(outward.y)>.9f?Vector3.right:Vector3.up).normalized;
                    var across=Vector3.Cross(outward,tangent);
                    foreach(var side in new[]{tangent,across,-tangent,-across}){
                        float lo=0,hi=old.reach*1.2f;
                        if(!Solid(skin+side*hi))continue;
                        for(int probe=0;probe<4;probe++){
                            float mid=(lo+hi)*.5f;
                            if(Solid(skin+side*mid))hi=mid;
                            else lo=mid;
                        }
                        point=skin+side*hi;
                        return true;
                    }
                }
                return false;
            }

            static void SplitPanel(Cell c,Vector3 local,Vector3 normal,int seed,float radius,float depth,
                out List<PowerWall.Cell> keep,out List<PowerWall.Cell> removed)
            {
                keep=new();removed=new();
                float reach=radius*1.9f+.002f;
                foreach(var solid in c.solids){
                    if(c.flatFacing){
                        var bounds=CellBounds(solid);
                        if(bounds.max.x<local.x-reach||bounds.min.x>local.x+reach||
                           bounds.max.y<local.y-reach||bounds.min.y>local.y+reach){keep.Add(solid);continue;}
                    }
                    clipSamples?.Add((solid,local,normal,seed,radius,depth));
                    if(Specimen.CutChip(solid,local,normal,seed,radius,depth,out var remainder,out var chunk,true,!LegacyGeometry)){
                        keep.AddRange(remainder);removed.Add(chunk);
                    }else keep.Add(solid);
                }
            }

            void CutPanel(Cell c,Vector3 local,Vector3 normal,Vector3 direction,int force,int ball,bool rim,Action<CutReading,Vector3,Vector3> emit)
            {
                var start=System.Diagnostics.Stopwatch.GetTimestamp();
                var point=c.root.TransformPoint(local);
                float radius=rim?.034f+.002f*force:.056f+.0065f*force;
                float depth=rim?.028f+.002f*force:.050f+.0065f*force;
                int seed=17+PanelHits.Count;
                if(c.flatFacing){
                    // Both samples use the same cutter and seed sequence, referenced to their bonded face.
                    normal=c.paintNormal;
                    float front=c.paintEnvelope.Points.Max(p=>Vector3.Dot(p,normal));
                    local+=normal*(front-Vector3.Dot(local,normal));
                    point=c.root.TransformPoint(local);
                }
                long splitStart=System.Diagnostics.Stopwatch.GetTimestamp();
                SplitPanel(c,local,normal,seed,radius,depth,out var keep,out var removed);
                long meshStart=System.Diagnostics.Stopwatch.GetTimestamp();
                if(removed.Count==0)return;
                float volume=removed.Sum(s=>s.Volume),after=keep.Sum(s=>s.Volume);
                if(rim&&volume>.012f)return;
                var row=new PanelHit{ball=ball,force=force,seed=seed,panel=c.root.name,point=new[]{point.x,point.y,point.z},rim=rim,
                    removedM3=volume,errorM3=Mathf.Abs(c.solids.Sum(s=>s.Volume)-after-volume)};
                PanelHits.Add(row);
                if(!rim){
                    if(c.panelCraters.Count==12)c.panelCraters.RemoveAt(0);
                    c.panelCraters.Add((local,direction,radius*1.67f));
                }
                c.solids=keep;
                if(c.peeledAnchors!=null)c.checkSheetAttachment=true;
                // The inset surfaces belong to the artwork. Keep the remaining proxy invisible.
                var reading=new CutReading{piece=c.root.name+"/"+ball,force=force,shot=ball,rim=rim,removedM3=volume,remainingM3=after,
                    conservationErrorM3=row.errorM3, point=row.point};
                var largest=removed.OrderByDescending(s=>s.Volume).First();
                var outward=c.root.TransformDirection(normal);
                var chip=c.flatFacing?ReleaseSheetChip(c,removed,normal,force,reading):ReleaseChip(c,largest,outward,force,reading);
                if(c.flatFacing)RenderFlatPlaster(c);
                else foreach(var cut in removed)row.paintedM2+=TransferTankPaint(c,cut,rim?c.paintNormal:normal,chip,rim);
                long end=System.Diagnostics.Stopwatch.GetTimestamp();
                reading.splitMs=DurationMs(splitStart,meshStart);
                reading.meshMs=DurationMs(meshStart,end);
                reading.elapsedMs=DurationMs(start,end);
                Cuts.Add(reading);emit(reading,point,outward);
            }
        }
    }
}
