using System.Collections.Generic;
using System;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        internal Func<bool> UseSteelBearing {get;set;}
        readonly float[] steelShoeGap=new float[4];

        internal float BedHeightAt(Vector3 point)
        {
            var local=model.Root.InverseTransformPoint(point);
            bool left=Mathf.Abs(local.x-trackX[0])<Mathf.Abs(local.x-trackX[1]);
            local.x=left?trackX[0]:trackX[1];
            local.y=trackBedY[left?0:1];
            local.z=Mathf.Clamp(local.z,centre.z-half.z,centre.z+half.z);
            return model.Root.TransformPoint(local).y;
        }

        Quaternion SteelSupportTilt(Quaternion normalTarget,Quaternion yaw,float patchLength)
        {
            bool onRods=false;
            for(int i=0;i<4;i++)
                onRods|=contacts[i].collider&&YardStrand(contacts[i].collider);
            if(!onRods || Airborne || detached>=0)return normalTarget;
            // The nose shoes curve upward. A face under a raised shoe can appear
            // in the footprint while the vehicle is actually balancing on its heel.
            // Use measured front/rear and left/right gaps to settle that torque.
            for(int i=0;i<4;i++){
                var shape=contacts[i].collider;
                if(!shape)return normalTarget;
                float gap=ActualRubbleGap(shape,i/2,out var hit,true,i);
                if(!hit.collider)return normalTarget;
                steelShoeGap[i]=gap;
            }
            float pitch=(steelShoeGap[0]+steelShoeGap[2]-steelShoeGap[1]-steelShoeGap[3])*.5f;
            float roll=(steelShoeGap[0]+steelShoeGap[1]-steelShoeGap[2]-steelShoeGap[3])*.5f;
            var correction=Quaternion.Euler(Mathf.Atan(pitch/(patchLength*2))*Mathf.Rad2Deg*.5f,0,
                Mathf.Atan(roll/(trackX[1]-trackX[0]))*Mathf.Rad2Deg*.5f);
            return terrainTilt*yaw*correction*Quaternion.Inverse(yaw);
        }

        RaycastHit MeasuredSteelSupport(RaycastHit first,Vector3 origin,Vector3 extent,Quaternion yaw,
                                       Func<Collider,bool> blocks,int patch,out float profile)
        {
            profile=0;
            float LocalRise(RaycastHit face,float gap)=>Mathf.Max(0,model.Root.InverseTransformPoint(
                face.point+Vector3.up*gap).y-trackBedY[patch/2]);
            float gap=ActualRubbleGap(first.collider,patch/2,out var measured,true,patch);
            if(measured.collider){profile=LocalRise(measured,gap);return measured;}
            var candidates=Physics.BoxCastAll(origin,extent,Vector3.down,yaw,Mathf.Max(2.6f,origin.y+1),
                                               ~0,QueryTriggerInteraction.Ignore);
            Array.Sort(candidates,(a,b)=>a.distance.CompareTo(b.distance));
            foreach(var hit in candidates){
                if(hit.collider==first.collider||hit.distance<=.0001f||hit.normal.y<=.34f||!blocks(hit.collider)||
                   UnsettledMasonryPanel?.Invoke(hit.collider)==true)continue;
                if(!YardStrand(hit.collider))return hit;
                gap=ActualRubbleGap(hit.collider,patch/2,out measured,true,patch);
                if(measured.collider){profile=LocalRise(measured,gap);return measured;}
            }
            return default;
        }

        Collider settlingRod;
        Vector3 settlingPoint,settlingDirection;
        internal bool SteelSettleContact(out Collider rod,out Vector3 point,out Vector3 direction)
        {
            rod=settlingRod;point=settlingPoint;direction=settlingDirection;
            return Driving&&rod&&rod.enabled;
        }

        void ReadSettlingRod(Vector3 from,Quaternion before,Vector3 to,Quaternion after,Collider blocker)
        {
            if(!ImpactSteelAssembly||!YardStrand(blocker))return;
            var t=blocker.transform;
            if(!Physics.ComputePenetration(hull,to,after,blocker,t.position,t.rotation,out var normal,out _))return;
            var point=blocker.ClosestPoint(to+after*centre);
            var relative=Quaternion.Inverse(before)*(point-from);
            var travel=to+after*relative-point;
            if(travel.y>=-.00001f || Vector3.Dot(travel,normal)>=0)return;
            settlingRod=blocker;
            settlingPoint=point;
            settlingDirection=(Vector3.down-normal).normalized;
        }

        internal void ReadBellySupports(List<RaycastHit> bearings)
        {
            if(!ImpactSteelAssembly)return;
            // A rod under the belly may prevent descent before a shoe supports weight.
            // Only the underside of the hull can load a rod through this route.
            var hullCentre=Position+BodyRotation*centre;
            var extent=new Vector3(half.x-.002f,.003f,half.z-.002f);
            var underside=hullCentre-BodyRotation*Vector3.up*(half.y-extent.y);
            foreach(var hit in Physics.BoxCastAll(underside+Vector3.up*.012f,extent,Vector3.down,
                       BodyRotation,.018f,~0,QueryTriggerInteraction.Ignore)){
                if(hit.distance>.0001f&&hit.normal.y>.34f&&YardStrand(hit.collider))bearings.Add(hit);
            }
        }
    }

    public sealed partial class GroundLab
    {
        readonly List<RaycastHit> steelBearings=new(4);
        readonly List<Specimen.BearingLoad> pressurePatch=new(8);
        int steelLoadedBeats;
        bool holdBaseState;

        void StepSteelBearing()
        {
            steelBearings.Clear();
            int bearingCount=0;
            for(int patch=0;patch<4;patch++){
                var support=vehicle.SupportProbe(patch);
                if(!support.collider)continue;
                bool steelFace=vehicle.IsSteelSurface(support.collider)==true;
                if(steelFace && !holdBaseState && !impactPrevious && !impactOriginal){
                    float gap=vehicle.ActualRubbleGap(support.collider,patch/2,out var face,true,patch);
                    if(!face.collider||gap>PressGapLimit||gap<-.006f)continue;
                    support=face;
                }else if(!vehicle.IsActiveSupport(patch,PressGapLimit))continue;
                bearingCount++;
                if(vehicle.DetachedSide==patch/2 || !steelFace)continue;
                if(steel.OnSteelBed(support.point))continue;
                steelBearings.Add(support);
            }
            int treadCount=steelBearings.Count;
            vehicle.ReadBellySupports(steelBearings);
            for(int i=steelBearings.Count-1;i>=treadCount;i--){
                if(steel.OnSteelBed(steelBearings[i].point))steelBearings.RemoveAt(i);
            }
            bearingCount+=steelBearings.Count-treadCount;
            bool settling=vehicle.SteelSettleContact(out var rod,out var at,out var direction)&&!steel.OnSteelBed(at);
            if(settling&&steelBearings.Exists(hit=>hit.collider==rod))settling=false;
            if(settling)bearingCount++;
            if((steelBearings.Count==0&&!settling) || holdBaseState || impactPrevious || impactOriginal)return;
            // Share one fixed-step weight budget among all bearing patches, including ground.
            float impulse=GroundVehicle.ContactMassKg*Physics.gravity.magnitude*GroundWalker.Step/bearingCount;
            pressurePatch.Clear();
            bool changed=settling&&LoadSteelAt(rod,at,direction,impulse);
            foreach(var support in steelBearings){
                var shape=support.collider;
                if(!shape||!shape.enabled||!shape.gameObject.activeInHierarchy)continue;
                var point=shape.ClosestPoint(support.point);
                if((point-support.point).sqrMagnitude>PressGapLimit*PressGapLimit)continue;
                changed|=LoadSteelAt(shape,point,Vector3.down,impulse);
            }
            if(pressurePatch.Count>0)changed|=steel.PressPatch(pressurePatch);
            if(changed){
                Physics.SyncTransforms();
                steelLoadedBeats++;
            }
        }

        bool LoadSteelAt(Collider shape,Vector3 point,Vector3 direction,float impulse)
        {
            bool combined=!impactPointPressure;
            if(combined && steel.RebarFloorY.HasValue){
                // A crossed pair of rods occupies two diameters on the floor.
                // Once the track bed is supported at that height, the floor bears
                // the steady load. Only the remaining stroke does plastic work.
                float room=vehicle.BedHeightAt(point)-steel.RebarFloorY.Value;
                impulse*=steel.AvailableBearingTravel(room);
                if(impulse<.0001f)return false;
            }
            var body=shape.attachedRigidbody;
            if(body&&!body.isKinematic){
                if(steel.UseLooseRodResistance)vehicle.PushReleasedRod(body,direction*impulse,point);
                else body.AddForceAtPosition(direction*impulse,point,ForceMode.Impulse);
                return true;
            }
            if(!steel.TryContactStrand(shape,point,out var rod))return false;
            // At rest the contact can close only as fast as the supported
            // chassis could settle under gravity over this driving step.
            float stroke=Mathf.Min(.5f*Physics.gravity.magnitude*GroundWalker.Step*GroundWalker.Step,
                                   (.022f+.0105f*34)*impulse/FullPushDose);
            if(combined){
                pressurePatch.Add(new Specimen.BearingLoad(rod,direction,impulse,stroke));
                return false;
            }
            steel.PressStrand(rod,direction,stroke/(.022f+.0105f*34));
            return true;
        }
    }

    internal sealed partial class Specimen
    {
        internal bool OnSteelBed(Vector3 point)=>RebarFloorY.HasValue&&point.y<=RebarFloorY.Value+RodWidth+.002f;
        internal float AvailableBearingTravel(float room)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(2*RodWidth,4*RodWidth,room));

        internal void PressStrand(StrandHit hit,Vector3 direction,float share)
        {
            if(!exposedLinks.TryGetValue(hit.BarId,out var entry))return;
            var tangent=Root.InverseTransformDirection(hit.Segment.up);
            var failed=BendNetwork(entry.bar,hit.Point,direction,34,share,tangent);
            if(failed!=null)Resolve();
            RefreshRebar();
        }
    }
}
