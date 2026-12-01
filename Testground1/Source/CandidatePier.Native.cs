using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MaterialBench;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class CandidatePier
    {
        PierVolume pierVolume;

        sealed class PierVolume
        {
            internal PierVolumeLayout Layout;
            internal float[] Concrete,Steel;
            internal Vector3 Centre,Impact,RestImpact;
            internal float Speed;
            internal int Hits,LastCell=-1;
            internal Collider Contact;
            internal bool Updating,SteelView,BreakHoops;
            internal int LastHoopCut=-1;
            internal readonly List<PierCluster> Clusters=new();
            internal readonly Dictionary<Collider,int> Cells=new();
            internal PierCluster[] Owners;
            internal Mesh[] Hulls;
            internal readonly List<ConfigurableJoint> Joints=new();
            internal readonly List<(int index,Transform rod)> Bridges=new();
            internal readonly List<PierCagePiece> Cage=new();
            internal bool Owns(Collider hull,Collider whole)=>hull&&(hull==whole||Cells.ContainsKey(hull));
        }

        sealed class PierCluster
        {
            internal int[] Cells;
            internal Vector3 Rest;
            internal Transform Root;
            internal Rigidbody Body;
            internal MeshRenderer Surface;
        }

        sealed class PierCagePiece
        {
            internal int Cell,Path;
            internal Vector3 From,To,VisibleFrom,VisibleTo;
            internal Transform Rod;
        }

        void MakeSpatialPier(PierBench bench,bool breakHoops)
        {
            var layout=new PierVolumeLayout(bench.Width,bench.Height,bench.SizeIndex==3,fractureSeed);
            var p=new PierVolume{Layout=layout,Centre=bench.Base+Vector3.up*bench.Height*.5f,
                Concrete=new float[layout.Seams.Length],Steel=new float[layout.Steel.Length],Owners=new PierCluster[layout.Cells.Length],
                Hulls=new Mesh[layout.Cells.Length],BreakHoops=breakHoops};
            pierVolume=p;
            bench.Whole.gameObject.SetActive(false);
            var ids=layout.Cells.Select(c=>c.Id).ToHashSet();
            Mesh intact=PowerWall.MeshFor(layout.Cells,layout.Size,ids,Vector3.zero,false);
            ownedMeshes.Add(intact);
            var full=Geometry("Intact power partition",site,intact,concrete,p.Centre);
            full.GetComponent<MeshRenderer>().sharedMaterials=new[]{concrete,concreteCut};
            var hull=full.AddComponent<MeshCollider>();hull.sharedMesh=intact;hull.contactOffset=.0015f;
            bench.Whole=hull;bench.Guide.gameObject.SetActive(false);
            note="可以敲任何可见的柱面。裂块、钢筋和楼板保留受击后的状态。";
        }

        Vector3 PierWorld(PierVolume p,int cell,Vector3 point)
        {
            var group=p.Owners[cell];
            return group==null?p.Centre+point:group.Root.TransformPoint(point-group.Rest);
        }

        IEnumerator SpatialPierImpact(PierVolume p,Collider hit,Vector3 actual,Vector3 direction,float speed)
        {
            p.Updating=true;
            yield return null;
            if(p!=pierVolume)yield break;
            int cell=hit==pierBench.Whole?p.Layout.Pick(actual-p.Centre):p.Cells[hit];
            var group=p.Owners[cell];
            Vector3 at=group==null?actual-p.Centre:group.Root.InverseTransformPoint(actual)+group.Rest;
            p.Hits++;p.LastCell=cell;p.Impact=actual;p.RestImpact=at;p.Speed=speed;
            bool priorAnchored=group==null||!group.Body;
            float energy=Mathf.Clamp(speed/4.69f,.46f,1.30f);
            float width=p.Layout.Size.x;
            var linked=new HashSet<PierCluster>();
            if(group!=null)
            for(int i=0;i<p.Layout.Steel.Length;i++)
            {
                var s=p.Layout.Steel[i];
                if(p.Steel[i]>=1)continue;
                if(p.Owners[s.A]==group)linked.Add(p.Owners[s.B]);
                if(p.Owners[s.B]==group)linked.Add(p.Owners[s.A]);
            }
            float Spread(Vector3 target,float radial,float vertical)
            {
                Vector3 d=target-at;
                float n=(d.x*d.x+d.z*d.z)/(width*width*radial*radial)+d.y*d.y/(vertical*vertical);
                return n>3.60f?0:Mathf.Exp(-1.45f*n);
            }
            bool splitChanged=false;
            for(int i=0;i<p.Layout.Seams.Length;i++)
            {
                var edge=p.Layout.Seams[i];
                var body=p.Owners[edge.A];
                if(p.Concrete[i]>=edge.Strength||body!=p.Owners[edge.B]||body!=group&&!linked.Contains(body))continue;
                float contactBonus=edge.A==cell||edge.B==cell?1.25f:1;
                // The contact patch is narrow vertically but its compression wave
                // reaches across the column, even after the first cover chips go.
                p.Concrete[i]+=contactBonus*energy*(body==group?.59f:.43f)*Spread(edge.At,1.48f,.245f);
                splitChanged|=p.Concrete[i]>=edge.Strength;
            }
            bool steelChanged=false;
            int nextHoop=-1;
            float bestHoop=0;
            for(int i=0;i<p.Layout.Steel.Length;i++)
            {
                var s=p.Layout.Steel[i];
                if(p.Steel[i]>=1||p.Owners[s.A]!=group&&p.Owners[s.B]!=group)continue;
                bool exposed=ConcreteOpen(p,s.A,s.B);
                if(s.Hoop)
                {
                    if(!p.BreakHoops||!exposed)continue;
                    // The real contact must reach this exposed part of the hoop.
                    // Retain damage at other crossings without cutting an entire loop.
                    float load=energy*1.34f*Spread(s.At,.59f,.144f);
                    if(load<.10f)continue;
                    float total=p.Steel[i]+load;
                    p.Steel[i]=Mathf.Min(total,.999f);
                    if(total>=1&&load>bestHoop){nextHoop=i;bestHoop=load;}
                    continue;
                }
                float exposure=exposed?1f:.48f;
                p.Steel[i]+=energy*.58f*exposure*Spread(s.At,.51f,.235f);
                steelChanged|=p.Steel[i]>=1;
            }
            p.LastHoopCut=nextHoop;
            if(nextHoop>=0){p.Steel[nextHoop]=1;steelChanged=true;}
            PierCluster[] movingBefore=splitChanged?p.Clusters.Where(c=>c.Body).ToArray():Array.Empty<PierCluster>();
            if(splitChanged)UpdatePierClusters(p);
            if(splitChanged||steelChanged)UpdatePierJoints(p);
            if(priorAnchored&&p.Owners[cell]?.Body is Rigidbody freed)
                freed.AddForceAtPosition(direction*Mathf.Min(.29f,ball.mass*speed*.09f),actual,ForceMode.Impulse);
            if(splitChanged&&priorAnchored)
            foreach(var part in p.Clusters)
            {
                if(!part.Body||movingBefore.Contains(part)||part==p.Owners[cell]||!part.Cells.Any(i=>p.Layout.Cells[i].Has(-6)))continue;
                int near=part.Cells.OrderBy(i=>(p.Layout.Cells[i].Centre-at).sqrMagnitude).First();
                Vector3 rest=p.Layout.Cells[near].Centre;
                if(Mathf.Abs(rest.y-at.y)<.30f)
                    part.Body.AddForceAtPosition(direction*Mathf.Min(.34f,ball.mass*speed*.11f),PierWorld(p,near,rest),ForceMode.Impulse);
            }
            EmitPierDust(actual,-direction,p.Hits);
            pierBench.Slab.WakeUp();
            note=$"命中碎块 {cell}。已裂缝 {CrackedPierSeams(p)}。"+
                (nextHoop>=0?$" 本击切开箍筋接点 #{nextHoop}。":"");
            p.Updating=false;
        }

        bool ConcreteOpen(PierVolume p,int a,int b)
        {
            for(int i=0;i<p.Layout.Seams.Length;i++)
            {
                var s=p.Layout.Seams[i];
                if(s.A==a&&s.B==b)return p.Concrete[i]>=s.Strength;
            }
            return false;
        }

        static int CrackedPierSeams(PierVolume p)=>Enumerable.Range(0,p.Concrete.Length).Count(i=>p.Concrete[i]>=p.Layout.Seams[i].Strength);
        static IEnumerable<int> PierCuts(PierVolume p,bool hoop)=>Enumerable.Range(0,p.Steel.Length)
            .Where(i=>p.Layout.Steel[i].Hoop==hoop&&p.Steel[i]>=1);

        void UpdatePierClusters(PierVolume p)
        {
            int[] parent=Enumerable.Range(0,p.Owners.Length).ToArray();
            int Find(int id)
            {
                while(parent[id]!=id){parent[id]=parent[parent[id]];id=parent[id];}
                return id;
            }
            for(int i=0;i<p.Concrete.Length;i++)
            {
                var e=p.Layout.Seams[i];
                if(p.Concrete[i]<e.Strength)parent[Find(e.A)]=Find(e.B);
            }
            var parts=Enumerable.Range(0,parent.Length).GroupBy(Find).Select(ids=>ids.ToArray()).ToArray();
            if(parts.Length==1&&p.Clusters.Count==0)return;
            var old=p.Clusters.ToArray();
            var next=new List<PierCluster>();
            pierBench.Whole.gameObject.SetActive(false);
            foreach(int[] ids in parts)
            {
                var source=p.Owners[ids[0]];
                var group=source!=null&&ids.SequenceEqual(source.Cells)?source:MakePierCluster(p,ids,source);
                next.Add(group);
                foreach(int id in ids)p.Owners[id]=group;
            }
            foreach(var group in old.Except(next))
            {
                foreach(var hull in group.Root.GetComponentsInChildren<MeshCollider>())p.Cells.Remove(hull);
                group.Root.gameObject.SetActive(false);Destroy(group.Root.gameObject);
            }
            p.Clusters.Clear();p.Clusters.AddRange(next);
            Physics.SyncTransforms();
        }

        PierCluster MakePierCluster(PierVolume p,int[] ids,PierCluster source)
        {
            var cells=p.Layout.Cells;
            float volume=ids.Sum(i=>cells[i].Volume);
            Vector3 rest=ids.Aggregate(Vector3.zero,(v,i)=>v+cells[i].Centre*cells[i].Volume)/volume;
            var go=new GameObject("Connected concrete cluster "+ids[0]);
            go.transform.SetParent(site,false);
            if(source==null)go.transform.position=p.Centre+rest;
            else go.transform.SetPositionAndRotation(source.Root.TransformPoint(rest-source.Rest),source.Root.rotation);
            var mesh=PowerWall.MeshFor(cells,p.Layout.Size,ids.ToHashSet(),rest,true);
            ownedMeshes.Add(mesh);
            var renderer=Geometry("Complementary fracture faces",go.transform,mesh,concrete,Vector3.zero).GetComponent<MeshRenderer>();
            renderer.sharedMaterials=new[]{concrete,concreteCut};renderer.enabled=!p.SteelView;
            bool anchored=ids.Any(i=>cells[i].Has(PierVolumeLayout.Foundation))&&(source==null||!source.Body);
            var group=new PierCluster{Cells=ids,Rest=rest,Root=go.transform,Surface=renderer};
            if(!anchored)
            {
                group.Body=go.AddComponent<Rigidbody>();group.Body.mass=Mathf.Max(.035f,volume*2.7f);
                group.Body.interpolation=RigidbodyInterpolation.Interpolate;group.Body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
                group.Body.solverIterations=19;group.Body.solverVelocityIterations=7;group.Body.angularDamping=.5f;
                if(source?.Body)
                {
                    group.Body.linearVelocity=source.Body.GetPointVelocity(go.transform.position);
                    group.Body.angularVelocity=source.Body.angularVelocity;
                }
            }
            foreach(int id in ids)
            {
                var hullObject=new GameObject("Concrete cell "+id);hullObject.transform.SetParent(go.transform,false);
                Vector3 centre=cells[id].Centre;
                hullObject.transform.localPosition=centre-rest;
                hullObject.transform.localScale=Vector3.one*.987f;
                if(!p.Hulls[id])
                {
                    p.Hulls[id]=PowerWall.MeshFor(cells,p.Layout.Size,new HashSet<int>{id},centre,false);
                    ownedMeshes.Add(p.Hulls[id]);
                }
                var hull=hullObject.AddComponent<MeshCollider>();hull.convex=true;hull.sharedMesh=p.Hulls[id];hull.contactOffset=.0008f;
                p.Cells.Add(hull,id);
            }
            return group;
        }

        void UpdatePierJoints(PierVolume p)
        {
            foreach(var joint in p.Joints)if(joint)
            {
                joint.xMotion=joint.yMotion=joint.zMotion=ConfigurableJointMotion.Free;
                Destroy(joint);
            }
            p.Joints.Clear();
            foreach(var (_,rod) in p.Bridges)if(rod){rod.gameObject.SetActive(false);Destroy(rod.gameObject);}
            p.Bridges.Clear();
            if(p.Clusters.Count==0)return;
            if(p.Cage.Count==0)MakePierCage(p);
            TrimCutPierEnds(p);
            for(int i=0;i<p.Layout.Steel.Length;i++)
            {
                var s=p.Layout.Steel[i];
                var left=p.Owners[s.A];var right=p.Owners[s.B];
                if(left==right||p.Steel[i]>=1)continue;
                var body=left.Body?left:right;
                var other=body==left?right:left;
                if(body.Body)
                {
                    var joint=body.Root.gameObject.AddComponent<ConfigurableJoint>();
                    joint.connectedBody=other.Body;joint.autoConfigureConnectedAnchor=false;
                    joint.anchor=s.At-body.Rest;
                    joint.connectedAnchor=other.Body?s.At-other.Rest:PierWorld(p,body==left?s.B:s.A,s.At);
                    joint.xMotion=joint.yMotion=joint.zMotion=ConfigurableJointMotion.Limited;
                    joint.angularXMotion=joint.angularYMotion=joint.angularZMotion=ConfigurableJointMotion.Free;
                    joint.linearLimit=new SoftJointLimit{limit=s.Hoop?.042f:.059f};
                    joint.linearLimitSpring=new SoftJointLimitSpring{spring=s.Hoop?235f:Mathf.Lerp(260f,100f,p.Steel[i]),damper=12f};
                    joint.enableCollision=true;joint.enablePreprocessing=false;
                    p.Joints.Add(joint);
                }
                p.Bridges.Add((i,PierWire(s.Hoop?"Unbroken hoop bridge":"Surviving vertical steel")));
            }
        }

        void MakePierCage(PierVolume p)
        {
            for(int i=0;i<p.Layout.SteelPaths.Length;i++)
            {
                var path=p.Layout.SteelPaths[i];
                for(int j=0;j<path.Length-1;j++)
                {
                    Vector3 start=path[j],delta=path[j+1]-start;
                    foreach(var cell in p.Layout.Cells)
                    {
                        float enter=0,exit=1;
                        foreach(var face in cell.Faces)
                        {
                            float a=Vector3.Dot(face.Normal,start-face.Loop[0]),d=Vector3.Dot(face.Normal,delta);
                            if(Mathf.Abs(d)<.00001f){if(a>.00008f){enter=2;break;}continue;}
                            if(d<0)enter=Mathf.Max(enter,-a/d);else exit=Mathf.Min(exit,-a/d);
                        }
                        if(exit-enter>.00035f)
                            p.Cage.Add(new PierCagePiece{Cell=cell.Id,Path=i,From=start+enter*delta,To=start+exit*delta,
                                Rod=PierWire(i<4?"Vertical bar":"Closed hoop")});
                    }
                }
            }
        }

        void TrimCutPierEnds(PierVolume p)
        {
            var severed=p.Layout.Steel.Where((_,i)=>p.Steel[i]>=1).ToArray();
            foreach(var part in p.Cage)
            {
                part.VisibleFrom=part.From;part.VisibleTo=part.To;
                float depth=Mathf.Min(.024f,Vector3.Distance(part.From,part.To)*.32f);
                foreach(var cut in severed)
                {
                    if(cut.Path!=part.Path||cut.A!=part.Cell&&cut.B!=part.Cell)continue;
                    if((cut.At-part.From).sqrMagnitude<.000004f)part.VisibleFrom=Vector3.MoveTowards(part.From,part.To,depth);
                    if((cut.At-part.To).sqrMagnitude<.000004f)part.VisibleTo=Vector3.MoveTowards(part.To,part.From,depth);
                }
            }
        }

        void DrawSpatialSteel()
        {
            var p=pierVolume;
            foreach(var part in p.Cage)
                BenchGeometry.Line(part.Rod,PierWorld(p,part.Cell,part.VisibleFrom),PierWorld(p,part.Cell,part.VisibleTo),part.Path>=4?.014f:.021f);
            foreach(var (index,rod) in p.Bridges)
            {
                var s=p.Layout.Steel[index];
                var a=PierWorld(p,s.A,s.At);var b=PierWorld(p,s.B,s.At);
                rod.gameObject.SetActive((b-a).sqrMagnitude>.000012f);
                if(rod.gameObject.activeSelf)BenchGeometry.Line(rod,a,b,s.Hoop?.014f:.021f);
            }
        }

        void EmitPierDust(Vector3 at,Vector3 outward,int hit)
        {
            for(int i=0;i<4;i++)
            {
                float r=NaturalWallLayout.StableNoise(fractureSeed,hit*13+i),s=.02f+r*.03f;
                var go=Shape("Surface spall",at+outward*.047f+Vector3.up*(i*.025f-.04f),new Vector3(s,s*.67f,s*.79f),concreteCut);
                StartCoroutine(Flight());
                IEnumerator Flight()
                {
                    Vector3 start=go.transform.position;
                    Vector3 velocity=outward*(.43f+r*.35f)+new Vector3((r-.5f)*.57f,.64f,0);
                    float t=0;
                    while(go&&t<.50f){go.transform.position=start+velocity*t+Vector3.down*2.3f*t*t;t+=Time.deltaTime;yield return null;}
                    if(go)Destroy(go);
                }
            }
        }

        void ShowSpatialCage(PierVolume p,bool show)
        {
            p.SteelView=show;
            foreach(var group in p.Clusters)group.Surface.enabled=!show;
        }

    }
}