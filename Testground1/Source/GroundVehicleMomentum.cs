using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        internal const float CrawlCap=1.6f, FastCap=7.5f;
        const float BrakeRate=11f, CoastRate=1.2f;

        [Serializable] sealed class RecoilKey { public float frame,weight; }
        [Serializable] sealed class RecoilCurve
        {
            public string sourceSha;
            public float fps,travelM;
            public RecoilKey[] keys;

            public float Weight(float seconds)
            {
                float frame=seconds*fps;
                for(int i=1;i<keys.Length;i++)
                {
                    var a=keys[i-1];var b=keys[i];
                    if(frame<=b.frame)
                        return Mathf.Lerp(a.weight,b.weight,Mathf.InverseLerp(a.frame,b.frame,frame));
                }
                return 0;
            }
        }

        RecoilCurve recoil;
        Transform suspendedBody;
        Vector3 baseTurretPosition,baseBarrelPosition,shotAxisLocal;
        float throttleTime,drivePitch,pitchVelocity,shotAge,previousSpeed,nextImpactDriveSpeed;
        bool serviceBrake;

        internal bool HasMomentum=>suspendedBody!=null;
        internal float DriveCap {get;set;}=FastCap;
        internal float RoadSpeed {get;private set;}
        internal float LongitudinalAcceleration {get;private set;}
        internal float NoseUp {get;private set;}
        internal float BodyRoll {get;private set;}
        internal float BarrelTravel {get;private set;}
        internal string RecoilSource=>recoil.sourceSha;
        internal float AuthoredBarrelTravel=>recoil.travelM;

        internal void EnableMomentum()
        {
            if(HasMomentum)return;
            var source=Resources.Load<TextAsset>("RangeTankRecoil");
            recoil=source?JsonUtility.FromJson<RecoilCurve>(source.text):null;
            if(recoil==null||recoil.keys==null||recoil.keys.Length<2||recoil.fps<=0||recoil.travelM<=0)
                throw new InvalidDataException("Missing T-34 recoil motion");

            baseTurretPosition=model.Turret.localPosition;
            baseBarrelPosition=model.Barrel.localPosition;
            var gear=new HashSet<Transform>();
            for(int side=0;side<2;side++)
                foreach(var item in model.TrackShoes(side).Concat(model.TrackWheels(side)))gear.Add(item.transform);
            var upper=model.Root.Cast<Transform>().Where(t=>!gear.Contains(t)).ToArray();
            // The body can lean around its centre. The gear keeps its existing
            // ground solution and the visual turret and seat follow the lean.
            suspendedBody=RangeTankModel.Node("T-34 sprung art",model.Root,new Vector3(0,.25f,0));
            foreach(var node in upper)node.SetParent(suspendedBody,true);
            ResetMomentum();
        }

        void ResetMomentum()
        {
            throttleTime=drivePitch=pitchVelocity=previousSpeed=0;
            nextImpactDriveSpeed=0;
            RoadSpeed=LongitudinalAcceleration=NoseUp=BodyRoll=BarrelTravel=0;
            shotAge=float.PositiveInfinity;
            serviceBrake=false;
        }

        float ResolveMomentumSpeed()
        {
            float retry=nextImpactDriveSpeed;
            nextImpactDriveSpeed=0;
            bool reversing=Speed*lever<0;
            if(serviceBrake||reversing||Mathf.Abs(lever)<.001f)
            {
                throttleTime=0;
                return Mathf.MoveTowards(Speed,0,(serviceBrake||reversing?BrakeRate:CoastRate)*Dt);
            }
            if(currentBlock||touching)throttleTime=0;
            else throttleTime+=Dt;
            float cap=lever>0?DriveCap:Mathf.Min(DriveCap,3.5f);
            float target=lever*cap*Traction;
            if(retry*target>0&&Mathf.Abs(retry)>Mathf.Abs(Speed))
                Speed=Mathf.Sign(target)*Mathf.Min(Mathf.Abs(target),Mathf.Abs(retry));
            float rate=Mathf.Lerp(2.2f,5f,Mathf.Clamp01(throttleTime/.36f));
            return Mathf.MoveTowards(Speed,target,rate*Dt);
        }

        void QueueImpactRetry(float driveSpeed)=>nextImpactDriveSpeed=driveSpeed;

        float ClosingSpeedAtContact(Vector3 approach,Vector3 normal)
        {
            float travelled=Mathf.Max(0,RoadSpeed*Mathf.Sign(Speed));
            return Mathf.Min(travelled,Mathf.Abs(Speed))*Mathf.Max(0,-Vector3.Dot(approach,normal.normalized));
        }

        static float UrgencyAtClosingSpeed(float speed)
            =>speed<=CrawlCap+.001f?0:Mathf.SmoothStep(0,1,Mathf.InverseLerp(CrawlCap,FastCap,speed));

        void AdvanceMomentumReaction(float travel)
        {
            RoadSpeed=travel/Dt;
            LongitudinalAcceleration=(RoadSpeed-previousSpeed)/Dt;
            previousSpeed=RoadSpeed;
            shotAge+=Dt;
            float target=Airborne||currentBlock||LockFirstWallNose?0:Mathf.Clamp(LongitudinalAcceleration*.25f,-1.7f,1.7f);
            drivePitch=Mathf.SmoothDamp(drivePitch,target,ref pitchVelocity,.14f,30f,Dt);
        }

        void StartMomentumRecoil(Vector3 worldAxis)
        {
            shotAxisLocal=Quaternion.Inverse(BodyRotation)*worldAxis.normalized;
            shotAge=0;
        }

        void PoseSuspendedBody()
        {
            float weight=recoil.Weight(shotAge);
            NoseUp=Mathf.Clamp(drivePitch+shotAxisLocal.z*.63f*weight,-2,2);
            BodyRoll=shotAxisLocal.x*.63f*weight;
            suspendedBody.localRotation=Quaternion.Euler(-NoseUp,0,BodyRoll);
            model.Barrel.localPosition=baseBarrelPosition;
        }

        void ApplyBarrelRecoil()
        {
            var localBore=model.Barrel.localRotation*model.Muzzle.localPosition.normalized;
            model.Barrel.localPosition=baseBarrelPosition-localBore*(recoil.travelM*recoil.Weight(shotAge));
            BarrelTravel=Vector3.Distance(baseBarrelPosition,model.Barrel.localPosition);
        }
    }
}
