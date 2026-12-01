using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    // A capsule rolling without slip loses very little energy to contact
    // friction. Apply rolling resistance only while its released assembly has
    // an actual stationary bearing surface. Unity still owns gravity and sleep.
    internal sealed class LooseRodRest : MonoBehaviour
    {
        Rigidbody body;
        float freeLinear,freeAngular;
        Vector3 supportNormal;
        bool onVehicle,rolling;

        internal void Initialize(Rigidbody released)
        {
            body=released;
            body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            freeLinear=body.linearDamping;
            freeAngular=body.angularDamping;
        }

        void OnCollisionEnter(Collision contact)=>ReadContact(contact);
        void OnCollisionStay(Collision contact)=>ReadContact(contact);

        void ReadContact(Collision collision)
        {
            var other=collision.rigidbody;
            if(other&&other.isKinematic){onVehicle=true;return;}
            if(other&&!other.IsSleeping())return;
            for(int i=0;i<collision.contactCount;i++){
                var n=collision.GetContact(i).normal;
                if(n.y>.45f&&n.y>supportNormal.y)supportNormal=n;
            }
        }

        internal void AfterPhysics(BoxCollider hull)
        {
            bool supported=supportNormal.y>0;
            if(!body.IsSleeping()){
                // Preserve the accepted behaviour while the vehicle is doing work
                // on the metal, including speculative near-hull contact.
                var centre=body.worldCenterOfMass;
                bool clear=!onVehicle&&(hull.ClosestPoint(centre)-centre).sqrMagnitude>.16f;
                bool rest=supported&&clear&&Mathf.Abs(Vector3.Dot(body.linearVelocity,supportNormal))<.15f;
                if(rolling!=rest){
                    rolling=rest;
                    body.linearDamping=rest?Mathf.Max(freeLinear,1.8f):freeLinear;
                    body.angularDamping=rest?Mathf.Max(freeAngular,5f):freeAngular;
                }
            }
            supportNormal=Vector3.zero;onVehicle=false;
        }
    }

    internal sealed partial class Specimen
    {
        internal bool UseLooseRodResistance {get;set;}
        readonly List<LooseRodRest> releasedRods=new();

        bool TrackAttachedEnd(SteelEnd end)=>!end.Loose&&
            (!UseLooseRodResistance||!end.Root.GetComponentInParent<Rigidbody>());

        void RegisterReleasedSteel(Rigidbody body)
        {
            var rest=body.gameObject.AddComponent<LooseRodRest>();
            rest.Initialize(body);
            releasedRods.Add(rest);
        }

        internal void SettleReleasedSteel(GroundVehicle vehicle)
        {
            for(int i=releasedRods.Count-1;i>=0;i--){
                var rest=releasedRods[i];
                if(rest)rest.AfterPhysics(vehicle.ChassisCollider);
                else releasedRods.RemoveAt(i);
            }
        }
    }

    internal sealed partial class GroundVehicle
    {
        // Weight on an anchored mesh bends it. Once free, a rod can only take
        // enough impulse to catch up to the surface at their shared contact.
        internal void PushReleasedRod(Rigidbody body,Vector3 impulse,Vector3 point)
        {
            var axis=impulse.normalized;
            var velocity=hullBody.GetPointVelocity(point);
            float forward=Vector3.Dot(BodyRotation*Vector3.forward*RoadSpeed,axis);
            float closing=Mathf.Max(Vector3.Dot(velocity,axis),forward)-Vector3.Dot(body.GetPointVelocity(point),axis);
            if(closing<=0)return;
            float amount=Mathf.Min(impulse.magnitude,closing/InverseMassAtPoint(body,point,axis));
            body.AddForceAtPosition(axis*amount,point,ForceMode.Impulse);
        }
    }
}
