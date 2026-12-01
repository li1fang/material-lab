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
        static readonly Vector3 MomentumStart=new(-11.6f,0,-8f);
        const int BeginDrive=11, BeginCoast=59, BeginBrake=73, EndBrake=94, FireAt=112, EndMomentum=135;
        string momentumProof;
        bool momentumTrial,momentumManual,momentumPaused,momentumFollow,momentumCapture,momentumFinished;
        bool manualFire;
        int momentumBeat;
        readonly List<MomentumFrame> momentumFrames=new();
        readonly List<MomentumFrame> crawlFrames=new();

        [Serializable] sealed class MomentumFrame
        {
            public int tick,shots;
            public float speedMps,accelerationMps2,noseUpDegrees,rollDegrees,barrelMeters,groundGapM;
            public Vector3 position,muzzle,trackUp;
            public string phase,block;
            public bool airborne;
        }

        [Serializable] sealed class MomentumReport
        {
            public string version,sha,recoilSourceSha,unity=Application.unityVersion;
            public int renderers,leftShoes,rightShoes,shotTick;
            public float fastMps,crawlMps,accelerateS,firstMoveS,coastDistanceM,coastExitMps,stoppingS,stoppingM;
            public float noseUpPeak,noseDownPeak,recoilTravelM,sourceRecoilTravelM,recoilPitchPeak,recoilBodyShiftM,maxGroundGapErrorM;
            public bool passed;
            public List<MomentumFrame> fast,crawl;
        }

        void EnterMomentumTrial(string proofPath)
        {
            momentumTrial=true;
            momentumProof=proofPath;
            vehicle.EnableMomentum();
            var border=Paint("EAD4A5");
            for(int x=-12;x<=10;x+=2)
            {
                Shape(PrimitiveType.Cube,new Vector3(x,.003f,-9.34f),new Vector3(.035f,.004f,.26f),border,false);
                Shape(PrimitiveType.Cube,new Vector3(x,.003f,-6.66f),new Vector3(.035f,.004f,.26f),border,false);
            }
            ResetMomentumTrial(false);
            if(proofPath!=null)
            {
                Directory.CreateDirectory(proofPath);
                StartCoroutine(VerifyMomentumTrial());
            }
        }

        void ResetMomentumTrial(bool manual)
        {
            momentumManual=manual;momentumPaused=momentumFinished=manualFire=false;
            momentumBeat=0;
            vehicle.DriveCap=manual?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
            vehicle.ResetAt(MomentumStart,90);
            MomentumCamera();
        }

        void MomentumCamera()
        {
            Vector3 focus=momentumFollow?vehicle.Position+Vector3.up*.38f:new Vector3(-4.0f,.36f,-8.0f);
            var offset=momentumFollow?new Vector3(-.65f,1.35f,-4.9f):new Vector3(0,3.1f,-12.2f);
            eye.fieldOfView=momentumFollow?44:53;
            eye.transform.SetPositionAndRotation(focus+offset,Quaternion.LookRotation(-offset));
        }

        void UpdateMomentumTrial()
        {
            MomentumCamera();
            if(momentumProof!=null)return;
            if(Input.GetKeyDown(KeyCode.P))momentumPaused=!momentumPaused;
            if(Input.GetKeyDown(KeyCode.V))momentumFollow=!momentumFollow;
            if(Input.GetKeyDown(KeyCode.M))
            {
                ResetMomentumTrial(!momentumManual);
                momentumFollow=momentumManual;
            }
            if(Input.GetKeyDown(KeyCode.R))ResetMomentumTrial(momentumManual);
            if(Input.GetKeyDown(KeyCode.Return))ResetMomentumTrial(false);
            if(!momentumManual)return;
            if(Input.GetKeyDown(KeyCode.Alpha1))vehicle.DriveCap=GroundVehicle.CrawlCap;
            if(Input.GetKeyDown(KeyCode.Alpha2))vehicle.DriveCap=GroundVehicle.FastCap;
            manualFire|=Input.GetMouseButtonDown(0)&&Input.mousePosition.y<Screen.height-121;
        }

        string MomentumPhase(int tick)
        {
            if(momentumManual)return "manual";
            if(tick<BeginDrive)return "ready";
            if(tick<BeginCoast)return "drive";
            if(tick<BeginBrake)return "coast";
            if(tick<EndBrake)return "brake";
            return tick<FireAt?"settle":"fire";
        }

        bool StepMomentum(float seconds,bool takeProof=false)
        {
            if(momentumPaused||momentumFinished)return false;
            int next=momentumBeat+1;
            if(momentumManual)
            {
                float throttle=(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0);
                float steer=(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
                var sight=AimPoint(eye.ScreenPointToRay(Input.mousePosition));
                vehicle.Input(throttle,steer,sight,manualFire,false,Input.GetKey(KeyCode.Space));
                manualFire=false;
            }
            else
            {
                var aim=new Vector3(vehicle.Position.x+20,.61f,MomentumStart.z);
                vehicle.Input(next>=BeginDrive&&next<BeginCoast?1:0,0,aim,next==FireAt,false,
                    next>=BeginBrake&&next<EndBrake);
            }
            vehicle.Fixed(seconds,_=>false);
            if(momentumBeat==vehicle.SupportBeat)return false;
            momentumBeat=vehicle.SupportBeat;
            if(takeProof)momentumFrames.Add(ReadMomentumFrame(MomentumPhase(momentumBeat)));
            if(!momentumManual&&momentumBeat==EndMomentum)momentumFinished=true;
            return true;
        }

        MomentumFrame ReadMomentumFrame(string phase)=>new()
        {
            tick=vehicle.SupportBeat,phase=phase,speedMps=vehicle.RoadSpeed,accelerationMps2=vehicle.LongitudinalAcceleration,
            noseUpDegrees=vehicle.NoseUp,rollDegrees=vehicle.BodyRoll,barrelMeters=vehicle.BarrelTravel,shots=vehicle.Shots,
            position=vehicle.Position,muzzle=vehicle.Muzzle.position,trackUp=vehicle.GroundUp,airborne=vehicle.Airborne,
            block=vehicle.LastBlock,groundGapM=vehicle.MeasureFlatGearGap()
        };

        IEnumerator VerifyMomentumTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Physics.simulationMode=SimulationMode.Script;
            momentumFollow=true;
            while(!momentumFinished)
            {
                for(int i=0;i<12&&!momentumFinished&&!momentumCapture;i++)
                {
                    if(StepMomentum(Time.fixedDeltaTime,true))
                    {
                        string image=momentumBeat switch{27=>"acceleration",66=>"coast",79=>"brake",114=>"recoil",131=>"recovered",_=>null};
                        if(image!=null)StartCoroutine(CaptureMomentum(image));
                    }
                    ConcreteContactPhysics.Step(Time.fixedDeltaTime);
                }
                yield return null;
            }
            while(momentumCapture)yield return null;
            vehicle.ResetAt(MomentumStart,90);
            vehicle.DriveCap=GroundVehicle.CrawlCap;
            for(int i=1;i<=51;i++)
            {
                var aim=vehicle.Position+Vector3.right*20+Vector3.up*.61f;
                // Reverse from a steady crawl. Opposite drive must stop before it backs up.
                vehicle.Input(i<=24?1:i<=42?-1:0,0,aim,false,false,i>42);
                vehicle.Fixed(GroundWalker.Step,_=>false);
                ConcreteContactPhysics.Step(GroundWalker.Step);
                crawlFrames.Add(ReadMomentumFrame(i<=24?"crawl":i<=42?"reverse":"brake"));
            }
            FinishMomentumProof();
        }

        IEnumerator CaptureMomentum(string image)
        {
            momentumCapture=true;
            MomentumCamera();
            yield return new WaitForEndOfFrame();
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(momentumProof,image+".png"),frame.EncodeToPNG());
            Destroy(frame);
            momentumCapture=false;
        }

        void FinishMomentumProof()
        {
            var fast=momentumFrames;
            var drive=fast.Where(f=>f.phase=="drive").ToArray();
            var brake=fast.Where(f=>f.phase=="brake").ToArray();
            var beforeCoast=fast[BeginCoast-2];var beforeBrake=fast[BeginBrake-2];
            var moved=drive.FirstOrDefault(f=>f.speedMps>.05f);
            var full=drive.FirstOrDefault(f=>f.speedMps>=GroundVehicle.FastCap-.02f);
            var stopped=brake.FirstOrDefault(f=>Mathf.Abs(f.speedMps)<.001f);
            var shot=fast.FirstOrDefault(f=>f.shots==1);
            var report=new MomentumReport{
                version=vehicle.Version,sha=vehicle.Digest,recoilSourceSha=vehicle.RecoilSource,
                renderers=vehicle.Renderers,leftShoes=vehicle.RetainedShoes(0),rightShoes=vehicle.RetainedShoes(1),
                fastMps=drive.Max(f=>f.speedMps),crawlMps=crawlFrames.Max(f=>f.speedMps),
                firstMoveS=moved==null?-1:(moved.tick-BeginDrive+1)*GroundWalker.Step,
                accelerateS=full==null?-1:(full.tick-BeginDrive+1)*GroundWalker.Step,
                coastDistanceM=beforeBrake.position.x-beforeCoast.position.x,coastExitMps=beforeBrake.speedMps,
                stoppingS=stopped==null?-1:(stopped.tick-BeginBrake+1)*GroundWalker.Step,
                stoppingM=stopped==null?-1:stopped.position.x-beforeBrake.position.x,
                noseUpPeak=drive.Max(f=>f.noseUpDegrees),noseDownPeak=brake.Min(f=>f.noseUpDegrees),
                shotTick=shot?.tick??0,recoilTravelM=fast.Max(f=>f.barrelMeters),sourceRecoilTravelM=vehicle.AuthoredBarrelTravel,
                recoilPitchPeak=fast.Skip(FireAt-1).Max(f=>f.noseUpDegrees),
                recoilBodyShiftM=fast.Skip(FireAt-1).Max(f=>Vector3.Distance(f.position,fast[FireAt-2].position)),
                maxGroundGapErrorM=fast.Max(f=>Mathf.Abs(f.groundGapM-.003f)),fast=fast,crawl=crawlFrames
            };
            report.passed=report.version=="t34-game-candidate-v2-8"&&report.renderers==203&&report.leftShoes==67&&report.rightShoes==67&&
                fast.Count==EndMomentum&&fast.All(f=>!f.airborne&&string.IsNullOrEmpty(f.block))&&report.maxGroundGapErrorM<.002f&&
                report.firstMoveS>0&&report.firstMoveS<.09f&&report.accelerateS>=1.4f&&report.accelerateS<=2&&
                Mathf.Abs(report.crawlMps-GroundVehicle.CrawlCap)<.02f&&
                crawlFrames.Skip(24).Take(18).Any(f=>Mathf.Abs(f.speedMps)<.0001f)&&crawlFrames[41].speedMps<-.8f&&
                report.coastExitMps>6.5f&&report.coastExitMps<beforeCoast.speedMps&&report.coastDistanceM>3&&
                report.stoppingS>.45f&&report.stoppingS<.85f&&report.stoppingM>1.65f&&report.stoppingM<2.5f&&
                report.noseUpPeak>.8f&&report.noseDownPeak< -1.3f&&Mathf.Abs(fast[FireAt-2].noseUpDegrees)<.08f&&
                report.shotTick==FireAt&&fast.Last().shots==1&&report.recoilTravelM>=report.sourceRecoilTravelM*.90f&&
                report.recoilPitchPeak>.4f&&report.recoilBodyShiftM<.001f&&fast.Last().barrelMeters<.0001f&&
                Directory.GetFiles(momentumProof,"*.png").Length==5;
            File.WriteAllText(Path.Combine(momentumProof,"vehicle-momentum.json"),JsonUtility.ToJson(report,true));
            Debug.Log($"TESTGROUND_MOMENTUM {report.passed} fast={report.fastMps:F2} accel={report.accelerateS:F2}s brake={report.stoppingS:F2}s/{report.stoppingM:F2}m shot={report.shotTick} recoil={report.recoilTravelM:F3}m");
            Application.Quit(report.passed?0:1);
        }

        void DrawMomentumTrial()
        {
            GUI.skin.font=font;GUI.skin.label.fontSize=16;
            string phase=MomentumPhase(momentumBeat) switch{
                "ready"=>"待起步","drive"=>"起步 → 稳速","coast"=>"松油门滑行","brake"=>"主动刹车",
                "settle"=>"停稳", "manual"=>"手动试驾",_=>"原地开炮"
            };
            GUI.Box(new Rect(12,12,668,99),GUIContent.none);
            GUI.Label(new Rect(24,22,646,23),$"T‑34 v2‑8 · {phase}     {(momentumPaused?"暂停":$"{momentumBeat*GroundWalker.Step:F2} 秒")}");
            GUI.Label(new Rect(24,48,646,23),$"车速 {vehicle.RoadSpeed:F2} m/s    纵向加速度 {vehicle.LongitudinalAcceleration:F1} m/s²    {(vehicle.NoseUp>=0?"抬头":"点头")} {Mathf.Abs(vehicle.NoseUp):F2}°    炮管后缩 {vehicle.BarrelTravel*100:F1} cm");
            GUI.Label(new Rect(24,75,646,24),momentumManual
                ?"W/S 前进倒车   A/D 转向   空格制动   1 慢档   2 快档   左键开炮"
                :"Enter 自动重放   M 手动试驾   V 切镜头   P 暂停   R 复位");
            if(momentumManual)GUI.Label(new Rect(24,117,646,24),$"当前限速 {vehicle.DriveCap:F1} m/s   M 返回演示   V 切镜头   R 复位");
        }
    }
}
