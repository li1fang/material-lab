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
        readonly List<Bay> factoryPairs=new();
        ConcreteWallRuntime factoryCube;
        int factoryGapStop=-1,factoryCubeStop=-1;
        WallTakeV1 factoryRecording;
        int factoryCursor,factoryEpoch;
        bool factoryPlaying,factoryPlayed;
        string factoryReplayStatus="";
        bool AtFactoryPair=>factoryPairs.Count==2 &&
            (currentGalleryStop==factoryGapStop || currentGalleryStop==factoryGapStop-1);
        bool NearFactoryPair(Bay b)=>(eye.transform.position-b.origin).sqrMagnitude<43;

        void MountFactoryCloseout()
        {
            ReadLayerRecipe();
            foreach(bool gap in new[]{false,true}){
                var bay=new Bay{name=gap?"留缝双墙":"贴合双墙",origin=new Vector3(gap?1:-7,0,29)};
                bay.brick=GalleryCore(bay.name+" / S 砖",bay.origin,0,default,true);
                MountFixture(bay.origin,Specimen.Fill.Concrete);
                bay.back=fixtures[fixtures.Count-1];
                bay.back.name=bay.name+" / 素混凝土";
                bay.back.Wall.Root.name=bay.back.name;
                bay.brick.Wall.Root.name=bay.brick.name;
                ObserveCompressionFeedback(bay.back);
                float rear=LayerSolidBounds(bay.brick).max.z;
                bay.back.transform.position+=Vector3.forward*(rear+(gap?LayerGap:0)-LayerSolidBounds(bay.back).min.z);
                Physics.SyncTransforms();
                bay.measuredGap=LayerSolidBounds(bay.back).min.z-rear;
                if(layerCoatThickness>0)CoatRecordedWall(bay);
                factoryPairs.Add(bay);
                galleryStops.Add((bay.name,bay.origin+new Vector3(0,.04f,-4.1f),0));
            }
            InitLayerAudio();
            factoryGapStop=galleryStops.Count-1;
            factoryCube=GalleryCore("实心方块 / 素混凝土",new Vector3(9,0,29),0,Vector3.one*2,false);
            factoryCube.Wall.Root.name=factoryCube.name;
            factoryCubeStop=galleryStops.Count;
            galleryStops.Add(("混凝土方块",factoryCube.transform.position+new Vector3(-2.4f,.04f,-3.8f),32));
            galleryStops.Add(("S 墙撞击",wallDriveSample.Root.position+new Vector3(0,.04f,-4),0));
            galleryStops.Add(("裸钢筋",steel.Root.position+new Vector3(0,.04f,-4),0));
            walker.WalkingBounds=Rect.MinMaxRect(walker.WalkingBounds.xMin,walker.WalkingBounds.yMin,walker.WalkingBounds.xMax,36);
            vehicle.TravelBounds=Rect.MinMaxRect(vehicle.TravelBounds.xMin,vehicle.TravelBounds.yMin,vehicle.TravelBounds.xMax,36);
            factoryRecording=ReadLayerTake(Path.Combine(Application.dataPath,"..","factory-103.json"));
            HouseRequire(factoryRecording.shots.Count==103 && factoryRecording.shots.All(s=>s.mount==TakeMounts[2]||s.mount==TakeMounts[3]),
                "Expected the accepted dual-wall recording");
        }

        void DrawFactoryStops()
        {
            int visible=galleryStops.Count-2;
            float width=Mathf.Min(116f,(Screen.width-24f)/visible);
            var style=new GUIStyle(GUI.skin.button){fontSize=Mathf.Clamp((int)(width/5.7f),10,17)};
            int column=0;
            for(int i=0;i<galleryStops.Count;i++){
                if(i==bearingStart||i==reinforcedBearingStop)continue;
                string label=i==liveBearingStop?"混凝土承压":galleryStops[i].label;
                if(GUI.Button(new Rect(12+column++*width,119,width-3,30),label,style))GalleryGo(i);
            }
            if(!AtFactoryPair)return;
            var current=factoryPairs[currentGalleryStop==factoryGapStop?1:0];
            DrawLayerMarks(current);
            if(GUI.Button(new Rect(12,155,220,31),factoryPlaying?$"重放中  {factoryCursor} / 103":"重放原录制 · 103 球")&&!factoryPlaying)
                StartFactoryTake();
            GUI.Label(new Rect(242,159,Screen.width-250,35),factoryReplayStatus);
        }

        bool StartFactoryTake()
        {
            if(factoryPlayed||factoryPairs.Any(b=>b.brick.Wall.Pieces.Any(p=>p.Group||p.Hits!=0)||
                b.back.Wall.Pieces.Any(p=>p.Group||p.Hits!=0||p.ChipVolume>0)||
                layerCoats.TryGetValue(b,out var coat)&&(coat.Cuts.Count>0||coat.SupportCuts.Count>0))){
                factoryReplayStatus="双墙已有损伤。按 R 复位全场后可从头重放。";return false;
            }
            factoryPlayed=factoryPlaying=true;
            factoryEpoch=tick;factoryCursor=0;
            factoryReplayStatus="按原落点与出手间隔重放两组墙";
            return true;
        }
        bool PlayFactoryCue(string piece,string kind,Vector3 point)
        {
            if(factoryPairs.Count==0)return false;
            LayerCueType type;
            switch(kind){
                case "轻叩":type=LayerCueType.Tap;break;
                case "灰缝松动":type=LayerCueType.Seam;break;
                case "崩角":type=LayerCueType.Chip;break;
                default:return false;
            }
            foreach(var bay in factoryPairs){
                if(!piece.StartsWith(bay.name+" / ",StringComparison.Ordinal)||!NearFactoryPair(bay))continue;
                layerMuted=!feedbackSound;
                LayerCue(bay,type,point);
                return true;
            }
            return false;
        }
        void StepFactoryTake()
        {
            if(!factoryPlaying)return;
            int elapsed=tick-factoryEpoch;
            while(factoryCursor<factoryRecording.shots.Count && factoryRecording.shots[factoryCursor].tick<=elapsed){
                var s=factoryRecording.shots[factoryCursor++];
                int side=s.mount==TakeMounts[3]?1:0;
                var bay=factoryPairs[side];
                if(AtFactoryPair && (factoryCursor==1 || factoryRecording.shots[factoryCursor-2].mount!=s.mount))
                    GalleryGo(factoryGapStop-1+side);
                var ray=s.At(bay.Anchor);
                Record(ray.origin,ray.direction,s.power,1);
            }
            if(elapsed>=factoryRecording.endTick && factoryCursor==factoryRecording.shots.Count){
                factoryPlaying=false;factoryReplayStatus="103 球已放完，可继续试敲。";
            }
        }

        IEnumerator VerifyFactoryCloseout()
        {
            var scene=gameObject.scene.handle;
            GalleryGo(factoryGapStop);
            var gap=factoryPairs[1];var flush=factoryPairs[0];
            var obs=new CutObservation{initialExposed=Exposed(gap)};
            HouseRequire(StartFactoryTake(),"New factory pairs must start pristine");
            int countBefore=record.Count;
            for(int i=1;i<=factoryRecording.endTick+175;i++){
                NextStep();
                ObserveCutBay(gap,obs,i%10==0);
                if(i%16==0)yield return null;
            }
            SaveRecordedCoating(villageOutput);
            int direct=contacts.Count(h=>h.target==gap.back.name);
            var cubeSize=LayerSolidBounds(factoryCube).size;
            var cube=factoryCube.Wall;
            int inner=cube.Pieces.Count(p=>Mathf.Abs(p.Rest.x)<.65f && Mathf.Abs(p.Rest.z)<.65f && Mathf.Abs(p.Rest.y-1)<.65f);
            float nearZ=cube.Pieces.Min(p=>p.Rest.z),farZ=cube.Pieces.Max(p=>p.Rest.z);
            int balls=record.Count-countBefore;
            GalleryGo(factoryCubeStop);
            int ShootFace(Vector3 outward){
                var origin=factoryCube.transform.position+Vector3.up*.91f+outward*2.2f;
                var ray=new Ray(origin,-outward);
                HouseRequire(Physics.Raycast(ray,out var h,2)&&factoryCube.Targets.ContainsKey(h.collider),"Missing playable cube face");
                int before=contacts.Count;
                AimAction(ray,2,0);
                for(int k=0;k<18;k++)NextStep();
                var contact=contacts.Skip(before).FirstOrDefault(c=>c.target==factoryCube.name);
                return contact==null?-1:contact.piece;
            }
            int front=ShootFace(Vector3.back),side=ShootFace(Vector3.right);
            float chips=cube.Pieces.Sum(p=>p.ChipVolume);
            int removed=layerCoats[gap].Cuts.Count;
            GalleryGo(0);GalleryGo(factoryCubeStop);GalleryGo(factoryGapStop);
            bool retained=gameObject.scene.handle==scene && layerCoats[gap].Cuts.Count==removed &&
                Mathf.Approximately(chips,cube.Pieces.Sum(p=>p.ChipVolume));
            bool matchedGeometry=(cubeSize-Vector3.one*2).sqrMagnitude<.0001f && nearZ<-.4f && farZ>.4f && inner>0;
            var coating=Newtonsoft.Json.Linq.JArray.Parse(File.ReadAllText(Path.Combine(villageOutput,"coating.json")));
            bool clear=coating.All(row=>(int)row["exposed"]>0 && (int)row["covered"]==0 &&
                (int)row["directCuts"]>0 && (int)row["adhesionCuts"]>0);
            bool passed=balls==103 && Mathf.Abs(flush.measuredGap)<.0002f && Mathf.Abs(gap.measuredGap-LayerGap)<.0002f &&
                obs.firstFootReleaseTick>0 && obs.firstTipTick>0 && direct>0 && clear && retained &&
                matchedGeometry && front>=0 && side>=0 && front!=side && chips>0;
            NextReport(new{passed,build=materialSuiteBuild,scene=scene.GetRawData(),balls,flushM=flush.measuredGap,gapM=gap.measuredGap,
                obs.firstFootReleaseTick,obs.firstTipTick,obs.maxTippedConnected,directBackHits=direct,coating,retained,
                cube=new{sizeM=new[]{cubeSize.x,cubeSize.y,cubeSize.z},pieces=cube.Pieces.Count,inner,nearZ,farZ,front,side,chips}});
            Application.Quit(passed?0:1);
        }
    }
}
