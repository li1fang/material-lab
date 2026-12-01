using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class SteelRestWitness
        {
            readonly List<object> frames=new();
            readonly Dictionary<CapsuleCollider,(Vector3 a,Vector3 b)> last=new();
            readonly Dictionary<Rigidbody,int> ids=new();
            int activeLast,unsupportedLast,movingLast,shapeCountLast,maxBodies;
            float lateMax;

            internal void Observe(Specimen material,GroundVehicle vehicle,int beat)
            {
                var shapes=material.Root.GetComponentsInChildren<CapsuleCollider>().Where(c=>c.enabled).ToArray();
                var sample=new List<object>();
                int active=0,unsupported=0,moving=0,count=0;
                float peak=0;
                foreach(var group in shapes.Where(s=>s.attachedRigidbody&&!s.attachedRigidbody.isKinematic)
                                           .GroupBy(s=>s.attachedRigidbody)){
                    var body=group.Key;
                    if(!ids.TryGetValue(body,out int id))ids.Add(body,id=ids.Count+1);
                    float low=float.PositiveInfinity,high=float.NegativeInfinity,motion=0;
                    string support=null;
                    foreach(var rod in group){
                        var bounds=rod.bounds;low=Mathf.Min(low,bounds.min.y);high=Mathf.Max(high,bounds.max.y);
                        var tr=rod.transform;
                        var axis=Vector3.zero;axis[rod.direction]=rod.height*.5f;
                        var a=tr.TransformPoint(rod.center+axis);var b=tr.TransformPoint(rod.center-axis);
                        if(last.TryGetValue(rod,out var p))
                            motion=Mathf.Max(motion,Mathf.Max(Vector3.Distance(a,p.a),Vector3.Distance(b,p.b)));
                        last[rod]=(a,b);
                        if(support!=null)continue;
                        foreach(var other in Physics.OverlapBox(bounds.center,bounds.extents+Vector3.one*.012f)){
                            if(other.attachedRigidbody==body||other.isTrigger)continue;
                            if(Physics.ComputePenetration(rod,tr.position-Vector3.up*.012f,tr.rotation,
                                    other,other.transform.position,other.transform.rotation,out var normal,out _)&&normal.y>.35f){
                                support=other.name;break;
                            }
                        }
                    }
                    if(!body.IsSleeping())active++;
                    if(support==null)unsupported++;
                    if(motion>.002f)moving++;
                    peak=Mathf.Max(peak,motion);count+=group.Count();
                    sample.Add(new{id,shapes=group.Count(),first=group.First().name,low,high,support,
                        asleep=body.IsSleeping(),speed=body.linearVelocity.magnitude,spin=body.angularVelocity.magnitude,
                        gravity=body.useGravity,bodyY=body.position.y,motion});
                }
                maxBodies=Mathf.Max(maxBodies,sample.Count);
                if(beat>=226)lateMax=Mathf.Max(peak,lateMax);
                movingLast=moving;unsupportedLast=unsupported;activeLast=active;shapeCountLast=count;
                frames.Add(new{beat,vehicleZ=vehicle.Position.z,active,unsupported,moving,peak,count,sample});
            }
            internal void Save(string directory,int exitBeat)
            {
                var proof=new{exitBeat,maxBodies,shapeCountLast,activeLast,unsupportedLast,movingLast,lateMax,frames};
                File.WriteAllText(Path.Combine(directory,"debris.json"),JsonConvert.SerializeObject(proof));
            }
        }
    }
}
