using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal readonly struct ConcreteContact
    {
        internal readonly Specimen.Piece Piece;
        internal readonly Vector3 Point,Direction;
        internal readonly float Impulse,ClosingSpeed;

        internal ConcreteContact(Specimen.Piece piece,Vector3 point,Vector3 direction,float impulse,float closingSpeed)
        {Piece=piece;Point=point;Direction=direction;Impulse=impulse;ClosingSpeed=closingSpeed;}
    }

    [Serializable] internal sealed class ConcreteContactReading
    {
        [NonSerialized] internal Specimen SourceMaterial;
        public string source;
        public float sourceMassKg,targetMassKg,closingMps,normalImpulseNs,transferJ,appliedWork;
        public bool sourceFixed,targetFixed;
        public int points,damagedPieces,openedBonds;
        public float newChipVolumeM3;
    }

    internal sealed class ConcreteCollisionReceiver : MonoBehaviour
    {
        Rigidbody body;
        Specimen specimen;
        internal void Initialize(Rigidbody value,Specimen material){body=value;specimen=material;}
        void OnEnable()=>ConcreteContactPhysics.Receivers.Add(this);
        void OnDisable()=>ConcreteContactPhysics.Receivers.Remove(this);
        void OnCollisionEnter(Collision hit)=>Collect(hit);
        void OnCollisionStay(Collision hit)=>Collect(hit);

        internal Rigidbody Body=>body;
        internal Specimen Specimen=>specimen;

        void Collect(Collision hit)
        {
            if(body&&ConcreteContactPhysics.Recording)ConcreteContactPhysics.Collect(this,hit);
        }
    }

    internal static class ConcreteContactPhysics
    {
        readonly struct Motion
        {
            internal readonly Vector3 Origin,Linear,Angular;
            internal readonly float Mass;
            internal Motion(Rigidbody body)
            {Origin=body.worldCenterOfMass;Linear=body.linearVelocity;Angular=body.angularVelocity;Mass=body.mass;}
            internal Vector3 At(Vector3 point)=>Linear+Vector3.Cross(Angular,point-Origin);
        }

        sealed class Batch
        {
            internal readonly List<ConcreteContact> Points=new();
            internal float SourceMass,TargetMass;
            internal string Source;
            internal Specimen SourceMaterial;
        }

        internal static readonly HashSet<ConcreteCollisionReceiver> Receivers=new();
        static readonly Dictionary<Rigidbody,Motion> motions=new();
        static readonly Dictionary<Rigidbody,ConcreteCollisionReceiver> byBody=new();
        static readonly Dictionary<(Specimen target,Rigidbody targetBody,Rigidbody peer,Collider fixedPeer),Batch> contacts=new();
        internal static bool Recording {get;private set;}

        internal static void Step(float seconds)
        {
            LayerChipClock.FactoryClock?.BeginStep();
            LayerChipClock.FactoryClock?.Advance(seconds);
            ConcreteWallRuntime.AdvanceMaterials(seconds);
            motions.Clear();byBody.Clear();contacts.Clear();
            foreach(var receiver in Receivers){
                if(!receiver||!receiver.Body)continue;
                var body=receiver.Body;
                motions.Add(body,new Motion(body));
                byBody.Add(body,receiver);
            }
            ConcreteCompression.BeginStep();
            Recording=true;
            try{Physics.Simulate(seconds);}
            finally{Recording=false;}
            foreach(var entry in contacts){
                var batch=entry.Value;
                entry.Key.target.ApplyContactImpact(batch.Points,batch.SourceMass,batch.TargetMass,batch.Source,batch.SourceMaterial);
            }
            contacts.Clear();
            ConcreteCompression.EndStep(seconds);
        }

        internal static void Collect(ConcreteCollisionReceiver receiver,Collision hit)
        {
            var peer=hit.rigidbody;
            // Kinematic vehicle sweeps submit their patch explicitly. Small spall uses the existing effect layer.
            if(hit.collider.gameObject.layer==2||(peer&&peer.isKinematic))return;
            if(!motions.TryGetValue(receiver.Body,out var moving))return;
            ConcreteCollisionReceiver other=null;
            if(peer)byBody.TryGetValue(peer,out other);
            if(other&&other.Specimen==receiver.Specimen)return;
            var peerMotion=peer?(motions.TryGetValue(peer,out var recorded)?recorded:new Motion(peer)):default;
            // PhysX delivers the dynamic body's callback even when the opposite
            // fragment is static. Reuse the scored contact; never make the wall
            // kinematic or add an extra impact/impulse to its colliders.
            var fixedWall=peer?null:hit.collider.GetComponentInParent<ConcreteWallRuntime>();
            bool fixedConcrete=fixedWall&&fixedWall.Wall!=null&&fixedWall.Wall.IsConcrete;
            if(!receiver.Specimen.IsConcrete&&!fixedConcrete)return;
            for(int i=0;i<hit.contactCount;i++){
                var point=hit.GetContact(i);
                if(!receiver.Specimen.TryConcreteReceiver(point.thisCollider,out var movingPiece)||movingPiece.Group!=receiver.Body)continue;
                float speed=Vector3.Dot(moving.At(point.point)-peerMotion.At(point.point),-point.normal);
                float impulse=Mathf.Abs(Vector3.Dot(point.impulse,point.normal));
                if(receiver.Specimen.IsConcrete){
                    Accumulate(movingPiece,receiver.Body,peer,peer?null:hit.collider,
                        peer?peerMotion.Mass:float.PositiveInfinity,moving.Mass,other?other.Specimen:null,
                        other&&other.Specimen.IsConcrete?other.Specimen.Root.parent.name:hit.collider.name,
                        point.point,point.normal,impulse,speed);
                }
                if(fixedConcrete&&fixedWall.Targets.TryGetValue(point.otherCollider,out var supported)&&!supported.Group){
                    supported.Owner.Compression.Sample(receiver.Body,supported,point.point,point.normal,speed,impulse);
                    supported.Owner.ObserveBearingPoint?.Invoke(movingPiece,supported,speed,impulse);
                    Accumulate(supported,null,receiver.Body,null,moving.Mass,float.PositiveInfinity,receiver.Specimen,
                        point.thisCollider.name,point.point,-point.normal,impulse,speed);
                }
            }
        }

        static void Accumulate(Specimen.Piece piece,Rigidbody targetBody,Rigidbody peer,Collider fixedPeer,
            float sourceMass,float targetMass,Specimen sourceMaterial,string sourceName,
            Vector3 point,Vector3 direction,float impulse,float speed)
        {
            if(speed<.75f||impulse<.02f)return;
            var key=(piece.Owner,targetBody,peer,fixedPeer);
            if(!contacts.TryGetValue(key,out var batch)){
                batch=new Batch{SourceMass=sourceMass,TargetMass=targetMass,Source=sourceName,SourceMaterial=sourceMaterial};
                contacts.Add(key,batch);
            }
            batch.Points.Add(new ConcreteContact(piece,point,direction,impulse,speed));
        }
    }

    internal sealed partial class Specimen
    {
        internal Action<ConcreteContactReading> ObserveConcreteContact {get;set;}
        internal Action<Piece,Piece,float,float> ObserveBearingPoint {get;set;}
        internal bool TryConcreteReceiver(Collider collider,out Piece piece)=>app.Targets.TryGetValue(collider,out piece);

        internal void ApplyContactImpact(IReadOnlyList<ConcreteContact> points,float sourceMass,float targetMass,string source,
            Specimen sourceMaterial=null)
        {
            if(!IsConcrete||points.Count==0)return;
            float speed=points.Max(point=>point.ClosingSpeed);
            float impulse=points.Sum(point=>point.Impulse);
            float contactWork=points.Sum(point=>point.Impulse*point.ClosingSpeed)*.5f;
            float effectiveMass=1f/(1f/sourceMass+1f/targetMass);
            float transfer=Mathf.Min(contactWork,.5f*effectiveMass*speed*speed);
            // Translate a physical contact patch into the existing concrete bond-work units once.
            const float joulesPerWork=50f;
            float scale=contactWork>0?transfer/contactWork/joulesPerWork:0;
            var reading=new ConcreteContactReading{source=source,SourceMaterial=sourceMaterial,sourceFixed=float.IsPositiveInfinity(sourceMass),
                targetFixed=float.IsPositiveInfinity(targetMass),sourceMassKg=float.IsPositiveInfinity(sourceMass)?0:sourceMass,
                targetMassKg=float.IsPositiveInfinity(targetMass)?0:targetMass,closingMps=speed,
                normalImpulseNs=impulse,transferJ=transfer,points=points.Count};
            var patch=points.GroupBy(point=>point.Piece).OrderBy(group=>group.Key.Id);
            int before=IntactConcreteBonds;
            float allChipsBefore=ObserveConcreteContact!=null?Pieces.Sum(p=>p.ChipVolume):0;
            bool resolve=false;
            foreach(var group in patch){
                var piece=group.Key;
                float work=group.Sum(point=>point.Impulse*point.ClosingSpeed)*.5f*scale;
                if(work<.38f*ConcreteStrength)continue;
                float weight=group.Sum(point=>point.Impulse);
                Vector3 pointAt=group.Aggregate(Vector3.zero,(at,point)=>at+point.Point*point.Impulse)/weight;
                Vector3 direction=group.Aggregate(Vector3.zero,(sum,point)=>sum+point.Direction*point.Impulse).normalized;
                if(direction.sqrMagnitude<.01f)continue;
                var materialPoint=piece.Rest+piece.T.InverseTransformPoint(pointAt);
                int power=Mathf.Clamp(Mathf.RoundToInt((work-.31f)/.33f),1,34);
                float previousChip=piece.ChipVolume;
                resolve|=DamageConcrete(piece,pointAt,materialPoint,direction,work,power,true);
                reading.appliedWork+=work;
                reading.damagedPieces++;
                reading.newChipVolumeM3+=piece.ChipVolume-previousChip;
                foreach(var joint in Incident(piece))if(joint.Bars!=null)DrawBars(joint);
            }
            if(resolve){Resolve();RefreshRebar();Physics.SyncTransforms();}
            reading.openedBonds=before-IntactConcreteBonds;
            if(ObserveConcreteContact!=null)reading.newChipVolumeM3=Pieces.Sum(p=>p.ChipVolume)-allChipsBefore;
            ObserveConcreteContact?.Invoke(reading);
        }
    }
}
