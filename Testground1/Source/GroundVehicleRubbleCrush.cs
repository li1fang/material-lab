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
        const float CrushBrakeZ=-6.065f, ModelMassKg=GroundVehicle.ContactMassKg, LowShare=.075f, HighShare=.21f;
        const float MinCrushN=55f, RequiredLoadS=.96f, ReleaseEarlyS=.32f, ObserveLowS=1.20f;
        const float MaxPreSplitDrift=.005f, PressGapLimit=.012f;
        static float TreadLoad(bool light=false)=>ModelMassKg*Physics.gravity.magnitude*(light?LowShare:HighShare);
        static float AboveCrushThreshold(float previous,float force,float dt)=>force>MinCrushN?previous+dt:0;
        static bool ReadyToCrush(float seconds)=>seconds+.00001f>=RequiredLoadS;
        static readonly string[] CrushNames={"轻载不裂","持续停压","中途驶离"};
        static readonly string[] CrushIds={"light","sustained","interrupted"};
        enum PressPhase { Approach, Holding, Departing, Complete }

        [Serializable] sealed class PressureSample
        {
            public int tick,piece_id;
            public float dt_s,t_s,normal_force_n,continuous_above_s,gap_m;
            public Vector3 point_world_m,normal_world,force_world_n;
            public string side,patch_id,shape_id,contact_part,rubble_instance_id,vehicle_id;
        }

        [Serializable] sealed class PressCase
        {
            public string id,loadedImage,afterImage,fractureShape;
            public Vector3 mountedOrigin,fracturePosition;
            public int firstLoadTick,driveOffTick,lastLoadTick,fractureTick,contactEndTick,endTick;
            public int finalBodyCount,lateralPushesBeforeBreak;
            public float requestedN,totalLoadedS,maxContinuousAboveS,speedAtFracture,finalZ;
            public float preSplitDriftM,finalMeanDriftM,relativeSplitM,splitMassKg,mountedMassKg;
            public bool fractured,passed,crossed,bandIntact;
            public List<PressureSample> loads=new();
        }

        [Serializable] sealed class PressReport
        {
            public string version,vehicleSha,unity,rubblePackage=SPackage,rubbleArchiveSha=SArchiveSha,geometrySha=SGeometrySha;
            public string load_source="estimated: testground-s12-bearing-v1";
            public string damage_model="experimental normal-load seam rule; parameters are Testground values";
            public string normal_force_unit="N",duration_unit="s";
            public float referenceMassKg=ModelMassKg,thresholdN=MinCrushN,requiredAboveS=RequiredLoadS;
            public float lowShare=LowShare,highShare=HighShare;
            public int renderers,leftShoes,rightShoes;
            public bool passed;
            public PressCase[] cases;
        }

        bool rubbleCrushMode;
        int crushIndex,crushTick,afterBreakTick;
        float pressStartAt,aboveSeconds,presentLoad,crushAdvanceAt;
        PressPhase pressPhase;
        PressCase crushCase;
        CrossingContact pendingSplit;
        readonly PressCase[] crushCases=new PressCase[CrushIds.Length];
        readonly Dictionary<int,Rigidbody> daughterBodies=new();
        Vector3[] originalPartPositions;

        void StartCrush(int index)
        {
            rubbleCrushMode=true;
            crushIndex=index;
            StartCrossing(1);
            daughterBodies.Clear();
            pendingSplit=null;
            originalPartPositions=crossingBrick.transform.Cast<Transform>().Select(piece=>piece.position).ToArray();
            crushTick=afterBreakTick=0;
            pressStartAt=aboveSeconds=presentLoad=0;
            pressPhase=PressPhase.Approach;
            crushCase=new PressCase{
                id=CrushIds[index], requestedN=TreadLoad(index==0),
                mountedOrigin=crossingBody.position,mountedMassKg=crossingBody.mass
            };
            crushCases[index]=crushCase;
            PositionCrushCamera();
        }

        void PositionCrushCamera()
        {
            var focus=new Vector3(RubbleStart.x-.28f,.37f,Mathf.Lerp(BrickZ,vehicle.Position.z,.54f));
            var at=focus+new Vector3(-3.42f,1.44f,-1.72f);
            eye.fieldOfView=45;
            eye.transform.SetPositionAndRotation(at,Quaternion.LookRotation(focus-at));
        }

        void UpdateCrush()
        {
            PositionCrushCamera();
            if(Input.GetKeyDown(KeyCode.Space)&&pressPhase!=PressPhase.Complete)crossingPaused=!crossingPaused;
            if(Input.GetKeyDown(KeyCode.R)){crossingAutomatic=false;StartCrush(crushIndex);}
            for(int i=0;i<CrushIds.Length;i++)
                if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i))){crossingAutomatic=false;StartCrush(i);}
            if(Input.GetKeyDown(KeyCode.Return)){crossingAutomatic=true;StartCrush(0);}
        }

        void InspectCrushPush(GroundPushContact push)
        {
            if(rubbleCrushMode&&crushCase!=null&&!crushCase.fractured&&crossingShapes.ContainsKey(push.Collider))
                crushCase.lateralPushesBeforeBreak++;
        }

        void AdvanceCrush()
        {
            if(crossingPaused)return;
            if(pressPhase==PressPhase.Complete)
            {
                if(!crossingAutomatic||Time.time<crushAdvanceAt)return;
                if(crushIndex+1<CrushIds.Length){StartCrush(crushIndex+1);return;}
                crossingAutomatic=false;
                if(crossingProof!=null)WriteCrushReport();
                return;
            }

            crushTick++;
            float now=crushTick*Time.fixedDeltaTime;
            float throttle=pressPhase switch{
                PressPhase.Approach when vehicle.Position.z<CrushBrakeZ=>Throttle,
                PressPhase.Departing when vehicle.Position.z<FinishZ=>Throttle,
                _=>0
            };
            vehicle.Input(throttle,0,RubbleStart+Vector3.forward*20,false,false);
            vehicle.Fixed(Time.fixedDeltaTime,_=>false);
            presentLoad=0;
            if(pressPhase==PressPhase.Approach && vehicle.Position.z>=CrushBrakeZ && vehicle.Speed<.01f)
            {
                pressStartAt=now;
                pressPhase=PressPhase.Holding;
            }
            if(!crushCase.fractured)
            {
                var drift=crossingBody.position-crushCase.mountedOrigin;
                crushCase.preSplitDriftM=Mathf.Max(crushCase.preSplitDriftM,new Vector2(drift.x,drift.z).magnitude);
                if(pendingSplit!=null)
                {
                    SplitLoadedBrick(pendingSplit);
                    pendingSplit=null;
                }
                else if(pressPhase!=PressPhase.Approach)ApplyCrushLoad(now);
            }
            if(pressPhase==PressPhase.Holding)
            {
                bool leave=crushIndex==0?now-pressStartAt>=ObserveLowS:
                    crushIndex==2?now-pressStartAt>=ReleaseEarlyS:
                    crushCase.fractured&&crushTick>=afterBreakTick;
                if(leave)
                {
                    crushCase.driveOffTick=crushTick;
                    pressPhase=PressPhase.Departing;
                }
            }
            if((pressPhase==PressPhase.Departing&&vehicle.Position.z>=FinishZ&&vehicle.Speed<.01f)||now>=9f)
                CloseCrushCase();
        }

        void ApplyCrushLoad(float now)
        {
            var sample=ReadCrossingSample(crushTick);
            var support=sample.supports.Where(hit=>hit.gap_m>=-.006f&&hit.gap_m<=PressGapLimit&&hit.normal_world.y>.93f)
                .OrderBy(hit=>Mathf.Abs(hit.gap_m)).FirstOrDefault();
            if(support==null)
            {
                if(crushCase.lastLoadTick==crushTick-1&&crushCase.lastLoadTick>0)crushCase.contactEndTick=crushTick;
                aboveSeconds=0;
                return;
            }

            presentLoad=crushCase.requestedN;
            float dt=Time.fixedDeltaTime;
            var force=-support.normal_world*presentLoad;
            crossingBody.AddForceAtPosition(force,support.point_world_m,ForceMode.Force);
            aboveSeconds=AboveCrushThreshold(aboveSeconds,presentLoad,dt);
            crushCase.maxContinuousAboveS=Mathf.Max(crushCase.maxContinuousAboveS,aboveSeconds);
            crushCase.totalLoadedS+=dt;
            crushCase.lastLoadTick=crushTick;
            if(crushCase.firstLoadTick==0)
            {
                crushCase.firstLoadTick=crushTick;
                if(crossingProof!=null)StartCoroutine(CaptureCrush(crushCase,false));
            }
            crushCase.loads.Add(new PressureSample{
                tick=crushTick,t_s=now,dt_s=dt,normal_force_n=presentLoad,continuous_above_s=aboveSeconds,gap_m=support.gap_m,
                point_world_m=support.point_world_m,normal_world=support.normal_world,force_world_n=force,
                side=support.side,patch_id=support.patch_id,shape_id=support.shape_id,piece_id=support.piece_id,
                contact_part=support.contact_part,rubble_instance_id=crushCase.id+"/S",vehicle_id=support.vehicle_id
            });
            if(ReadyToCrush(aboveSeconds))pendingSplit=support;
        }

        [Serializable] sealed class WallPressureEvent
        {
            public int tick,brick,half,patch;
            public float forceN,loadedSeconds,gapM;
            public Vector3 point,normal;
            public bool crushed,separated;
        }

        readonly Dictionary<Specimen.MasonryUnit,(int lastTick,float seconds)> wallPressureTime=new();
        readonly HashSet<(Specimen.MasonryUnit brick,int side)> wallPressureSides=new();

        void ReadWallPressure(WallDriveResult row)
        {
            if(vehicle.DetachedSide>=0)return;
            wallPressureSides.Clear();
            int first=row.pressure.Count;
            var crushed=new Dictionary<int,Specimen.Piece>();
            for(int patch=0;patch<4;patch++){
                var probe=vehicle.SupportProbe(patch);
                if(!probe.collider||!vehicle.IsActiveSupport(patch,PressGapLimit)||
                    !TryPiece(probe.collider,out var piece)||((candidate||factoryPlaster)?!piece.Owner.IsSoftMasonry:piece.Owner!=wallDriveSample)||
                    !piece.Group||piece.Group.isKinematic||!piece.Owner.CanCrushMasonry(piece))continue;
                float gap=vehicle.ActualRubbleGap(probe.collider,patch/2,out var contact,true)*contact.normal.y;
                if(!float.IsFinite(gap)||gap<-.006f||gap>PressGapLimit||contact.normal.y<=.93f||
                    !wallPressureSides.Add((piece.Brick,patch/2)))continue;
                float load=TreadLoad();
                wallPressureTime.TryGetValue(piece.Brick,out var prior);
                float duration=prior.lastTick==wallLastBeat?prior.seconds:
                    AboveCrushThreshold(prior.lastTick==wallLastBeat-1?prior.seconds:0,load,GroundWalker.Step);
                wallPressureTime[piece.Brick]=(wallLastBeat,duration);
                bool crush=ReadyToCrush(duration)&&piece.Owner.OpenCrushedMasonrySeam(piece);
                var observed=new WallPressureEvent{tick=wallLastBeat,brick=piece.Brick.Id,half=piece.Id,patch=patch,
                    forceN=load,loadedSeconds=duration,gapM=gap,point=contact.point,normal=contact.normal,
                    crushed=crush};
                row.pressure.Add(observed);
                row.peakContinuousPressureS=Mathf.Max(row.peakContinuousPressureS,duration);
                if(crush)crushed.Add(row.pressure.Count-1,piece);
                if(crush&&row.firstPressureCrushTick==0)row.firstPressureCrushTick=wallLastBeat;
            }
            if(crushed.Count==0)return;
            foreach(var owner in crushed.Values.Select(p=>p.Owner).Distinct())owner.ResolveMasonryPush();
            Physics.SyncTransforms();
            foreach(var entry in crushed){
                var unit=entry.Value.Brick;
                row.pressure[entry.Key].separated=unit.Left.Group!=unit.Right.Group;
            }
        }

        void SplitLoadedBrick(CrossingContact support)
        {
            var bodies=rubbleIntake.states.Single(state=>state.phase=="half-support").bodies;
            var pieces=crossingShapes.GroupBy(item=>item.Value.part).ToArray();
            var parts=pieces.Select(group=>new{
                id=group.Key,transform=group.First().Key.transform,
                velocity=crossingBody.GetPointVelocity(group.First().Key.transform.position)
            }).ToArray();
            var spin=crossingBody.angularVelocity;
            crushCase.fractured=true;
            crushCase.fractureTick=crushTick;
            crushCase.fractureShape=support.shape_id;
            crushCase.fracturePosition=crossingBody.position;
            crushCase.speedAtFracture=Mathf.Abs(vehicle.Speed);
            crossingBody.isKinematic=true;
            foreach(var part in parts)
            {
                var properties=bodies.Single(body=>body.members.Length==1&&body.members[0]==part.id);
                var body=part.transform.gameObject.AddComponent<Rigidbody>();
                body.mass=properties.massKg;
                body.linearDamping=properties.linearDamping;
                body.angularDamping=properties.angularDamping;
                body.linearVelocity=part.velocity;
                body.angularVelocity=spin;
                daughterBodies.Add(part.id,body);
                crushCase.splitMassKg+=body.mass;
            }
            Physics.SyncTransforms();
            afterBreakTick=crushTick+Mathf.CeilToInt(.65f/Time.fixedDeltaTime);
            Debug.Log($"RUBBLE_PRESS fracture tick={crushTick} shape={support.shape_id} continuous={aboveSeconds:F2}s daughters={daughterBodies.Count}");
            if(crossingProof!=null)StartCoroutine(CaptureCrush(crushCase,true));
        }

        void CloseCrushCase()
        {
            crushCase.endTick=crushTick;
            crushCase.finalZ=vehicle.Position.z;
            crushCase.crossed=pressPhase==PressPhase.Departing&&vehicle.Position.z>=FinishZ;
            crushCase.bandIntact=vehicle.DetachedSide<0;
            crushCase.finalBodyCount=crossingShapes.Keys.Select(collider=>collider.attachedRigidbody).Distinct().Count();
            var parts=crossingBrick.transform.Cast<Transform>().ToArray();
            var d1=parts[0].position-originalPartPositions[0];
            var d2=parts[1].position-originalPartPositions[1];
            var average=(d1+d2)*.5f;
            crushCase.finalMeanDriftM=new Vector2(average.x,average.z).magnitude;
            crushCase.relativeSplitM=(d1-d2).magnitude;
            bool observed=crushCase.crossed&&crushCase.bandIntact&&crushCase.preSplitDriftM<=MaxPreSplitDrift&&
                crushCase.lateralPushesBeforeBreak==0&&crushCase.firstLoadTick!=0;
            crushCase.passed=observed&&(crushIndex switch{
                0 => !crushCase.fractured&&crushCase.totalLoadedS>=1f&&crushCase.finalBodyCount==1,
                1 => crushCase.fractured&&crushCase.finalBodyCount==2&&crushCase.speedAtFracture<.01f&&
                     Mathf.Abs(crushCase.splitMassKg-crushCase.mountedMassKg)<.001f&&crushCase.maxContinuousAboveS+.00001f>=RequiredLoadS,
                _ => !crushCase.fractured&&crushCase.finalBodyCount==1&&crushCase.totalLoadedS>=.23f&&
                     crushCase.maxContinuousAboveS<RequiredLoadS&&crushCase.contactEndTick>crushCase.driveOffTick
            });
            pressPhase=PressPhase.Complete;
            crushAdvanceAt=Time.time+(crossingProof==null?2f:.35f);
            if(crossingProof!=null&&crushIndex!=1)StartCoroutine(CaptureCrush(crushCase,true));
            Debug.Log($"RUBBLE_PRESS case={crushCase.id} pass={crushCase.passed} loaded={crushCase.totalLoadedS:F2}s max={crushCase.maxContinuousAboveS:F2}s split={crushCase.fractured} bodies={crushCase.finalBodyCount} drift={crushCase.preSplitDriftM:F5}");
        }

        IEnumerator CaptureCrush(PressCase result,bool after)
        {
            if(after&&result.fractured)
                for(int i=0;i<9;i++)yield return new WaitForFixedUpdate();
            yield return new WaitForEndOfFrame();
            var name=result.id+(after?"-after.png":"-load.png");
            var screen=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(crossingProof,name),screen.EncodeToPNG());
            Destroy(screen);
            if(after)result.afterImage=name;
            else result.loadedImage=name;
        }

        void WriteCrushReport()
        {
            var report=new PressReport{
                version=vehicle.Version,vehicleSha=vehicle.Digest,unity=Application.unityVersion,
                renderers=vehicle.Renderers,leftShoes=vehicle.RetainedShoes(0),rightShoes=vehicle.RetainedShoes(1),
                cases=crushCases
            };
            report.passed=report.version=="t34-game-candidate-v2-8"&&report.renderers==203&&
                report.leftShoes==67&&report.rightShoes==67&&report.cases.All(item=>item.passed&&item.loadedImage!=null&&item.afterImage!=null);
            File.WriteAllText(Path.Combine(crossingProof,"vehicle-rubble-crush.json"),JsonUtility.ToJson(report,true));
            Debug.Log("TESTGROUND_RUBBLE_PRESS "+report.passed);
            Application.Quit(report.passed?0:1);
        }

        void DrawCrush()
        {
            GUI.skin.font=font;
            GUI.Box(new Rect(14,12,599,165),"");
            GUI.Label(new Rect(28,24,570,28),"T-34 · S 墙原砖持续轮载");
            var state=pressPhase switch{PressPhase.Approach=>"驶近",PressPhase.Holding=>"停压",PressPhase.Departing=>"驶离",_=>"完成"};
            GUI.Label(new Rect(28,54,560,25),$"{crushIndex+1}/3  {CrushNames[crushIndex]}   {(crossingPaused?"暂停":state)}");
            GUI.Label(new Rect(28,82,570,25),$"估算轮载 {presentLoad:F0} N    累计 {crushCase.totalLoadedS:F2} s    连续超阈值最长 {crushCase.maxContinuousAboveS:F2} s");
            var damage=crushCase.fractured?"已裂开 · 24、25 独立":"整砖 · 24、25 相连";
            GUI.Label(new Rect(28,111,570,25),$"{damage}    裂前砖位移 {crushCase.preSplitDriftM*1000:F1} mm");
            GUI.Label(new Rect(28,140,570,25),"1–3 切换   Enter 连播   空格 暂停   R 重跑");
        }
    }
}
