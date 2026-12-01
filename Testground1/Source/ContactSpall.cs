using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        const int FreshCut=-10;
        Mesh FacetMesh(PowerWall.Cell cell,Vector3 origin,bool chipped)
        {
            var verts=new List<Vector3>();var skin=new List<int>();var cut=new List<int>();
            foreach(var f in cell.Faces){
                var indices=chipped||f.Other>=0||f.Other==FreshCut?cut:skin;
                int at=verts.Count;
                verts.AddRange(f.Loop.Select(v=>v-origin));
                for(int i=1;i+1<f.Loop.Length;i++){indices.Add(at);indices.Add(at+i);indices.Add(at+i+1);}
            }
            var m=new Mesh{subMeshCount=2};
            m.SetVertices(verts);m.SetTriangles(skin,0);m.SetTriangles(cut,1);m.RecalculateNormals();
            TextureCoordinates(m,origin);meshes.Add(m);return m;
        }
        internal static bool CutChip(PowerWall.Cell source,Vector3 local,Vector3 normal,int seed,float radius,float depth,
            out List<PowerWall.Cell> remainder,out PowerWall.Cell removed,bool allowWhole=false,bool rejectOutside=false)
        {
            var u=Vector3.Cross(normal,Mathf.Abs(normal.y)<.85f?Vector3.up:Vector3.right).normalized;
            var v=Vector3.Cross(normal,u);
            remainder=null;
            removed=null;
            System.Span<Vector3> planes=stackalloc Vector3[6];
            System.Span<float> distances=stackalloc float[6];
            int whollyInside=0;
            for(int i=0;i<planes.Length;i++){
                float angle=(i+seed*.19f)*2*Mathf.PI/5;
                var plane=i==5?-normal:(u*Mathf.Cos(angle)+v*Mathf.Sin(angle)-normal*.85f).normalized;
                float distance=Vector3.Dot(plane,local)+(i==5?depth:radius*(1+.09f*Mathf.Cos(i*4.1f)));
                planes[i]=plane;distances[i]=distance;
                if(!rejectOutside)continue;
                // A convex solid wholly outside one cutter plane has no removable volume.
                // Keep a margin wider than the clipping tolerance at shared edges.
                bool outside=true,inside=true;
                foreach(var point in source.Points){
                    float d=Vector3.Dot(plane,point)-distance;
                    if(d<=.00006f)outside=false;
                    if(d>=-.00006f)inside=false;
                    if(!inside&&!outside)break;
                }
                if(outside)return false;
                if(inside)whollyInside|=1<<i;
            }
            remainder=new List<PowerWall.Cell>();
            var chip=source.Faces.ToList();
            PowerWall.Cell Solid(List<PowerWall.Face> faces){
                if(faces.Count<4)return null;
                var c=new PowerWall.Cell{Faces=faces.ToArray()};PowerWall.Measure(c);
                return c.Volume>2e-8f?c:null;
            }
            for(int i=0;i<planes.Length;i++){
                if((whollyInside&(1<<i))!=0)continue;
                var plane=planes[i];float distance=distances[i];
                var outside=Solid(PowerWall.Clip(chip,-plane,-distance,FreshCut));
                if(outside!=null)remainder.Add(outside);
                chip=PowerWall.Clip(chip,plane,distance,FreshCut);
                if(chip.Count<4)return false;
            }
            removed=Solid(chip);
            if(removed==null||(!allowWhole&&remainder.Count==0))return false;
            float sum=remainder.Sum(c=>c.Volume)+removed.Volume;
            if(Mathf.Abs(sum-source.Volume)>source.Volume*.005f)return false;
            return true;
        }
        bool ChipContact(Piece p,Vector3 local,Vector3 direction,int power,Vector3 normal,int seed)
        {
            var u=Vector3.Cross(normal,Mathf.Abs(normal.y)<.85f?Vector3.up:Vector3.right).normalized;
            if(!CutChip(p.Cell,local,normal,seed,.061f+.005f*power,.023f+.004f*power,out var remainder,out var removed))
                return false;
            p.AfterSpall=remainder;
            var old=p.Hull;old.enabled=false;app.Targets.Remove(old);Object.Destroy(old);
            p.T.GetComponent<MeshRenderer>().enabled=false;
            foreach(var solid in remainder){
                var mesh=FacetMesh(solid,p.Cell.Centre,false);
                var t=new GameObject("Spalled hull"){layer=app.CollisionLayer}.transform;t.SetParent(p.T,false);
                t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                t.gameObject.AddComponent<MeshRenderer>().sharedMaterials=new[]{app.Concrete,app.Fracture};
                var hull=ConvexHull(t,mesh);
                app.Targets.Add(hull,p);
            }
            var flake=new GameObject("Contact chip");flake.transform.SetParent(Root,false);
            var rest=p.T.TransformPoint(removed.Centre-p.Cell.Centre);
            flake.transform.position=rest;flake.transform.rotation=p.T.rotation;
            var flakeMesh=FacetMesh(removed,removed.Centre,false);
            flake.AddComponent<MeshFilter>().sharedMesh=flakeMesh;
            flake.AddComponent<MeshRenderer>().sharedMaterials=new[]{app.Concrete,app.Fracture};
            flake.layer=2;
            var collider=ConvexHull(flake.transform,flakeMesh);collider.gameObject.layer=2;
            var body=flake.AddComponent<Rigidbody>();body.mass=Mathf.Max(.025f,removed.Volume*75);
            // The chip exits along the incoming free path, including at a multi-cell corner.
            app.ClearChip(collider);
            body.linearVelocity=(p.Group?p.Group.GetPointVelocity(rest):Vector3.zero)+p.T.TransformDirection(normal*.4f-direction*1.25f)+Vector3.up*.23f;
            body.angularVelocity=p.T.TransformDirection(u)*5;
            p.ChipVolume=removed.Volume;p.Chip=flake.transform;p.ChipStart=rest;
            return true;
        }
        bool Peel(Piece p,Vector3 local,Vector3 direction,int power)
        {
            var normal=p.Cell.Faces.Where(f=>Vector3.Dot(f.Normal,direction)<-.05f)
                .OrderBy(f=>Mathf.Abs(Vector3.Dot(local-f.Loop[0],f.Normal))).First().Normal;
            bool exterior=Mathf.Abs(local.z)>.5f*p.Size.z-.0015f&&Mathf.Sign(local.z)*direction.z<-.15f;
            if(exterior)normal=Vector3.forward*Mathf.Sign(local.z);
            if(!ChipContact(p,local,direction,power,normal,p.Id))return false;
            if(exterior&&!p.Group&&power<=3){
                // A single contact spans neighboring polygons at an edge. Subtract the
                // same cutter there, using the same world-space center and orientation.
                Vector3 at=p.Offset+local;
                foreach(var other in Pieces){
                    if(other==p||other.ChipVolume>0||other.Hits!=0||other.Group)continue;
                    Vector3 centre=at-other.Offset;
                    if(!other.Cell.Has(normal.z<0?PowerWall.Front:PowerWall.Back)||!other.Cell.Contains(centre,.12f))continue;
                    ChipContact(other,centre,direction,power,normal,p.Id);
                }
            }
            return true;
        }
    }
}
