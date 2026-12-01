using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class MountedSample
        {
            public string id, zone, source;
            public int renderers, colliders;
            public Vector3 position;
            public bool impactBound;
        }
        [Serializable] sealed class LoadReport
        {
            public bool passed, interactionPlayed, hPushTiming, tankLoaded, tankDriveAndHit, tankCrossedLooseBrick;
            public int tankRenderers;
            public string tankVersion, tankPackageSha256;
            public float looseBrickHeight, tankPeakHeight, tankFinalHeight, tankDistanceAfterBrick, looseBrickDrift, brickTilt, brickMinGearGap;
            public bool flatTrackContact;
            public CameraClearanceCheck camera;
            public MasonryVariantCheck masonry;
            public bool masonryImpact;
            public bool rubbleSupport;
            public int planeSamples;
            public double planeMeanMs;
            public float flatGapError;
            public DropCheck lowDrop,highDrop;
            public int scenes, originalFixtures, originalWallPieces, shots;
            public MountedSample[] samples;
        }
        [Serializable] sealed class DropCheck
        {
            public bool passed,settledStayedInWorld;
            public int airBeat,contactBeat,releaseBeat,settledBeat,contactSide,detachedSide,originalLeft,originalRight,looseShoes;
            public float deckHeight,rampTilt,landingSpeed,releaseSpeed,settledSpeed,travelAfterRelease,endX,endHeight;
            public string residueId,lastBlock;
        }

        IEnumerator VerifyLoad(string path)
        {
            Directory.CreateDirectory(path);
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            yield return null;
            var args=Environment.GetCommandLineArgs();
            int impactArg=Array.IndexOf(args,"--testground-masonry-input");
            string impactInput=impactArg<0?null:args[impactArg+1];
            if(Array.IndexOf(args,"--testground-masonry-only")>=0){
                yield return VerifyMasonryImpactSet(path,impactInput);
                Debug.Log("TESTGROUND_MASONRY_IMPACT "+masonryImpactPassed);
                Application.Quit(masonryImpactPassed?0:1);
                yield break;
            }
            var report=new LoadReport{
                scenes=SceneManager.sceneCount,originalFixtures=fixtures.Count,originalWallPieces=wall.Pieces.Count,
                shots=record.Count,interactionPlayed=record.Count>0,
                samples=collection.Entries.Select(e=>new MountedSample{
                    id=e.Id,zone=e.Zone,source=e.Source,position=e.Root.position,
                    renderers=e.Renderers,colliders=e.Hulls,
                    impactBound=e.Root.GetComponentsInChildren<Collider>().Any(c=>c.enabled&&
                        (e.Structure!=null?(TryPiece(c,out var piece)&&piece.Owner==e.Structure.Wall)||
                            (TryRebarContact(c,c.bounds.center,out var rod)&&rod.Piece.Owner==e.Structure.Wall):
                            e.Impact!=null&&TrySample(c,out var mounted)&&mounted==e))
                }).ToArray()
            };
            report.hPushTiming=WriteMasonryTimingProof(path);
            report.tankVersion=vehicle.Version;report.tankPackageSha256=vehicle.Digest;report.tankRenderers=vehicle.Renderers;
            report.tankLoaded=vehicle.Renderers==203&&vehicle.Version=="t34-game-candidate-v2-8"&&vehicle.Muzzle&&
                vehicle.Digest=="2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509";
            report.tankDriveAndHit=CheckTankControls();
            CheckFlatTrackContact(report);
            yield return CheckTankLooseBrick(report);
            report.lowDrop=CheckTankDrop(LowCourseZ,LowCourseY,false);
            report.highDrop=CheckTankDrop(HighCourseZ,HighCourseY,true);
            report.camera=CheckChaseCamera();
            report.masonry=CheckMasonryVariants();
            yield return VerifyMasonryImpactSet(path,impactInput);
            report.masonryImpact=masonryImpactPassed;
            yield return VerifyRubble(path);
            report.rubbleSupport=rubblePassed;
            yield return VerifyStrandBending(path);
            yield return VerifyRebarSupports(path);
            bool concreteCourse=VerifyConcreteCourse(path);
            report.passed=report.tankLoaded&&report.tankDriveAndHit&&report.tankCrossedLooseBrick&&report.flatTrackContact&&
                report.lowDrop.passed&&report.highDrop.passed&&report.camera.passed&&report.masonry.passed&&report.masonryImpact&&report.hPushTiming&&report.rubbleSupport&&
                strandBendingPassed&&rebarSupportsPassed&&concreteCourse&&report.scenes==1&&report.originalFixtures==4&&report.originalWallPieces==180&&
                report.samples.Select(s=>s.id).SequenceEqual(new[]{"A","B","C","D","E","F","G","H","S","P"})&&
                report.samples.All(s=>s.renderers>0&&s.colliders>0&&s.impactBound)&&
                report.samples.Count(s=>s.zone=="brick")==7&&report.samples.Count(s=>s.zone=="rail")==1&&
                report.samples.Count(s=>s.zone=="misc")==2&&report.shots==0;
            var point=new Vector3(2.5f,25,-23);
            eye.transform.SetPositionAndRotation(point,Quaternion.LookRotation(new Vector3(0,.55f,5f)-point));
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(path,"blind-yard.jpg"),image.EncodeToJPG(92));
            Destroy(image);
            File.WriteAllText(Path.Combine(path,"mounted-assets.json"),JsonUtility.ToJson(report,true));
            Debug.Log("TESTGROUND_LOAD_ONLY "+report.passed);
            Application.Quit(report.passed?0:1);
        }

        [Serializable] sealed class CourseDamageReceipt
        {
            public bool passed, lowRampHit, highSupportHit, highDeckHit, highDeckReleased;
            public int lowPieces,highPieces,lowSupports,highSupports,liveRods;
        }

        bool VerifyConcreteCourse(string path)
        {
            var low=courses[0].Wall;var high=courses[1].Wall;
            var report=new CourseDamageReceipt{
                lowPieces=low.Pieces.Count,highPieces=high.Pieces.Count,
                lowSupports=low.Pieces.Count(piece=>piece.T.name=="无筋混凝土支撑"),
                highSupports=high.Pieces.Count(piece=>piece.T.name=="无筋混凝土支撑"),
                liveRods=low.LiveRodCount+high.LiveRodCount};
            bool Hit(Specimen.Piece piece,Vector3 direction){
                var ray=new Ray(piece.Hull.bounds.center-direction*4,direction);
                return piece.Hull.Raycast(ray,out var hit,5)&&ToyTap(hit.collider,hit.point,direction,34);
            }
            var lowRamp=low.Pieces.First(piece=>piece.T.name=="混凝土坡道");
            report.lowRampHit=Hit(lowRamp,Vector3.down)&&lowRamp.Hits==1;
            var support=high.Pieces.Last(piece=>piece.T.name=="无筋混凝土支撑");
            report.highSupportHit=Hit(support,Vector3.back)&&support.Group;
            Physics.SyncTransforms();
            var deck=high.Pieces.Last(piece=>piece.T.name=="混凝土台板");
            report.highDeckHit=Hit(deck,Vector3.down)&&deck.Hits==1;
            report.highDeckReleased=deck.Group;
            report.passed=report.liveRods==0&&report.lowSupports>0&&report.highSupports>0&&
                report.lowRampHit&&report.highSupportHit&&report.highDeckHit&&report.highDeckReleased;
            File.WriteAllText(Path.Combine(path,"concrete-course.json"),JsonUtility.ToJson(report,true));
            ResetWall();
            return report.passed;
        }

        IEnumerator VerifySharedTank(string path)
        {
            Directory.CreateDirectory(path);
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            yield return null;
            var start=new Vector3(-10,0,-7);
            vehicle.ResetAt(start,0);
            vehicle.Driving=false;
            var centre=vehicle.SeatFoot;
            var above=new Vector3(centre.x,1.21f,centre.z);
            var below=new Vector3(centre.x,.94f,centre.z);
            bool closed=!vehicle.TryBoard(above,below,-.27f,out _);
            vehicle.ToggleHatch();
            for(int i=0;i<9;i++)vehicle.Fixed(GroundWalker.Step,_=>false);
            bool outside=!vehicle.TryBoard(above+Vector3.right*.45f,below+Vector3.right*.45f,-.27f,out _);
            bool landing=AcceptTankLanding(above,below,-.27f);
            var entry=boardingFrom;
            for(int i=0;i<24;i++)AnimateTankBoarding();
            bool recovered=vehicle.Driving && riderSeated;
            Look();
            yield return new WaitForEndOfFrame();
            Save("seat.png");
            vehicle.Input(0,0,start+new Vector3(0,.82f,8),true,false);
            for(int i=0;i<6;i++)vehicle.Fixed(GroundWalker.Step,_=>false);
            yield return new WaitForEndOfFrame();
            Save("shot.png");
            firstPerson=true;
            Look();
            AnimateTankBoarding();
            yield return new WaitForEndOfFrame();
            Save("shot-first-person.png");
            bool cameraSwitch=vehicle.Shots==1 && Vector3.Distance(eye.transform.position,vehicle.SeatFoot)>.80f &&
                Vector3.Distance(eye.transform.position,vehicle.SeatFoot)<1.0f;
            for(int i=0;i<45;i++)vehicle.Fixed(GroundWalker.Step,_=>false);
            var surface=vehicle.LastShellContact;
            bool ground=surface && surface.name=="地面";
            var remnants=FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(node=>node.name=="Grounded registered dart 1").ToArray();
            bool retained=remnants.Length==1 && remnants[0].GetComponentsInChildren<MeshRenderer>().Length==2;
            var roundPosition=retained?remnants[0].position:Vector3.zero;
            vehicle.ResetAt(start,0);
            bool wall=CheckTankControls();
            bool passed=closed&&outside&&landing&&recovered&&ground&&retained&&wall&&cameraSwitch;
            var report=new SharedTankReport {
                passed=passed,closed=closed,outside=outside,landing=landing,recovered=recovered,wall=wall,ground=ground,retained=retained,
                entry=entry,seat=centre,roundPosition=roundPosition,
                cameraSwitch=cameraSwitch,version=vehicle.Version,packageSha256=vehicle.Digest,shotRevision=RegisteredTankShot.Revision
            };
            File.WriteAllText(Path.Combine(path,"shared-t34.json"),JsonUtility.ToJson(report,true));
            Debug.Log("TESTGROUND_SHARED_T34 "+passed);
            Application.Quit(passed?0:1);

            void Save(string file)
            {
                var image=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(path,file),image.EncodeToPNG());
                Destroy(image);
            }
        }

        [Serializable] sealed class SharedTankReport
        {
            public bool passed,closed,outside,landing,recovered,wall,ground,retained,cameraSwitch;
            public Vector3 entry,seat,roundPosition;
            public string version,packageSha256,shotRevision;
        }

        bool CheckTankControls()
        {
            var from=vehicle.Position;
            var target=GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name="CI contact target";
            target.transform.position=from+new Vector3(0,.68f,3.70f);
            target.transform.localScale=new Vector3(3,1.3f,.19f);
            target.GetComponent<Renderer>().enabled=false;
            Physics.SyncTransforms();
            var sight=target.transform.position+Vector3.right*.30f;
            vehicle.Input(0,0,sight,true,false);
            for(int i=0;i<35;i++)vehicle.Fixed(GroundWalker.Step,_=>false);
            bool fired=vehicle.Shots==1&&vehicle.LastShellContact==target.GetComponent<Collider>();
            vehicle.Input(1,0,sight,false,false);
            for(int i=0;i<40;i++)vehicle.Fixed(GroundWalker.Step,_=>false);
            bool stopped=vehicle.Position.z>from.z+.65f&&vehicle.Position.z<target.transform.position.z-.45f&&Mathf.Abs(vehicle.Speed)<.01f;
            vehicle.Reset();
            target.SetActive(false);Destroy(target);
            Physics.SyncTransforms();
            return fired&&stopped;
        }

        IEnumerator CheckTankLooseBrick(LoadReport report)
        {
            var specimen=collection.Entries.Single(e=>e.Id=="H").Structure.Wall;
            var unit=specimen.Pieces.Select(p=>p.Brick).First(b=>b!=null&&b.Row==0&&b.Rest.size.x>.35f);
            var start=vehicle.Position;
            var brick=new GameObject("CI loose H brick");
            const int side=1;
            brick.transform.position=start+new Vector3(vehicle.TrackCentre(side),.004f,2.02f);
            var body=brick.AddComponent<Rigidbody>();
            body.mass=unit.Left.Mass+unit.Right.Mass;
            foreach(var source in new[]{unit.Left,unit.Right}){
                var halfBrick=new GameObject("CI original brick half");
                halfBrick.transform.SetParent(brick.transform,false);
                halfBrick.transform.localPosition=source.Rest-new Vector3(unit.Rest.center.x,unit.Rest.min.y,unit.Rest.center.z);
                foreach(var hull in source.T.GetComponents<MeshCollider>()){
                    var copy=halfBrick.AddComponent<MeshCollider>();
                    copy.convex=true;copy.sharedMesh=hull.sharedMesh;copy.sharedMaterial=hull.sharedMaterial;
                    copy.contactOffset=hull.contactOffset;
                }
            }
            Physics.SyncTransforms();
            for(int i=0;i<12;i++)yield return new WaitForFixedUpdate();
            var origin=body.position;
            var brickHulls=brick.GetComponentsInChildren<Collider>();
            report.looseBrickHeight=brickHulls.Max(c=>c.bounds.max.y);
            report.brickMinGearGap=1;
            var aim=start+Vector3.forward*20;
            vehicle.Input(1,0,aim,false,false);
            for(int i=0;i<48;i++){
                vehicle.Fixed(GroundWalker.Step,_=>false);
                report.tankPeakHeight=Mathf.Max(report.tankPeakHeight,vehicle.Position.y);
                report.brickTilt=Mathf.Max(report.brickTilt,Vector3.Angle(Vector3.up,vehicle.GroundUp));
                foreach(var surface in brickHulls){
                    var point=surface.bounds.center;
                    if(Mathf.Abs(vehicle.Position.z-point.z)<1.15f)
                        report.brickMinGearGap=Mathf.Min(report.brickMinGearGap,vehicle.MeasurePatchGap(surface,point,side));
                }
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                if(vehicle.Position.z>origin.z+1.25f&&vehicle.Position.y<.015f)break;
            }
            report.tankFinalHeight=vehicle.Position.y;
            report.tankDistanceAfterBrick=vehicle.Position.z-origin.z;
            report.looseBrickDrift=Vector3.Distance(origin,body.position);
            report.tankCrossedLooseBrick=report.looseBrickHeight>.15f&&report.tankPeakHeight>=.065f&&report.brickTilt>2&&
                report.tankDistanceAfterBrick>1.25f&&report.tankFinalHeight<.015f&&report.looseBrickDrift<.08f&&
                report.brickMinGearGap>=-.025f&&report.brickMinGearGap<.03f;
            vehicle.Reset();
            brick.SetActive(false);Destroy(brick);
            Physics.SyncTransforms();
        }

        void CheckFlatTrackContact(LoadReport report)
        {
            vehicle.ResetAt(new Vector3(-13f,0,-8f),90);
            vehicle.Input(1,0,new Vector3(15,.8f,-8),false,false);
            for(int i=0;i<100;i++){
                vehicle.Fixed(GroundWalker.Step,_=>false);
                float gap=vehicle.MeasureFlatGearGap();
                report.flatGapError=Mathf.Max(report.flatGapError,Mathf.Abs(gap-.003f));
            }
            report.planeSamples=vehicle.ProjectionCount;
            report.planeMeanMs=vehicle.ProjectionTicks*1000.0/System.Diagnostics.Stopwatch.Frequency/Math.Max(1,report.planeSamples);
            report.flatTrackContact=report.planeSamples==100&&report.flatGapError<.001f&&vehicle.DetachedSide<0;
            vehicle.Reset();
        }

        DropCheck CheckTankDrop(float lane,float height,bool breakTrack)
        {
            var result=new DropCheck{deckHeight=height};
            vehicle.ResetAt(new Vector3(CourseStartX-1.60f,0,lane),90);
            vehicle.Input(1,0,new Vector3(15,1,lane),false,false);
            Transform firstLink=null;
            Vector3 resting=default;
            for(int i=0;i<130;i++){
                vehicle.Fixed(GroundWalker.Step,_=>false);
                if(vehicle.Position.x<CourseDropX)
                    result.rampTilt=Mathf.Max(result.rampTilt,Vector3.Angle(vehicle.GroundUp,Vector3.up));
                if(vehicle.SettledBeat>0&&firstLink==null){
                    firstLink=vehicle.ResidueRoot.GetChild(0);resting=firstLink.position;
                }
                if(vehicle.Position.x>5.8f)break;
            }
            result.airBeat=vehicle.AirborneBeat;result.contactBeat=vehicle.LandingBeat;result.releaseBeat=vehicle.ReleaseBeat;
            result.settledBeat=vehicle.SettledBeat;result.contactSide=vehicle.LandingSide;result.detachedSide=vehicle.DetachedSide;
            result.landingSpeed=vehicle.LandingSpeed;result.residueId=vehicle.ResidueId;
            result.releaseSpeed=vehicle.SpeedAtRelease;result.settledSpeed=vehicle.Speed;
            result.endX=vehicle.Position.x;result.endHeight=vehicle.Position.y;
            result.lastBlock=vehicle.LastBlock;
            result.travelAfterRelease=vehicle.Position.x-vehicle.ReleasePosition.x;
            int left=vehicle.TrackCentre(0)<0?0:1;
            result.originalLeft=vehicle.RetainedShoes(left);result.originalRight=vehicle.RetainedShoes(1-left);
            result.looseShoes=vehicle.ResidueRoot?vehicle.ResidueRoot.childCount:0;
            result.settledStayedInWorld=firstLink&&Vector3.Distance(firstLink.position,resting)<.00001f;
            bool landed=vehicle.Position.x>4&&result.rampTilt>(breakTrack?7:1)&&result.airBeat>0&&
                result.contactBeat>result.airBeat&&result.landingSpeed>0;
            result.passed=landed&&(breakTrack?
                result.contactSide==left&&result.contactSide==result.detachedSide&&result.releaseBeat==result.contactBeat&&
                result.settledBeat>result.releaseBeat&&result.looseShoes==67&&result.originalLeft+result.originalRight==67&&
                result.settledStayedInWorld&&result.travelAfterRelease>1&&result.settledSpeed<result.releaseSpeed*.55f:
                result.detachedSide<0&&result.releaseBeat==0&&result.originalLeft==67&&result.originalRight==67);
            vehicle.Reset();
            return result;
        }
    }
}
