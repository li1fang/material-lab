using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        ThinSurface houseSnow;
        AssetBundle weatherAssets;
        void StartHouseSnow(InstalledHouse h,string[] args)
        {
            var file=GetHouseArg(args,"--house-snow");
            if(file==null)return;
            weatherAssets=AssetBundle.LoadFromFile(file);
            HouseRequire(weatherAssets,"Weather bundle unavailable");
            houseSnow=new GameObject("Weather patch at doorway").AddComponent<ThinSurface>();
            houseSnow.transform.position=h.root.TransformPoint(new Vector3(.3f,.0008f,.6f));
            houseSnow.Setup(new GroundSurfaceAssets(weatherAssets));
            var shapes=h.root.GetComponentsInChildren<MeshCollider>().Where(c=>c.enabled && c.gameObject.activeInHierarchy).ToArray();
            houseSnow.MountSnow(shapes,true);
            houseSnow.Flush();
            UnityEngine.Debug.Log("HOUSE_SNOW_READY shapes="+shapes.Length+" house="+h.plan.id);
            if(villageOutput==null)StartCoroutine(ManualHouseWeather());
        }
        IEnumerator ManualHouseWeather(){
            houseSnow.Snowing=true;
            while(houseSnow){houseSnow.WeatherStep(Time.deltaTime);houseSnow.BuildingCover.AfterMotion();houseSnow.Flush();yield return null;}
        }
        IEnumerator ExerciseHouseSnow()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(villageOutput);
            var h=village.Single();
            bool film=Environment.GetCommandLineArgs().Contains("--snow-film");
            int filmFrame=0;
            IEnumerator Capture(){
                yield return new WaitForEndOfFrame();
                SaveHouseFrame("frame-"+(filmFrame++).ToString("D4"));
            }
            var front=h.Front;
            var frontShapeCount=front.Targets.Count;
            bool BrickAt(float x){
                var ray=new Ray(front.transform.TransformPoint(new Vector3(x,1.45f,-.7f)),front.transform.forward);
                return Physics.RaycastAll(ray,1.4f).Any(hit=>front.Targets.ContainsKey(hit.collider));
            }
            float left=facade.window.center-facade.window.width/2, right=left+facade.window.width;
            HouseRequire(BrickAt(left-.07f) && !BrickAt(left+.07f) && !BrickAt(right-.07f) && BrickAt(right+.07f),"Window edges differ from CAD");
            var roof=h.members["right-deck"];
            var direction=new Vector3(.28f,-1,.38f).normalized;
            var yard=h.root.TransformPoint(new Vector3(2,0,-1.15f));
            var dry=h.root.TransformPoint(new Vector3(-1.6f,0,1.3f));
            var centre=h.root.TransformPoint(new Vector3(2.0f,0,1.28f));
            var camera=h.root.TransformPoint(new Vector3(1.40f,3.23f,-4.65f));
            var target=h.root.TransformPoint(new Vector3(1.05f,1.42f,1.00f));
            eye.fieldOfView=51;
            void View(){eye.transform.SetPositionAndRotation(camera,Quaternion.LookRotation(target-camera));}
            void Advance(){accessStepping=true;try{FixedUpdate();}finally{accessStepping=false;}}
            float Depth(Vector3 p)=>houseSnow.LooseAt(p-houseSnow.transform.position,ThinSurface.Kind.Snow);
            bool Sky(Vector3 p,out RaycastHit hit)=>Physics.Raycast(p+Vector3.up*3.5f,Vector3.down,out hit,3.45f,houseSnow.BuildingCover.Mask,QueryTriggerInteraction.Ignore);
            bool CoveredCell(Vector3 point,out RaycastHit obstacle){
                var cell=houseSnow.CellCentreWorld(point);
                float top=houseSnow.BuildingCover.SkyHeight;
                return Physics.Raycast(new Vector3(cell.x,top,cell.z),Vector3.down,out obstacle,
                    top-cell.y-.0005f,houseSnow.BuildingCover.Mask,QueryTriggerInteraction.Ignore);
            }
            for(int i=0;i<12;i++)Advance();
            View();var phases=new List<object>();var samples=new List<object>();var watch=new Stopwatch();
            double SnowP95(List<double> v)=>v.OrderBy(x=>x).ElementAt((int)Math.Ceiling(v.Count*.95)-1);
            var roofPoints=new List<Vector3>();
            var hits=new List<int>();
            var inputs=new List<int>();
            // Stable interior of the opening in the instrumented original replay.
            int[] required={25,26,27,28,36,37,38,39,46,47,48,49,50,58,59,60,61,62,71,72,73};
            for(int x=-6;x<=6;x++)for(int z=-5;z<=5;z++){
                var p=centre+new Vector3(x*.15f,0,z*.15f);
                if(Sky(p,out var a)&&roof.Targets.ContainsKey(a.collider))roofPoints.Add(p);
            }
            HouseRequire(roofPoints.Count==143,"Mounted roof differs from the input grid");
            bool checkSky=Environment.GetCommandLineArgs().Contains("--check-house-sky");
            var checkPoints=roofPoints.Concat(new[]{dry,yard}).ToArray();
            var blocked=new bool[checkPoints.Length];var expected=new float[checkPoints.Length];
            float weatherClock=0,maxDepthError=0;int checkedSamples=0;
            void SampleSky(){
                for(int i=0;i<checkPoints.Length;i++){
                    blocked[i]=CoveredCell(checkPoints[i],out _);
                }
            }
            if(checkSky)SampleSky();
            void StepWeather(float dt){
                int oldScan=houseSnow.SkyUpdates;
                houseSnow.WeatherStep(dt);
                if(!checkSky || !houseSnow.Snowing)return;
                if(oldScan!=houseSnow.SkyUpdates)SampleSky();
                weatherClock+=dt;
                if(weatherClock+1e-6f<.1f)return;
                for(int i=0;i<checkPoints.Length;i++){
                    if(!blocked[i])expected[i]+=1.25f*weatherClock;
                    maxDepthError=Mathf.Max(maxDepthError,Mathf.Abs(expected[i]-Depth(checkPoints[i])));
                }
                checkedSamples+=checkPoints.Length;weatherClock=0;
            }
            for(int phase=-1;phase<3;phase++){
                houseSnow.Snowing=phase==0 || phase==2;
                // Grow the visible coat on the same fixed weather clock, outside the ordinary frame sample.
                if(houseSnow.Snowing){
                    for(int t=0;t<228;t++){
                        StepWeather(.1f);
                        if(t%8==7){Advance();houseSnow.BuildingCover.AfterMotion();houseSnow.Flush();View();yield return null;
                            if(film)yield return Capture();}
                    }
                }
                var costs=new List<double>();var frames=new List<double>();
                var heavy=new List<object>();var cover=houseSnow.BuildingCover;
                var trace=new List<object>(96);
                for(int i=0;i<96;i++){
                    double t=Time.realtimeSinceStartupAsDouble;
                    double start=BuildingSnow.Clock();
                    Advance();
                    double simulation=BuildingSnow.Clock()-start;
                    double queue=cover.queueMs,command=cover.commandMs,job=cover.jobMs,result=cover.resultMs,ground=cover.groundMs;
                    var scan=cover.ScanMs;var mesh=cover.MeshMs;var cells=cover.SkyCells;var rays=cover.ExposureRays;
                    watch.Restart();
                    StepWeather(1f/60f);houseSnow.BuildingCover.AfterMotion();houseSnow.Flush();
                    watch.Stop();costs.Add(watch.Elapsed.TotalMilliseconds);
                    View();yield return null;
                    frames.Add((Time.realtimeSinceStartupAsDouble-t)*1000);
                    if(phase==2)trace.Add(new {frame=i,ms=frames[i],simulation,weather=costs[i],ground=cover.groundMs-ground,queue=cover.queueMs-queue,command=cover.commandMs-command,job=cover.jobMs-job,result=cover.resultMs-result,mesh=cover.MeshMs-mesh,rays=cover.ExposureRays-rays});
                    if(cover.ScanMs!=scan || cover.MeshMs!=mesh)
                        heavy.Add(new {frame=i,scanMs=cover.ScanMs-scan,meshMs=cover.MeshMs-mesh,cells=cover.SkyCells-cells,rays=cover.ExposureRays-rays});
                }
                samples.Add(new {phase,trace,weatherUpdateP95Ms=SnowP95(costs),frameIntervalP95Ms=SnowP95(frames),weatherUpdateMaxMs=costs.Max(),frameIntervalMaxMs=frames.Max(),heavy});
                if(phase<0)continue;
                phases.Add(new {phase,yardMm=Depth(yard),roomMm=Depth(dry),roofDepthMax=roofPoints.Where(p=>Sky(p,out _)).Select(p=>{
                    Sky(p,out var m);return houseSnow.BuildingCover.DepthAt(m)*1000;}).DefaultIfEmpty().Max()});
                View();yield return new WaitForEndOfFrame();SaveHouseFrame(new[]{"01-snow","02-opening","03-refill"}[phase]);
                if(phase==0){
                    HouseRequire(Depth(yard)>10 && Depth(dry)<.01f,"Initial room/exterior occlusion");
                    HouseRequire(roofPoints.All(p=>Depth(p)<.01f),"Initial roof leaks");
                    HouseRequire(Sky(centre,out var roofHit) && houseSnow.BuildingCover.DepthAt(roofHit)>.008f,"Roof cover missing");
                    for(int round=0;round<3;round++){
                        foreach(var p in roofPoints.Where((_,n)=>n%5==round%5)){
                            inputs.Add(roofPoints.IndexOf(p));
                            if(Sky(p,out var hit) && roof.Targets.ContainsKey(hit.collider) && roof.TryImpact(hit,direction,10)){snowRoofHits++;hits.Add(roofPoints.IndexOf(p));}
                        }
                        for(int j=0;j<5;j++){
                            Advance();
                            if(film){View();yield return Capture();}
                        }
                    }
                }
                if(phase==1){
                    snowClear=roofPoints.Where(p=>!CoveredCell(p,out _)).ToArray();
                    HouseRequire(snowClear.Length>0 && snowClear.All(p=>Depth(p)<.01f),"No actual clear and bare column after hits");
                }
            }
            var remainedOpen=snowClear.Where(p=>!CoveredCell(p,out _)).ToArray();
            int filled=remainedOpen.Count(p=>Depth(p)>5);
            bool reference21=required.All(i=>snowClear.Contains(roofPoints[i]) && !CoveredCell(roofPoints[i],out _) && Depth(roofPoints[i])>5);
            // The same inputs can send rubble to different columns. Check all open columns,
            // and keep the historical column IDs and their actual obstructions in the receipt.
            // A new neighbouring opening only counts if two distinct ground cells see sky.
            // Rubble can cover the other ground cells even when the roof above has a hole.
            bool openPatch=remainedOpen.Any(p=>remainedOpen.Any(q=>{
                var a=houseSnow.CellCentreWorld(p);var b=houseSnow.CellCentreWorld(q);
                float separation=(a-b).sqrMagnitude;
                return separation>.001f && separation<.08f;
            }));
            bool passed=(!checkSky || (checkedSamples>0 && maxDepthError<.001f)) &&
                openPatch && filled==remainedOpen.Length && Depth(yard)>22 && Depth(dry)<.01f && Sky(dry,out _);
            // Strike the retained sill after all roof/snow measurements; both CADs share this point.
            var wallRay=new Ray(front.transform.TransformPoint(new Vector3(.11f,.37f,-.7f)),front.transform.forward);
            var first=Physics.RaycastAll(wallRay,1.4f).Where(q=>front.Targets.ContainsKey(q.collider)).OrderBy(q=>q.distance).First();
            int mortarBefore=front.Wall.TrialBrokenMortar().Length;
            HouseRequire(front.TryImpact(first,wallRay.direction,10),"Sill impact was not routed");
            Advance();
            int brokenMortar=front.Wall.TrialBrokenMortar().Length-mortarBefore;
            HouseRequire(brokenMortar>0,"Retained sill did not respond");
            File.WriteAllText(Path.Combine(villageOutput,"house-snow.json"),JsonConvert.SerializeObject(new{passed,acceptedHits=snowRoofHits,
                windowCenterM=facade.window.center,windowWidthM=facade.window.width,frontShapeCount,brokenMortar,film,filmFrame,
                initialCovered=roofPoints.Count,opened=snowClear.Length,openAtBothEnds=remainedOpen.Length,openPatch,filled,courtyardMm=Depth(yard),shelteredMm=Depth(dry),
                openingMaxMm=snowClear.Max(p=>Depth(p)),inputOrder=inputs,hitOrder=hits,reference21,checkSky,checkedSamples,maxDepthError,
                referenceColumns=required.Select(i=>new {id=i,depthMm=Depth(roofPoints[i]),
                    blocker=CoveredCell(roofPoints[i],out var obstacle)?obstacle.collider.name:null}),
                openPoints=snowClear.Select(p=>new {id=roofPoints.IndexOf(p),depthMm=Depth(p)}),phases,samples},Formatting.Indented));
            Application.Quit(passed?0:1);
        }
        int snowRoofHits;Vector3[] snowClear;
    }
}

