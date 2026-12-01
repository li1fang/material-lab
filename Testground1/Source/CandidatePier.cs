using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class CandidatePier : MonoBehaviour
    {
        sealed class PierBench {
            internal float Width=.62f,Height=2.18f;
            internal int SizeIndex=0;
            internal Vector3 Base;
            internal Collider Whole;
            internal Transform Guide;
            internal PierLoad Slab;
        }
        sealed class PierLoad {
            internal Specimen Material;
            internal void WakeUp(){
                foreach(var piece in Material.Pieces)if(piece.Group)piece.Group.WakeUp();
            }
        }
        const int fractureSeed=1847;
        readonly List<Mesh> ownedMeshes=new();
        readonly PierBench pierBench=new();
        Transform site;
        Material concrete,concreteCut,steel;
        string note;
        // Mass of the original reference ball, used by the native local impact solver.
        readonly ReferenceBall ball=new();
        sealed class ReferenceBall {internal readonly float mass=.65f;}
        internal bool Owns(Collider collider)=>pierVolume!=null&&pierVolume.Owns(collider,pierBench.Whole);
        internal void Install(Vector3 foot,Specimen slab,ConcreteWallRuntime paints){
            site=transform;concrete=paints.Concrete;concreteCut=paints.Fracture;steel=paints.BareSteel;
            pierBench.Base=foot;pierBench.Slab=new PierLoad{Material=slab};
            var mount=new GameObject("Pier setup");mount.transform.SetParent(site,false);
            pierBench.Whole=mount.AddComponent<BoxCollider>();pierBench.Guide=mount.transform;
            MakeSpatialPier(pierBench,true);
            ((MeshCollider)pierBench.Whole).convex=true;
            if(pierVolume.Layout.Cells.Length!=40||pierVolume.Layout.Steel.Count(s=>s.Hoop)!=37||
                pierVolume.Layout.Steel.Count(s=>!s.Hoop)!=28)throw new InvalidOperationException("Original pier cage mismatch");
        }
        internal bool Hit(Collider target,Vector3 point,Vector3 direction,float speed){
            if(!Owns(target))return false;
            if(!pierVolume.Updating)StartCoroutine(SpatialPierImpact(pierVolume,target,point,direction.normalized,speed));
            return true;
        }
        internal void ToggleCage(){
            if(pierVolume.Clusters.Count>0)ShowSpatialCage(pierVolume,!pierVolume.SteelView);
        }
        void LateUpdate(){if(pierVolume!=null)DrawSpatialSteel();}
        Transform PierWire(string id)=>Shape(id,Vector3.zero,Vector3.one,steel,PrimitiveType.Cylinder).transform;
        GameObject Shape(string id,Vector3 world,Vector3 size,Material paint,PrimitiveType type=PrimitiveType.Cube){
            var go=GameObject.CreatePrimitive(type);go.name=id;go.transform.SetParent(site,false);
            go.transform.position=world;go.transform.localScale=size;
            var hull=go.GetComponent<Collider>();hull.enabled=false;Destroy(hull);
            go.GetComponent<Renderer>().sharedMaterial=paint;return go;
        }
        GameObject Geometry(string id,Transform parent,Mesh mesh,Material paint,Vector3 offset){
            var go=new GameObject(id);go.transform.SetParent(parent,false);go.transform.localPosition=offset;
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=paint;return go;
        }
        void OnDestroy(){foreach(var mesh in ownedMeshes)if(mesh)Destroy(mesh);}
    }
}
