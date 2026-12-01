using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal void PrepareFoundationProof(bool narrow)
        {
            if(narrow){
                var feet=Pieces.Where(p=>p.Foot>0).ToHashSet();
                var seat=feet.OrderByDescending(CarriedMass).ThenByDescending(p=>Mathf.Abs(p.Rest.x)).ThenBy(p=>p.Id).First();
                float CarriedMass(Piece start){
                    var reached=new HashSet<Piece>{start};
                    var queue=new Queue<Piece>();
                    queue.Enqueue(start);
                    float mass=0;
                    while(queue.Count!=0){
                        var piece=queue.Dequeue();
                        mass+=piece.Weight;
                        foreach(var joint in Incident(piece)){
                            if(!joint.Live)continue;
                            var next=joint.A==piece?joint.B:joint.A;
                            if(!feet.Contains(next)&&reached.Add(next))queue.Enqueue(next);
                        }
                    }
                    return mass;
                }
                var removed=feet.Where(p=>p!=seat).ToArray();
                foreach(var piece in removed){
                    piece.Foot=0;
                    foreach(var joint in Incident(piece))joint.Concrete=0;
                }
                Resolve();
                // Keep the prescribed removed feet clear of the column they used to hold.
                foreach(var group in removed.Select(p=>p.Group).Distinct())
                    if(group)group.position+=Vector3.forward*1.5f;
                Physics.SyncTransforms();
            }
            Compression.DamageChanged();
        }
    }

    public sealed partial class GroundLab
    {
        IEnumerator ExerciseFoundation(string proof)
        {
            HouseRequire(flatPlaster&&flatCoreOnly,"Foundation proof requires the bare wall");
            var wall=flatSamples[0].wall;
            var core=wall.Wall;
            var pressure=core.Compression;
            bool narrow=proof!="foundation-intact";
            bool control=proof=="foundation-control";
            pressure.SuppressFailure=control;
            int initialFeet=core.Pieces.Count(p=>p.Foot>0);
            var origin=wall.transform.position;
            ViewNext(origin+new Vector3(-1.3f,.93f,-4.8f),origin+Vector3.up*.85f);
            core.PrepareFoundationProof(narrow);
            int feet=core.Pieces.Count(p=>p.Foot>0);
            int held=core.Pieces.Count-core.Free;
            var before=core.MeasureFoundations().Select(s=>new{areaM2=s.Section.Area,massKg=s.Mass,s.Section.WeakPiece.Id}).ToArray();
            yield return new WaitForEndOfFrame();SaveHouseFrame("before-load");
            float peakWeightN=0,peakFoundationRatio=0,peakExternalN=0;
            int first=-1;
            for(int tick=1;tick<=250;tick++){
                NextStep();
                peakWeightN=Mathf.Max(peakWeightN,pressure.SelfWeight);
                peakFoundationRatio=Mathf.Max(peakFoundationRatio,pressure.FoundationRatio);
                peakExternalN=Mathf.Max(peakExternalN,pressure.Load);
                if(first<0&&pressure.FoundationFailures>0)first=tick;
            }
            yield return new WaitForEndOfFrame();SaveHouseFrame("settled");
            NextReport(new{passed=true,proof,narrow,control,initialFeet,feet,held,before,peakWeightN,peakFoundationRatio,peakExternalN,
                firstFailureTick=first,failedPiece=pressure.FirstFailedPiece?.Id??-1,foundationFailures=pressure.FoundationFailures,
                feetAfter=core.Pieces.Count(p=>p.Foot>0),heldAfter=core.Pieces.Count-core.Free,secondsPerTick=Time.fixedDeltaTime});
            Application.Quit(0);
        }

        IEnumerator ExerciseSheetFall()
        {
            HouseRequire(flatPlaster&&!flatCoreOnly&&!flatTiles,"Collapse proof requires the continuous sheet");
            var sample=flatSamples[0];
            var wall=sample.wall.Wall;
            var origin=sample.wall.transform.position;
            ViewNext(origin+new Vector3(-1.3f,.93f,-4.8f),origin+Vector3.up*.85f);
            NextStep();
            var intact=sample.coat.ReadCollapse(origin,sample.face);
            yield return new WaitForEndOfFrame();SaveHouseFrame("intact");
            var body=wall.ReleaseWholeConcretePanel();
            body.position+=Vector3.forward*.38f+Vector3.up*.29f;
            body.rotation=Quaternion.AngleAxis(28,Vector3.right);
            Physics.SyncTransforms();
            NextStep();
            var first=sample.coat.ReadCollapse(origin,sample.face);
            float angle=0;
            yield return new WaitForEndOfFrame();SaveHouseFrame("first-step-after-release");
            for(int i=1;i<120;i++){
                NextStep();
                angle=Mathf.Max(angle,wall.Pieces.Max(p=>Vector3.Angle(p.T.up,Vector3.up)));
            }
            var settled=sample.coat.ReadCollapse(origin,sample.face);
            yield return new WaitForEndOfFrame();SaveHouseFrame("settled");
            NextReport(new{passed=true,proof="sheet-fall",backingPieces=wall.Pieces.Count,backingFree=wall.Free,
                intact,first,settled,bodyAngle=angle});
            Application.Quit(0);
        }

        sealed partial class PlasterVolume
        {
            public object ReadCollapse(Vector3 origin,float faceZ)
            {
                var sheet=cells.Single();
                int visibleRays=0,solidRays=0;
                for(int row=0;row<16;row++)for(int col=0;col<32;col++){
                    var ray=new Ray(origin+new Vector3(-1.71f+.11f*col,.28f+.105f*row,-.7f),Vector3.forward);
                    float limit=faceZ-ray.origin.z+.002f;
                    if(OccupiesRay(ray,limit))solidRays++;
                    Cell hit=null;
                    Query(ray,ref limit,ref hit);
                    if(hit!=null)visibleRays++;
                }
                return new{sheet.free,anchors=sheet.anchors.Length,lost=sheet.anchors.Count(a=>a.lost),pending=sheet.peeledAnchors.Count,
                    solids=sheet.solids.Count,meshes=sheet.faces.Count,visibleRays,solidRays,retainedM3=sheet.solids.Sum(s=>s.Volume),
                    droppedM3=SupportCuts.Sum(c=>c.removedM3),chunks=SupportCuts.Count,landed=SupportCuts.Count(c=>c.landedTick>0)};
            }
        }
    }
}
