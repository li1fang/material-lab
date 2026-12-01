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
        const float SeatTop=.32f;
        sealed class BearingBay
        {
            public string id;
            public Vector3 origin,loadOffset;
            public ConcreteWallRuntime column,deck,prop;
            public Rigidbody body;
            public float initialY,load,otherLoad,peakRatio;
            public float mass,bareMass,initialEdge;
            public readonly List<BearingReading> ticks=new();
            public int failedAt=-1,firstPiece=-1;
            public float firstDamage,integrityAtPreviousStep;
            public bool active;
            public int steps;
        }
        sealed class BearingReading
        {
            public int step,columnPiece;
            public float newtons,propNewtons,areaM2,capacityN,ratio,centreY,tilt,integrity,extraKg;
        }
        readonly List<BearingBay> bearingBays=new();
        int bearingStart=-1;
        Vector3 bearingOrigin;
        void RegisterBearingGallery(Vector3 origin){
            bearingOrigin=origin;
            bearingStart=galleryStops.Count;
            galleryStops.Add(("残柱承压",origin+new Vector3(3.25f,.04f,-3.45f),0));
        }
        void MountBearingGallery(){
            if(bearingBays.Count>0)return;
            for(int i=0;i<3;i++)bearingBays.Add(NewBearingBay(i,bearingOrigin+Vector3.right*i*3.25f));
        }
        BearingBay NewBearingBay(int condition,Vector3 origin,bool steel=false){
            string id=condition switch {0=>"完整支撑",1=>"窄残柱",_=>"窄残柱和垫块"};
            float width=condition==0?.46f:.145f,depth=.30f;
            var bay=new BearingBay{id=id,origin=origin};
            bay.column=GalleryCore(id+"/柱",origin+Vector3.left*.055f,0,new Vector3(width,SeatTop,depth),false,steel);
            var pressure=bay.column.Wall.Compression;
            // The narrow specimens start in the residual geometry used by this control.
            if(condition!=0)pressure.DamageChanged();
            pressure.Failed+=(piece,point,force)=>{
                if(bay.failedAt>=0)return;
                bay.failedAt=bay.steps+1;bay.firstPiece=piece.Id;
                bay.firstDamage=bay.integrityAtPreviousStep-bay.column.Wall.TrialConcreteIntegrity();
            };
            if(condition==2)
                bay.prop=GalleryCore(id+"/真实垫块",origin+Vector3.right*.164f,0,new Vector3(.21f,SeatTop-.0004f,.30f),false);
            // Constrain lateral drift and yaw. The plate can tip in the plane of the two supports.
            bay.deck=GalleryCore(id+"/试板",origin+new Vector3(0,SeatTop+.004f,0),0,new Vector3(1.48f,.16f,.73f),false);
            bay.body=bay.deck.Wall.ReleaseWholeConcretePanel();
            bay.body.constraints=RigidbodyConstraints.FreezePositionX|RigidbodyConstraints.FreezePositionZ
                |RigidbodyConstraints.FreezeRotationX|RigidbodyConstraints.FreezeRotationY;
            bay.body.sleepThreshold=0;
            bay.initialY=bay.body.position.y;bay.bareMass=bay.body.mass;bay.mass=bay.bareMass;
            bay.initialEdge=LowPlateEdge(bay);
            return bay;
        }
        static float LowPlateEdge(BearingBay bay)=>bay.deck.Wall.Pieces
            .Where(p=>p.Group==bay.body).Select(p=>p.Hull.bounds.min.y).DefaultIfEmpty(bay.body.position.y).Min();
        void BearingControls(){
            if(!materialNext||currentGalleryStop!=bearingStart)return;
            if(GUI.Button(new Rect(12,155,200,29),"给三块板加同样重量"))foreach(var bay in bearingBays.Take(3))LoadBay(bay,10);
            if(GUI.Button(new Rect(220,155,140,29),"卸下配重"))foreach(var bay in bearingBays.Take(3))LoadBay(bay,0);
            if(bearingBays.Count>=3){
                var b=bearingBays[1];var v=bearingBays[2];
                GUI.Label(new Rect(12,186,610,28),$"窄柱 {b.load:F0} N   ·   加垫组柱 {v.load:F0} N   垫块 {v.otherLoad:F0} N");
            }
        }
        void LoadBay(BearingBay bay,float extraKg){
            bay.mass=bay.bareMass+extraKg;
            bay.body.mass=bay.loadOffset==Vector3.zero?bay.mass:bay.bareMass;
            bay.body.WakeUp();bay.active=true;
            bay.integrityAtPreviousStep=bay.column.Wall.TrialConcreteIntegrity();
        }
        void StepBearingGallery(float dt){
            foreach(var bay in bearingBays){
                if(!bay.body||!bay.active)continue;
                bay.steps++;
                if(bay.loadOffset!=Vector3.zero)
                    bay.body.AddForceAtPosition(Physics.gravity*(bay.mass-bay.bareMass),bay.body.worldCenterOfMass+bay.loadOffset,ForceMode.Force);
                var pressure=bay.column.Wall.Compression;
                bay.load=pressure.Load;bay.otherLoad=bay.prop?bay.prop.Wall.Compression.Load:0;
                bay.peakRatio=Mathf.Max(bay.peakRatio,pressure.Ratio);
                if(accessProof){
                    bay.integrityAtPreviousStep=bay.column.Wall.TrialConcreteIntegrity();
                    bay.ticks.Add(new BearingReading{step=bay.steps,columnPiece=pressure.FirstFailedPiece?.Id??-1,newtons=bay.load,
                        propNewtons=bay.otherLoad,areaM2=pressure.Area,capacityN=pressure.Capacity,ratio=pressure.Ratio,centreY=bay.body.position.y,
                        tilt=Vector3.Angle(bay.body.transform.up,Vector3.up),integrity=bay.integrityAtPreviousStep,extraKg=bay.mass-bay.bareMass});
                }
            }
        }
        IEnumerator BearingWitness(){
            HouseRequire(bearingStart>=0,"Residual-column station is missing");
            MountBearingGallery();
            for(int i=0;i<45;i++)NextStep();
            var at=bearingBays[0].origin+new Vector3(3.25f,0,0);
            ViewNext(at+new Vector3(0,1.1f,-8.8f),at+Vector3.up*.55f);
            yield return new WaitForEndOfFrame();SaveHouseFrame("bearing-before");
            var light=NewBearingBay(1,at+new Vector3(-3,0,9));bearingBays.Add(light);
            var interrupted=NewBearingBay(1,light.origin+Vector3.right*3.25f);bearingBays.Add(interrupted);
            var steel=NewBearingBay(1,interrupted.origin+Vector3.right*3.25f,true);bearingBays.Add(steel);
            var offset=NewBearingBay(1,steel.origin+Vector3.right*3.25f);bearingBays.Add(offset);
            for(int i=0;i<45;i++)NextStep();
            offset.loadOffset=new Vector3(.075f,0,0);
            foreach(var bay in bearingBays)LoadBay(bay,bay==light?0:10);
            // The shared section solver breaks the residual column in stages.
            // Keep the same load on it for long enough to observe the final seat.
            for(int step=0;step<420;step++){
                if(step==5)LoadBay(interrupted,0);
                NextStep();
            }
            yield return new WaitForEndOfFrame();SaveHouseFrame("bearing-after");
            var rows=bearingBays.Select(b=>new{b.id,b.failedAt,failures=b.column.Wall.Compression.Failures,b.firstPiece,b.firstDamage,b.peakRatio,
                dropM=b.initialY-b.body.position.y,edgeDropM=b.initialEdge-LowPlateEdge(b),propSamples=b.ticks.Count(t=>t.propNewtons>1),
                attachedBars=b.column.Wall.Pieces.Sum(p=>b.column.Wall.LiveBars(p)),samples=b.ticks}).ToArray();
            File.WriteAllText(Path.Combine(villageOutput,"bearing.json"),JsonConvert.SerializeObject(rows,Formatting.Indented));
            HouseRequire(rows[0].failedAt<0&&rows[1].failedAt>0&&rows[1].firstDamage>0&&rows[1].edgeDropM>.065f
                && rows[2].failedAt<0&&rows[2].propSamples>100&&rows[2].samples.Count(t=>t.newtons>1&&t.propNewtons>1)>100
                && rows[3].failedAt<0&&rows[4].failedAt<0&&rows[5].firstDamage>0&&rows[5].attachedBars>0
                && rows[6].failedAt>0,"Bearing response differed from expected");
            NextReport(new{passed=true,proof="bearing",factoryPlaster,rows,stepSeconds=Time.fixedDeltaTime});
            Application.Quit(0);
        }
    }
}
