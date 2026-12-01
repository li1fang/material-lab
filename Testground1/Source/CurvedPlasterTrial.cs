using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        int curveStop=-1;
        PlasterVolume curvePlaster;
        ConcreteWallRuntime curveCore;

        void MountCurvedTrial()
        {
            var recipe=ReadPlasterGallery().cup;
            var origin=new Vector3(-13,0,-6.7f);
            plasterRim=true;
            curveCore=GalleryCore("旋转体/素混凝土芯",origin,0,new Vector3(recipe.coreWidth,recipe.height,recipe.coreWidth),false);
            curvePlaster=PlasterVolume.Revolve(coatRoot,origin,curveCore,lime,Paint("B39C7D"),recipe,true,false,true);
            sculptures.Add(curvePlaster);
            curveStop=galleryStops.Count;
            galleryStops.Add(("厚石膏旋转体",origin+new Vector3(0,.04f,-2.85f),0));
        }

        IEnumerator ExerciseCurvedPlaster(string proof)
        {
            HouseRequire(curveCore&&curvePlaster!=null,"Curved plaster trial missing from Testground");
            var samples=new List<double>();
            void Advance(int count){
                for(int i=0;i<count;i++){
                    long start=Stopwatch.GetTimestamp();
                    NextStep();
                    samples.Add(1000.0*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency);
                }
            }
            Vector3 origin=curveCore.transform.position;
            Vector3 target=origin+new Vector3(.095f,.82f,0);
            var ray=new Ray(target-Vector3.forward*2.1f,Vector3.forward);
            Vector3 camera=origin+new Vector3(.84f,1.25f,-3.18f);
            ViewNext(camera,target);
            var probes=curvePlaster.CurveProbes(origin);
            var core=curveCore.Wall;
            Advance(1);
            var initial=curvePlaster.ReadCurved(probes);
            yield return new WaitForEndOfFrame(); SaveHouseFrame("01-initial");
            var depths=new List<float>();
            var coreImpacts=new List<(int id,int phase,Vector3 point)>();
            if(proof=="curve-rim"){
                float ReadDepth(){float depth=3;PlasterVolume.Cell seen=null;curvePlaster.Query(ray,ref depth,ref seen);return depth;}
                depths.Add(ReadDepth());
                for(int shot=0;shot<3;shot++){
                    AimAction(ray,3,0);
                    Advance(30);
                    depths.Add(ReadDepth());
                    yield return new WaitForEndOfFrame(); SaveHouseFrame("hit-"+(shot+1));
                }
            }else if(proof=="curve-local"){
                for(int shot=1;shot<=9&&curvePlaster.SupportCuts.Count==0;shot++){
                    var hit=Physics.RaycastAll(ray,2.8f,~(1<<2),QueryTriggerInteraction.Ignore)
                        .Where(h=>curveCore.Targets.TryGetValue(h.collider,out var p)&&!p.Group)
                        .OrderBy(h=>h.distance).FirstOrDefault();
                    if(!hit.collider)break;
                    var piece=curveCore.Targets[hit.collider];
                    HouseRequire(curveCore.TryImpact(hit,ray.direction,Dial(8)),"Local fracture missed the concrete collider");
                    coreImpacts.Add((piece.Id,connectionStep,hit.point));
                    Advance(6);
                }
            }else if(proof=="curve-fall"){
                var body=core.ReleaseWholeConcretePanel();
                body.position+=Vector3.forward*.39f+Vector3.up*.26f;
                body.rotation=Quaternion.AngleAxis(28,Vector3.right);
                body.angularVelocity=Vector3.right*1.7f;
                Physics.SyncTransforms();
                Advance(1);
            }else throw new ArgumentOutOfRangeException(nameof(proof));
            var first=curvePlaster.ReadCurved(probes);
            var coreAtFirst=new{free=core.Free,parts=core.Pieces.Count};
            yield return new WaitForEndOfFrame(); SaveHouseFrame("02-after");
            float tilt=0;
            for(int i=0;i<108;i++){
                Advance(1);
                tilt=Mathf.Max(tilt,core.Pieces.Max(p=>Vector3.Angle(p.T.up,Vector3.up)));
            }
            var settled=curvePlaster.ReadCurved(probes);
            yield return new WaitForEndOfFrame(); SaveHouseFrame("03-settled");
            bool passedOpening=false;
            if(proof=="curve-fall"){
                AimAction(ray,1,0);
                Advance(18);
                passedOpening=flying.Any(ball=>ball.shot.number==1&&ball.t.position.z>origin.z+.3f);
            }
            samples.Sort();
            NextReport(new{passed=true,proof,initial,first,settled,depths,levels=record.Select(s=>s.power).ToArray(),
                passedOpening,
                coreAtFirst,coreFinal=new{free=core.Free,parts=core.Pieces.Count,tilt},coreImpacts=coreImpacts.Select(hit=>
                    new{id=hit.id,tick=hit.phase,point=new[]{hit.point.x,hit.point.y,hit.point.z}}).ToArray(),curvePlaster.Cuts,curvePlaster.SupportCuts,
                lostCoreIds=curvePlaster.CurveLossSources.OrderBy(id=>id).ToArray(),stepP95Ms=samples[(int)Math.Ceiling(.95*samples.Count)-1],stepMaxMs=samples[^1]});
            Application.Quit(0);
        }

        sealed partial class PlasterVolume
        {
            readonly List<(Cell cell,int band,int sector)> curveSectors=new();
            internal readonly HashSet<int> CurveLossSources=new();

            void StepCurvedAttachment()
            {
                var release=new List<(Cell cell,int band,int sector)>();
                foreach(var entry in curveSectors){
                    var cell=entry.cell;
                    if(cell.free)continue;
                    foreach(var grip in cell.anchors)
                        if(!grip.lost&&!AnchorAtRest(grip))grip.lost=true;
                    if(!LostPlasterGrip(cell.anchors.Count(grip=>!grip.lost),cell.anchors.Length))continue;
                    foreach(var grip in cell.anchors.Where(grip=>grip.lost))CurveLossSources.Add(grip.seat.piece.Id);
                    release.Add(entry);
                }
                // Every failed region is removed this step, while nearby volumes share falling meshes.
                foreach(var batch in release.GroupBy(e=>(e.band/4,e.sector/3)))
                    ReleaseCurved(batch.SelectMany(e=>new[]{e.cell}.Concat(e.cell.children)).ToArray());
            }

            void ReleaseCurved(Cell[] region)
            {
                long start=Stopwatch.GetTimestamp();
                var carrier=region[0];
                var solids=new List<PowerWall.Cell>();
                foreach(var part in region){
                    var offset=carrier.root.InverseTransformPoint(part.root.position);
                    foreach(var solid in part.solids){
                        solids.Add(new PowerWall.Cell{Volume=solid.Volume,Centre=solid.Centre+offset,
                            Points=solid.Points.Select(v=>v+offset).ToArray(),Faces=solid.Faces.Select(face=>new PowerWall.Face{
                                Normal=face.Normal,Other=face.Other,Loop=face.Loop.Select(v=>v+offset).ToArray()}).ToArray()});
                    }
                    part.solids.Clear();
                    ClearMountedFaces(part);
                    UpdateVehicleHulls(part);
                }
                foreach(var part in region)part.Detach(Vector3.zero);
                if(solids.Count==0)return;
                float volume=solids.Sum(s=>s.Volume);
                var local=solids.Aggregate(Vector3.zero,(sum,s)=>sum+s.Centre*s.Volume)/volume;
                var point=carrier.root.TransformPoint(local);
                var outward=Vector3.ProjectOnPlane(point-carrier.host.Owner.Root.position,Vector3.up).normalized;
                var reading=new CutReading{piece=carrier.root.name+"/曲面失粘",removedM3=volume,
                    point=new[]{point.x,point.y,point.z},normal=new[]{outward.x,outward.y,outward.z}};
                ReleaseChip(carrier,solids,local,outward,1,reading,rollOnSupportLoss:true);
                reading.elapsedMs=(float)(1000.0*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency);
                SupportCuts.Add(reading);
            }

            internal (Ray ray,float limit)[] CurveProbes(Vector3 origin)
            {
                return curveSectors.Select(item=>{
                    Vector3 point=item.cell.rest;
                    Vector3 axis=Vector3.ProjectOnPlane(point-origin,Vector3.up).normalized;
                    var back=item.cell.anchors.Aggregate(Vector3.zero,(sum,grip)=>sum+grip.rest)/item.cell.anchors.Length;
                    var start=new Vector3(origin.x,point.y,origin.z)+axis*2;
                    return (new Ray(start,-axis),Vector3.Dot(back-start,-axis)+.025f);
                }).ToArray();
            }

            internal object ReadCurved((Ray ray,float limit)[] probes)
            {
                var visible=new List<int>();var occupied=new List<int>();
                for(int i=0;i<probes.Length;i++){
                    var (ray,limit)=probes[i];
                    if(OccupiesRay(ray,limit))occupied.Add(i);
                    Cell hit=null;
                    Query(ray,ref limit,ref hit);
                    if(hit!=null)visible.Add(i);
                }
                return new{visible,occupied,active=cells.Count(c=>!c.free),meshes=cells.Sum(c=>c.faces.Count(f=>f.renderer&&f.renderer.enabled)),
                    releasedSectors=Enumerable.Range(0,curveSectors.Count).Where(i=>curveSectors[i].cell.free).ToArray(),
                    retainedM3=cells.Sum(c=>c.solids.Sum(s=>s.Volume)),detachedM3=SupportCuts.Sum(c=>c.removedM3),
                    chunks=SupportCuts.Count,landed=SupportCuts.Count(c=>c.landedTick>0)};
            }
        }
    }
}
