using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool lighthouseMode;

        void StartLighthouse(string[] args)
        {
            villageOutput = GetHouseArg(args, "--house-output");
            try
            {
                field = new GameObject("Testground Lighthouse").transform;
                Shape(PrimitiveType.Cube, new Vector3(0,-.12f,12), new Vector3(68,.24f,68),
                    Paint("75857C"), true, field).name = "地面";
                coatRoot = new GameObject("灯塔饰面").transform;
                coatRoot.SetParent(field, false);
                lime = Paint("E0CEAE");
                trim = Paint("A7B6A4");
                coatBox = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                finishMode = "plaster";
                beamMode = "cracks";
                showFinish = materialNext = true;
                BeginMaterialFeedback();
                MountLighthouseShell();
                EnableVehiclePlasterContacts();
                previousSimulationMode = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
                ownsMasonryPhysics = true;
                walker.WalkingBounds = vehicle.TravelBounds = Rect.MinMaxRect(-29,-17,29,41);
                vehicle.EnableMomentum();
                vehicle.DriveCap = GroundVehicle.CrawlCap;
                vehicle.WallContactGeometry = IsDriveTarget;
                vehicle.ResetAt(new Vector3(10,.003f,8), -35);
                vehicle.Driving = riderSeated = false;
                rider.Hide();
                walker.Capsule.gameObject.SetActive(true);
                firstPerson = true;
                walker.ShowPrototype(false);
                walker.Warp(LighthouseWindow + new Vector3(-5.5f,.04f-LighthouseWindow.y,-8.15f));
                var sight = LighthouseWindow + Vector3.up*1.65f - (walker.Foot+Vector3.up*.97f);
                yaw = Mathf.Atan2(sight.x,sight.z)*Mathf.Rad2Deg;
                pitch = -Mathf.Asin(sight.normalized.y)*Mathf.Rad2Deg;
                power = 1;
                candidateReady = true;
                Physics.SyncTransforms();
                Look();
                Debug.Log("LIGHTHOUSE_READY build="+GetHouseArg(args,"--material-build")+" parts="+fixtures.Count+" power="+power);
                if (villageOutput!=null)
                {
                    Directory.CreateDirectory(villageOutput);
                    accessProof = true;
                    if (GetHouseArg(args,"--material-proof")=="lighthouse-rim") StartCoroutine(WitnessVillage());
                    else StartCoroutine(GuardLighthouseVisit());
                }
            }
            catch(Exception ex) { RejectVillage(ex); }
        }

        void StepLighthouse()
        {
            StepLighthouseShell();
            if (wallLastBeat!=vehicle.SupportBeat)
            {
                wallLastBeat=vehicle.SupportBeat;
                ReadWallPressure(candidateLoads);
                candidateLoads.pressure.Clear();
            }
            SimulateMasonryPhysics(Time.fixedDeltaTime);
            connectionStep++;
            StepFacade();
        }

        void DrawLighthouse()
        {
            GUI.skin.font=font;
            GUI.Box(new Rect(12,12,520,57), "Testground Lighthouse     ·     小球 "+power+"/10");
            GUI.Label(new Rect(28,40,497,26),"WASD 移动　右键转向　滚轮调力　左键敲击　R 复位");
        }

        IEnumerator GuardLighthouseVisit()
        {
            var visit=LighthouseVisit();
            while(true)
            {
                object wait;
                try { if(!visit.MoveNext()) yield break; wait=visit.Current; }
                catch(Exception ex) { RejectVillage(ex); yield break; }
                yield return wait;
            }
        }

        IEnumerator LighthouseVisit()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            Vector3 outward=LighthouseWindowNormal;
            Vector3 inside=LighthouseDoor+Vector3.right*1.36f;
            var routes=new List<object>();
            var perf=new List<object>();
            void Walk(Vector3 target)
            {
                int i=0;
                for(;i<220;i++)
                {
                    var delta=new Vector2(target.x-walker.Foot.x,target.z-walker.Foot.z);
                    if(delta.magnitude<.12f) break;
                    walker.Input(delta.normalized,false);
                    NextStep();
                }
                walker.Input(Vector2.zero,false);
                routes.Add(new { steps=i, x=walker.Foot.x,y=walker.Foot.y,z=walker.Foot.z });
                HouseRequire(i<220,"Door route stalled at "+walker.Foot+" towards "+target);
            }
            bool Solid(Vector3 target,Vector3 normal)
            {
                return Physics.RaycastAll(target+normal*.52f,-normal,1.04f,
                    ~(1<<2),QueryTriggerInteraction.Ignore).Any(h=>TryPiece(h.collider,out _));
            }
            void View(Vector3 from,Vector3 at)
            {
                eye.transform.SetPositionAndRotation(from,Quaternion.LookRotation(at-from));
            }
            double P95(List<double> values)=>values.OrderBy(x=>x).ElementAt((int)Math.Ceiling(.95*values.Count)-1);
            IEnumerator Measure(string phase,Action<int> input)
            {
                var sim=new List<double>();var frame=new List<double>();
                for(int i=0;i<32;i++)
                {
                    long t=Stopwatch.GetTimestamp();
                    input?.Invoke(i);NextStep();
                    sim.Add((Stopwatch.GetTimestamp()-t)*1000.0/Stopwatch.Frequency);
                    yield return new WaitForEndOfFrame();
                    frame.Add((Stopwatch.GetTimestamp()-t)*1000.0/Stopwatch.Frequency);
                }
                perf.Add(new { phase, samples=sim.Count, stepP95Ms=P95(sim),frameP95Ms=P95(frame),maxFrameMs=frame.Max(),
                    movingBodies=field.GetComponentsInChildren<Rigidbody>().Count(b=>!b.isKinematic&&!b.IsSleeping()) });
            }
            for(int i=0;i<12;i++) NextStep();
            var intact=Measure("intact",null);while(intact.MoveNext())yield return intact.Current;
            var stability=CheckLighthouseStability();
            var mount=LighthouseInstallReport();
            Look();yield return new WaitForEndOfFrame();SaveHouseFrame("tower");
            var target=LighthouseSillTarget;
            bool innerBefore=Solid(target,-outward),outerBefore=Solid(target,outward);
            HouseRequire(innerBefore&&outerBefore,"Expected a physical brick sill");
            View(target+outward*2.5f+Vector3.up*.42f,target);
            yield return new WaitForEndOfFrame();SaveHouseFrame("window-before");
            var blows=new List<object>();
            void Fire(Vector3 pt){
                AimAction(new Ray(pt+outward*.82f,-outward),8,0);
                blows.Add(new{x=pt.x,y=pt.y,z=pt.z,tick});
            }
            var hits=Measure("sill-impact",i=>{if(i%8==0)Fire(target);});
            while(hits.MoveNext())yield return hits.Current;
            var left=LighthouseWindowNormal==Vector3.back?Vector3.right:Vector3.Cross(Vector3.up,outward);
            for(int i=0;i<12&&(Solid(target,outward)||Solid(target,-outward));i++){
                Fire(target+left*((i%3)-1)*.12f);
                for(int j=0;j<8;j++)NextStep();
            }
            var falling=Measure("post-impact",null);while(falling.MoveNext())yield return falling.Current;
            HouseRequire(contacts.Count>0&&!(Solid(target,outward)||Solid(target,-outward)),"Rays still find material at damaged sill "+target);
            View(target+outward*2.5f+Vector3.up*.42f,target);
            yield return new WaitForEndOfFrame();SaveHouseFrame("window-outside");
            Walk(new Vector3(LighthouseDoor.x-1.2f,0,LighthouseWindow.z-1.5f));
            Walk(LighthouseDoor+Vector3.left*1.2f);
            Walk(inside);
            bool openingClear=!Solid(target,-outward)&&!Solid(target,outward);
            HouseRequire(openingClear,"Opening obstructed after entering");
            View(walker.Foot+Vector3.up*.98f,target);
            yield return new WaitForEndOfFrame();SaveHouseFrame("window-inside");
            var glazing=ExerciseLighthouseLantern();
            NextReport(new{passed=true,mount,stability,glazing,route=routes,shots=blows,openingClear,innerBefore,outerBefore,performance=perf,
                target=new[]{target.x,target.y,target.z},sillWall=lighthouseWindowWall.name,impactCount=contacts.Count});
            Application.Quit(0);
        }
    }
}
