using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class CameraClearanceCheck
        {
            public bool passed,oldProbeInsideWall,frontClear,rearClear,restored;
            public float wallRun,frontViewGap,rearViewGap,restoredViewGap;
        }

        CameraClearanceCheck CheckChaseCamera()
        {
            var result=new CameraClearanceCheck();
            var start=new Vector3(0,0,-7);
            vehicle.ResetAt(start,0);
            var front=Fixture("CI chase front",start+new Vector3(0,1,3.5f),new Vector3(2.9f,2,.60f));
            var sight=start+Vector3.forward*7;
            vehicle.Input(1,0,sight,false,false);
            for(int i=0;i<40;i++)vehicle.Fixed(GroundWalker.Step,_=>false);
            var stop=vehicle.Position;
            var pivot=stop+Vector3.up*1.06f;
            result.wallRun=stop.z-start.z;
            result.oldProbeInsideWall=front.bounds.Contains(pivot+Vector3.forward*1.35f);
            chaseDistance=float.PositiveInfinity;
            Look();
            result.frontViewGap=Vector3.Distance(eye.transform.position,pivot);
            result.frontClear=eye.transform.position.z<stop.z&&CameraSphereClear();

            // A second surface can obstruct the camera while the car fits
            // below it. This tests retraction without changing the drive path.
            var rear=Fixture("CI chase rear",stop+new Vector3(0,2.1f,-1.2f),new Vector3(3,1.4f,.20f));
            Look();
            result.rearViewGap=Vector3.Distance(eye.transform.position,pivot);
            result.rearClear=CameraSphereClear()&&result.rearViewGap<result.frontViewGap*.55f;
            rear.gameObject.SetActive(false);
            front.gameObject.SetActive(false);
            Physics.SyncTransforms();
            chaseDistance=float.PositiveInfinity;
            Look();
            result.restoredViewGap=Vector3.Distance(eye.transform.position,pivot);
            result.restored=CameraSphereClear()&&Mathf.Abs(result.frontViewGap-result.restoredViewGap)<.02f;
            Destroy(front.gameObject);Destroy(rear.gameObject);
            vehicle.Reset();
            result.passed=result.oldProbeInsideWall&&result.wallRun>.4f&&result.frontClear&&result.rearClear&&result.restored;
            return result;

            Collider Fixture(string name,Vector3 centre,Vector3 size)
            {
                var node=new GameObject(name);
                node.transform.position=centre;
                var shape=node.AddComponent<BoxCollider>();
                shape.size=size;
                Physics.SyncTransforms();
                return shape;
            }
            bool CameraSphereClear()=>!Physics.CheckSphere(eye.transform.position,ChaseRadius-.005f,ChaseMask,QueryTriggerInteraction.Ignore);
        }

        [Serializable] sealed class MasonryVariantCheck
        {
            public bool passed,identicalWallGeometry,columnAlternates,columnSplits,columnHoldsUntilHit;
            public int hSplit,sSplit,hFirstRelease,sFirstRelease,hReleased,sReleased,columnBricks,columnCourses;
            public float hExtent,sExtent,columnWidth,columnDepth;
        }

        [Serializable] sealed class MasonryImpactContact
        {
            public int tick,brick,half;
            public bool impact;
            public float urgency;
            public Vector3 wallLocalPoint,impulse;
        }

        [Serializable] sealed class MasonryImpactRun
        {
            public string id,wall;
            public MasonryImpactContact[] contacts;
        }

        [Serializable] sealed class MasonryImpactInput
        {
            public float contactStepSeconds;
            public MasonryImpactRun[] runs;
        }

        [Serializable] sealed class MasonryImpactResult
        {
            public string id,wall;
            public int firstMortarTick=-1,firstSplitTick=-1,firstReleaseTick=-1;
            public int releasedHalves,splitBricks;
            public int[] brokenMortarBrickIds;
            public Vector3 inputImpulseNs,appliedImpulseNs;
            public float maxBrickImpulseErrorNs;
            public MasonryImpactContact[] input,applied;
        }

        [Serializable] sealed class MasonryImpactProof
        {
            public bool passed;
            public string inputSource,unity=Application.unityVersion;
            public float fixedStepSeconds,contactStepSeconds;
            public MasonryImpactResult[] runs;
        }

        bool masonryImpactPassed;

        [Serializable] sealed class MasonryFootingCase
        {
            public int retainedBrick,feet,releaseCount;
            public float witnessDropM,peakTiltDeg;
        }

        [Serializable] sealed class MasonryFootingProof
        {
            public bool passed;
            public MasonryFootingCase centre,edge;
        }

        bool masonryFootingsPassed;

        IEnumerator VerifyMasonryFootings(string path)
        {
            var report=new MasonryFootingProof();
            var step=new WaitForFixedUpdate();
            foreach(bool outer in new[]{false,true}){
                ResetWall();
                var specimen=collection.Entries.Single(e=>e.Id=="S").Structure.Wall;
                var witness=specimen.Pieces.Where(p=>p.Brick.Row>=6).OrderByDescending(p=>p.Rest.x).First();
                float start=witness.T.position.y;
                var result=new MasonryFootingCase{retainedBrick=specimen.LeaveMasonryFootingForProof(outer)};
                result.feet=specimen.Pieces.Where(piece=>piece.Foot>0).Select(piece=>piece.Brick.Id).Distinct().Count();
                result.releaseCount=specimen.Free;
                for(int beat=0;beat<45;beat++){
                    yield return step;
                    result.witnessDropM=Mathf.Max(result.witnessDropM,start-witness.T.position.y);
                    result.peakTiltDeg=Mathf.Max(result.peakTiltDeg,Vector3.Angle(witness.T.up,Vector3.up));
                }
                if(outer)report.edge=result;else report.centre=result;
                var focus=specimen.Root.position+Vector3.up*.85f;
                var offset=new Vector3(-3.8f,1.5f,-5.2f);
                eye.transform.SetPositionAndRotation(focus+offset,Quaternion.LookRotation(-offset));
                yield return new WaitForEndOfFrame();
                var image=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(path,outer?"masonry-footing-edge.jpg":"masonry-footing-centre.jpg"),image.EncodeToJPG(92));
                Destroy(image);
            }
            report.passed=report.centre.feet==1&&report.edge.feet==1&&report.centre.retainedBrick!=report.edge.retainedBrick&&
                report.centre.releaseCount==0&&report.centre.witnessDropM<.015f&&
                report.edge.releaseCount>0&&report.edge.witnessDropM>.20f&&report.edge.peakTiltDeg>5;
            File.WriteAllText(Path.Combine(path,"masonry-footings.json"),JsonUtility.ToJson(report,true));
            Debug.Log($"TESTGROUND_MASONRY_FOOTINGS {report.passed} centre={report.centre.releaseCount} edge={report.edge.releaseCount}");
            masonryFootingsPassed=report.passed;
            ResetWall();
        }

        IEnumerator VerifyMasonryImpactSet(string path,string inputPath)
        {
            yield return VerifyMasonryFootings(path);
            yield return VerifyMasonryImpact(path,null);
            masonryImpactPassed&=masonryFootingsPassed;
            if(string.IsNullOrEmpty(inputPath))yield break;
            bool fixedFixturePassed=masonryImpactPassed;
            yield return VerifyMasonryImpact(path,inputPath);
            masonryImpactPassed&=fixedFixturePassed;
        }

        IEnumerator VerifyMasonryImpact(string path,string inputPath)
        {
            var mason=collection.Entries.Single(e=>e.Id=="H").Structure.Wall;
            bool fixture=string.IsNullOrEmpty(inputPath);
            var playback=fixture?null:JsonUtility.FromJson<MasonryImpactInput>(File.ReadAllText(inputPath));
            var runs=fixture?FixedInputs(mason):playback?.runs?.Where(run=>run.wall=="H"||run.wall=="S").ToArray();
            if(runs==null||runs.Length==0||runs.Any(run=>string.IsNullOrEmpty(run.id))||
                runs.Select(run=>run.id).Distinct().Count()!=runs.Length)
                throw new InvalidDataException("Masonry impact needs named H/S runs.");
            float contactSeconds=fixture?Time.fixedDeltaTime:playback.contactStepSeconds>0?playback.contactStepSeconds:GroundWalker.Step;
            int framesPerContact=Mathf.RoundToInt(contactSeconds/Time.fixedDeltaTime);
            if(framesPerContact<1||Mathf.Abs(framesPerContact*Time.fixedDeltaTime-contactSeconds)>.0001f)
                throw new InvalidDataException("Masonry contact timing does not align with the physics clock.");
            var report=new MasonryImpactProof{inputSource=fixture?"fixed two-brick fixture":Path.GetFullPath(inputPath),
                fixedStepSeconds=Time.fixedDeltaTime,contactStepSeconds=contactSeconds};
            var results=new List<MasonryImpactResult>(runs.Length);
            var step=new WaitForFixedUpdate();
            foreach(var run in runs){
                ResetWall();
                mason=collection.Entries.Single(e=>e.Id==run.wall).Structure.Wall;
                var result=new MasonryImpactResult{id=run.id,wall=run.wall};
                var applied=new List<MasonryImpactContact>();
                var frame=run.contacts??Array.Empty<MasonryImpactContact>();
                if(frame.Length==0||frame.Any(hit=>hit==null))throw new InvalidDataException($"Missing contacts in {run.id}.");
                int first=frame[0].tick,last=frame[frame.Length-1].tick;
                if(first<0||frame.Where((hit,i)=>i>0&&hit.tick<frame[i-1].tick).Any())
                    throw new InvalidDataException($"Unordered contact timeline in {run.id}.");
                result.input=frame.Select(hit=>new MasonryImpactContact{tick=hit.tick-first,brick=hit.brick,half=hit.half,
                    wallLocalPoint=hit.wallLocalPoint,impulse=hit.impulse,impact=hit.impact,urgency=hit.urgency}).ToArray();
                int beat=0;
                observeMasonryPush=(piece,point,impulse)=>{
                    applied.Add(new MasonryImpactContact{tick=beat,brick=piece.Brick.Id,half=piece.Id,
                        wallLocalPoint=mason.Root.InverseTransformPoint(point),impulse=impulse});
                    result.appliedImpulseNs+=impulse;
                };
                try{
                    int cursor=0;
                    var impactPatch=new List<GroundPushContact>();
                    for(;beat<=last-first+20;beat++){
                        bool pushing=cursor<result.input.Length&&result.input[cursor].tick==beat;
                        collection.Pose(FixtureTime,pushing);
                        while(cursor<result.input.Length&&result.input[cursor].tick==beat){
                            var input=result.input[cursor++];
                            if(input.half<0||input.half>=mason.Pieces.Count||mason.Pieces[input.half].Brick.Id!=input.brick||
                                !float.IsFinite(input.impulse.sqrMagnitude)||input.impulse.sqrMagnitude<.0001f||
                                !float.IsFinite(input.wallLocalPoint.sqrMagnitude))
                                throw new InvalidDataException($"Invalid contact in {run.id} at {input.tick}, half {input.half}.");
                            var piece=mason.Pieces[input.half];
                            result.inputImpulseNs+=input.impulse;
                            var contact=new GroundPushContact(piece.Hull,mason.Root.TransformPoint(input.wallLocalPoint),
                                input.impulse,input.impact,input.urgency);
                            if(input.impact){impactPatch.Add(contact);continue;}
                            DeliverImpact();
                            RoutePush(contact);
                        }
                        DeliverImpact();
                        if(!pushing)FlushPush();
                        if(result.firstMortarTick<0&&mason.TrialBrokenMortar().Length!=0)result.firstMortarTick=beat;
                        if(result.firstSplitTick<0&&mason.SplitBricks>0)result.firstSplitTick=beat;
                        if(result.firstReleaseTick<0&&mason.Free>0)result.firstReleaseTick=beat;
                        Physics.SyncTransforms();
                        yield return step;
                        for(int substep=1;substep<framesPerContact;substep++){
                            collection.Pose(FixtureTime,pushing);
                            Physics.SyncTransforms();
                            yield return step;
                        }
                    }

                    void DeliverImpact()
                    {
                        if(impactPatch.Count==0)return;
                        RouteVehicleImpact(impactPatch,impactPatch[0].Urgency);
                        impactPatch.Clear();
                    }
                }finally{observeMasonryPush=null;}
                result.applied=applied.ToArray();
                result.maxBrickImpulseErrorNs=result.input.Concat(result.applied).Select(hit=>hit.brick).Distinct().Max(brick=>
                    (ImpulseAt(result.input,brick)-ImpulseAt(result.applied,brick)).magnitude);
                result.releasedHalves=mason.Free;
                result.splitBricks=mason.SplitBricks;
                result.brokenMortarBrickIds=mason.TrialBrokenMortar();
                results.Add(result);
            }
            ResetWall();
            report.runs=results.ToArray();
            report.passed=results.All(run=>{
                float tolerance=Mathf.Max(.001f,run.inputImpulseNs.magnitude*.00001f);
                return run.applied.Length>0&&run.maxBrickImpulseErrorNs<=tolerance&&
                    (run.appliedImpulseNs-run.inputImpulseNs).magnitude<=tolerance;
            });
            var name=string.IsNullOrEmpty(inputPath)?"masonry-impact.json":"masonry-impact-replay.json";
            File.WriteAllText(Path.Combine(path,name),JsonUtility.ToJson(report,true));
            masonryImpactPassed=report.passed;

            static Vector3 ImpulseAt(MasonryImpactContact[] contacts,int brick)=>contacts.Where(hit=>hit.brick==brick)
                .Aggregate(Vector3.zero,(sum,hit)=>sum+hit.impulse);

            static MasonryImpactRun[] FixedInputs(Specimen wall)
            {
                var cells=wall.Pieces.Select(p=>p.Brick).Distinct().Where(b=>b.Row==1&&b.Rest.size.x>.5f)
                    .OrderBy(b=>Mathf.Abs(b.Rest.center.x)).Take(2).Select(b=>b.Left).ToArray();
                var runs=new List<MasonryImpactRun>();
                foreach(float dose in new[]{6f,16f}){
                    string speed=dose==6f?"light":"heavy";
                    var contacts=Enumerable.Range(0,16).SelectMany(t=>cells.Select(piece=>new MasonryImpactContact{
                        tick=t,brick=piece.Brick.Id,half=piece.Id,
                        wallLocalPoint=wall.Root.InverseTransformPoint(piece.T.position)-Vector3.forward*.115f,
                        impulse=Vector3.forward*(dose*.5f)
                    })).ToArray();
                    foreach(string id in new[]{"H","S"})runs.Add(new MasonryImpactRun{id=$"{id}-{speed}",wall=id,contacts=contacts});
                }
                return runs.ToArray();
            }
        }

        MasonryVariantCheck CheckMasonryVariants()
        {
            var result=new MasonryVariantCheck();
            var hard=Sample("H").Wall;
            var soft=Sample("S").Wall;
            var pier=Sample("P").Wall;
            result.hExtent=hard.Pieces.Max(p=>p.Brick.Rest.max.x)-hard.Pieces.Min(p=>p.Brick.Rest.min.x);
            result.sExtent=soft.Pieces.Max(p=>p.Brick.Rest.max.x)-soft.Pieces.Min(p=>p.Brick.Rest.min.x);
            result.identicalWallGeometry=hard.Pieces.Count==soft.Pieces.Count&&hard.Pieces.Zip(soft.Pieces,
                (h,s)=>h.Rest==s.Rest&&h.Size==s.Size&&h.Weight==s.Weight&&h.Foot==s.Foot&&
                h.T.GetComponent<MeshFilter>().sharedMesh.bounds==s.T.GetComponent<MeshFilter>().sharedMesh.bounds).All(agrees=>agrees);
            var courses=pier.Pieces.Select(p=>p.Brick).Distinct().GroupBy(b=>b.Row).ToArray();
            result.columnBricks=courses.Sum(row=>row.Count());
            result.columnCourses=courses.Length;
            result.columnWidth=pier.Pieces.Max(p=>p.Brick.Rest.max.x)-pier.Pieces.Min(p=>p.Brick.Rest.min.x);
            result.columnDepth=pier.Pieces.Max(p=>p.Brick.Rest.max.z)-pier.Pieces.Min(p=>p.Brick.Rest.min.z);
            result.columnAlternates=courses.Length==8&&courses.All(row=>row.Count()>=10&&row.All(brick=>
                Mathf.Abs(Mathf.Abs(Vector3.Dot(brick.Rotation*Vector3.right,Vector3.right))-(row.Key%2==0?1f:0f))<.001f));
            var held=pier.Pieces.First(p=>p.Brick.Row==1&&p.Brick.Rest.max.x>.56f);
            result.columnHoldsUntilHit=pier.CheckInitialMasonrySupport();
            for(int i=0;i<3;i++)pier.Strike(held,held.T.position+Vector3.right*.04f,Vector3.left,12);
            result.columnSplits=pier.SplitBricks==1;

            // Two identical, relatively concentrated blows at each of three
            // bricks. A fixture's rest-space sites and the input power agree.
            Shoot(hard);
            Shoot(soft);
            result.hSplit=hard.SplitBricks;
            result.sSplit=soft.SplitBricks;
            ResetWall();
            hard=Sample("H").Wall;
            soft=Sample("S").Wall;
            result.hFirstRelease=Push(hard);
            result.sFirstRelease=Push(soft);
            result.hReleased=hard.Free;result.sReleased=soft.Free;
            ResetWall();
            result.passed=result.identicalWallGeometry&&result.columnAlternates&&result.columnHoldsUntilHit&&result.columnSplits&&
                result.sSplit>result.hSplit&&result.sFirstRelease>0&&
                (result.hFirstRelease==0||result.sFirstRelease<result.hFirstRelease)&&result.sReleased>=result.hReleased;
            return result;

            ConcreteWallRuntime Sample(string id)=>collection.Entries.Single(e=>e.Id==id).Structure;
            static void Shoot(Specimen wall)
            {
                var row=wall.Pieces.Select(p=>p.Brick).Distinct().Where(b=>b.Row==3&&b.Rest.size.x>.5f).Take(3);
                foreach(var cell in row)for(int shot=0;shot<2;shot++){
                    var piece=cell.Left;
                    wall.Strike(piece,piece.T.position+Vector3.back*.115f,Vector3.forward,12);
                }
            }
            int Push(Specimen wall)
            {
                var row=wall.Pieces.Select(p=>p.Brick).Distinct().Where(b=>b.Row==1&&b.Rest.size.x>.5f).Take(3).ToArray();
                int first=0;
                for(int beat=1;beat<=24;beat++){
                    var p=row[(beat-1)%row.Length].Left;
                    var point=p.T.position+Vector3.back*.115f;
                    RoutePush(new GroundPushContact(p.Hull,point,Vector3.forward*(FullPushDose*4f/34f)));
                    FlushPush();
                    if(first==0&&wall.Free>0)first=beat;
                }
                return first;
            }
        }
    }
}
