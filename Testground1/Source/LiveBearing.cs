using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class LiveBearingBay
        {
            internal ConcreteWallRuntime Column;
            internal Specimen.Piece Deck;
            internal ConcreteCompression Pressure=>Column.Wall.Compression;
        }
        readonly LiveBearingBay[] liveBearingBays=new LiveBearingBay[2];
        int liveBearingStop=-1,reinforcedBearingStop=-1;
        Vector3 liveBearingOrigin;
        static readonly Vector3 LiveColumnSize=new(.53f,.86f,.47f);
        static readonly Vector2[] LiveBearingTape={
            new(.15f,.68f),new(.16f,.49f),new(.13f,.29f),new(.033f,.59f)
        };
        // Keep the reinforced sequence within the sustained-load window so its
        // first pressure failure can be measured after the replay stops.
        static int BearingShotSpacing(int variant)=>variant==0?9:4;
        static int replayBearing=-1;
        int bearingReplayAt=-1,bearingReplayShot,bearingReplayBay;

        void ObserveCompressionFeedback(ConcreteWallRuntime member)
        {
            member.Wall.Compression.Failed+=(part,point,force)=>PostMaterialCue("混凝土","受压断裂",
                member.name+"/"+part.Id,point,Vector3.down,force);
        }

        void RegisterLiveBearing(Vector3 origin,string proof)
        {
            liveBearingOrigin=origin;
            liveBearingStop=galleryStops.Count;
            galleryStops.Add(("实敲承压",origin+new Vector3(0,.04f,-2.7f),0));
            if(factoryPlaster){
                reinforcedBearingStop=galleryStops.Count;
                galleryStops.Add(("钢筋混凝土承压",origin+new Vector3(0,.04f,3.0f),0));
            }
            if(proof=="live-bearing"||proof=="live-bearing-control")MountLiveBearing(0);
            if(proof=="reinforced-bearing"||proof=="reinforced-bearing-control")MountLiveBearing(1);
            if(replayBearing<0)return;
            bearingReplayBay=replayBearing;
            replayBearing=-1;
            GalleryGo(bearingReplayBay==0?liveBearingStop:reinforcedBearingStop);
            bearingReplayAt=connectionStep+100;
        }

        LiveBearingBay MountLiveBearing(int variant)
        {
            if(liveBearingBays[variant]!=null)return liveBearingBays[variant];
            var origin=liveBearingOrigin+Vector3.forward*(variant*5.7f);
            var column=GalleryCore(variant==0?"完整混凝土柱":"钢筋混凝土柱",origin,0,LiveColumnSize,false,variant==1);
            // Use a wider, heavier slab to test the section still held by the rebar.
            var panel=GalleryCore("真实自重试板",origin+Vector3.up*(LiveColumnSize.y+.008f),0,
                new Vector3(variant==0?2.12f:2.55f,.42f,1.42f),false);
            var body=panel.Wall.ReleaseWholeConcretePanel();
            // The guide keeps the test plate above the same column while leaving vertical motion free.
            body.constraints=RigidbodyConstraints.FreezePositionX|RigidbodyConstraints.FreezePositionZ
                |RigidbodyConstraints.FreezeRotationX|RigidbodyConstraints.FreezeRotationY;
            body.sleepThreshold=0;
            var deck=panel.Wall.ConcreteAtRest(origin+Vector3.up*(LiveColumnSize.y+.22f))??panel.Wall.Pieces[0];
            return liveBearingBays[variant]=new LiveBearingBay{Column=column,Deck=deck};
        }

        void LiveBearingControls()
        {
            int variant=currentGalleryStop==liveBearingStop?0:currentGalleryStop==reinforcedBearingStop?1:-1;
            if(variant<0||liveBearingBays[variant]==null)return;
            var bay=liveBearingBays[variant];var pressure=bay.Pressure;
            GUI.Box(new Rect(12,154,600,46), $"{bay.Column.name}承托楼板   先敲柱子，再停手观察");
            GUI.Label(new Rect(24,175,580,22),$"承压失效 {pressure.Failures}   ·   残截面 {pressure.Area*10000:F0} cm²   ·   剩余筋段 {bay.Column.Wall.LiveRodCount}");
            if(GUI.Button(new Rect(614,155,140,29),factoryPlaster?"复位并重放":"重放这串实敲")){
                replayBearing=variant;
                UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.name);
            }
            if(flatPlaster&&GUI.Button(new Rect(760,155,126,29),variant==0?"换成配筋":"换成无筋"))
                GalleryGo(variant==0?reinforcedBearingStop:liveBearingStop);
        }
        Ray LiveBearingRay(LiveBearingBay bay,Vector2 aim)=>new(bay.Column.transform.position+new Vector3(aim.x,aim.y,-.85f),Vector3.forward);
        void StepBearingReplay()
        {
            if(bearingReplayAt<0||bearingReplayShot>=LiveBearingTape.Length||
                connectionStep<bearingReplayAt+bearingReplayShot*BearingShotSpacing(bearingReplayBay))return;
            AimAction(LiveBearingRay(liveBearingBays[bearingReplayBay],LiveBearingTape[bearingReplayShot++]),8,0);
        }

        sealed class LiveBearingReading
        {
            public int tick,loose,failures,rods,bonds;
            public float load,area,utilization,hold,sectionY,deckY,tilt;
        }
        IEnumerator WitnessLiveBearing(bool control,bool reinforced)
        {
            var bay=MountLiveBearing(reinforced?1:0);
            var at=bay.Column.transform.position;
            var owner=bay.Column.Wall;
            var liveBearing=bay.Pressure;
            liveBearing.SuppressFailure=control;
            ViewNext(at+new Vector3(2.0f,1.38f,-3.95f),at+Vector3.up*.60f);
            for(int i=0;i<55;i++)NextStep();
            float startY=bay.Deck.Group.position.y;
            var shots=new List<object>();
            var trace=new List<LiveBearingReading>();
            void Observe()
            {
                trace.Add(new LiveBearingReading{tick=connectionStep,loose=owner.Free,failures=liveBearing.Failures,
                    load=liveBearing.Load,area=liveBearing.Area,utilization=liveBearing.Ratio,hold=liveBearing.Clock,
                    sectionY=liveBearing.Height,deckY=bay.Deck.Group.position.y,rods=owner.LiveRodCount,bonds=owner.IntactConcreteBonds,
                    tilt=Vector3.Angle(bay.Deck.Group.rotation*Vector3.up,Vector3.up)});
            }
            void Advance(int steps)
            {
                for(int i=0;i<steps;i++){NextStep();Observe();}
            }
            Advance(45);
            yield return new WaitForEndOfFrame();SaveHouseFrame("complete");
            // Both arms use the same shot tape. No geometry is pre-cut before the run.
            int lastHit=-1, stopTick;
            foreach(var aim in LiveBearingTape){
                var ray=LiveBearingRay(bay,aim);
                int contactsBefore=contacts.Count;
                var launched=connectionStep;
                AimAction(ray,8,0);
                Advance(BearingShotSpacing(reinforced?1:0));
                var contact=contacts.Skip(contactsBefore).FirstOrDefault(c=>c.piece>=0);
                if(contact!=null)lastHit=connectionStep;
                shots.Add(new{aim.x,aim.y,level=8,launched,piece=contact?.piece??-1});
            }
            stopTick=connectionStep;
            yield return new WaitForEndOfFrame();SaveHouseFrame("stopped");
            Advance(235);
            yield return new WaitForEndOfFrame();SaveHouseFrame("settled");
            var first=trace.FirstOrDefault(t=>t.failures>0);
            float drop=startY-trace.Last().deckY;
            var result=new{passed=true,control,reinforced,factoryPlaster,stopTick,lastHit,startY,drop,firstFailureTick=first?.tick??-1,
                firstFailedPiece=liveBearing.FirstFailedPiece?.Id??-1,liveBearing.FullArea,shots,trace};
            File.WriteAllText(Path.Combine(villageOutput,"live-bearing.json"),JsonConvert.SerializeObject(result,Formatting.Indented));
            HouseRequire(shots.Count>=2&&lastHit>0&&trace.Any(t=>t.area>0&&t.area<liveBearing.FullArea*(reinforced?.90f:.80f)&&t.load>40),
                "Shot tape did not create a load-bearing residual section");
            var stopped=trace.Single(t=>t.tick==stopTick);
            var settled=trace.Last();
            bool structuralChange=reinforced?settled.bonds<stopped.bonds||settled.rods<stopped.rods:
                settled.loose>stopped.loose&&(drop>.025f||trace.Max(t=>t.tilt)>4);
            HouseRequire(control?first==null&&drop<.015f:first!=null&&first.tick>stopTick&&structuralChange,
                "Expected pressure failure after the last shot");
            NextReport(result);
            Application.Quit(0);
        }
    }
}
