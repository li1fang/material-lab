using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal readonly struct Course
        {
            internal readonly float Approach,Deck,Edge,Height;
            internal readonly bool LandingStrip;
            internal readonly float SolidWidth;
            internal Course(float approach,float deck,float edge,float height,bool strip,float solidWidth=0)
            {
                Approach=approach;Deck=deck;Edge=edge;Height=height;LandingStrip=strip;SolidWidth=solidWidth;
            }
        }

        void BuildCourse(Course course)
        {
            if(course.SolidWidth>0){BuildSolidIncline(course);return;}
            const float laneWidth=2.28f;
            float thickness=course.Height<.5f?.14f:.38f;
            Piece Block(string name,Vector3 centre,Vector3 size,Quaternion rotation,float capGrade=0)
            {
                var faces=PowerWall.Box(size);
                foreach(var face in faces){
                    if(capGrade!=0&&face.Normal.y>.999f)face.Normal=new Vector3(-capGrade,1,0).normalized;
                    face.Normal=rotation*face.Normal;
                    face.Loop=face.Loop.Select(point=>rotation*(point.y>0?point+Vector3.up*(capGrade*point.x):point)).ToArray();
                }
                var cell=new PowerWall.Cell{Id=0,Faces=faces.ToArray()};
                PowerWall.Measure(cell);
                var piece=AddParts(new[]{cell},size,centre)[0];
                piece.T.name=name;
                piece.Foot=cell.Points.Min(point=>point.y+centre.y)<=.006f?1.6f:0;
                return piece;
            }
            void Connect(Piece a,Piece b,Vector3 at)=>joints.Add(new Joint{A=a,B=b,At=at});
            Piece previous=null;
            void Section(Vector3 start,Vector3 end,bool ramp)
            {
                var slope=end-start;
                var rotation=Quaternion.FromToRotation(Vector3.right,slope.normalized);
                var mid=(start+end)*.5f;
                var normal=rotation*Vector3.up;
                var deck=Block(ramp?"混凝土坡道":"混凝土台板",mid-normal*(thickness*.5f),
                    new Vector3(slope.magnitude,thickness,laneWidth),rotation);
                if(previous!=null)Connect(previous,deck,start-normal*(thickness*.5f));
                previous=deck;
                float underside=mid.y-thickness/normal.y;
                if(underside<=.055f)return;
                // The support top shares the slab's inclined underside plane.
                float supportWidth=Mathf.Min(.54f,slope.magnitude*.58f);
                for(int side=-1;side<=1;side+=2){
                    var centre=new Vector3(mid.x,underside*.5f,.66f*side);
                    var support=Block("无筋混凝土支撑",centre,new Vector3(supportWidth,underside,.45f),
                        Quaternion.identity,slope.y/slope.x);
                    Connect(support,deck,new Vector3(mid.x,underside,.66f*side));
                }
            }
            var foot=new Vector3(course.Approach,-.025f,0);
            var top=new Vector3(course.Deck,course.Height,0);
            int count=Mathf.CeilToInt((course.Deck-course.Approach)/.95f);
            for(int i=0;i<count;i++)Section(Vector3.Lerp(foot,top,i/(float)count),Vector3.Lerp(foot,top,(i+1f)/count),true);
            var end=new Vector3(course.Edge,course.Height,0);
            for(int i=0;i<3;i++)Section(Vector3.Lerp(top,end,i/3f),Vector3.Lerp(top,end,(i+1f)/3f),false);
            if(course.LandingStrip)
                Block("无筋混凝土接地条",new Vector3(.03f,.04f,.58f),new Vector3(3.4f,.08f,.46f),Quaternion.identity);
            IndexLinks();
        }

        // The approach is the native concrete volume clipped to its walkable grade.
        // All neighbours, foundations, visible pieces and hulls belong to that one casting.
        void BuildSolidIncline(Course course)
        {
            float length=course.Edge-course.Approach;
            const float toe=.04f;
            var size=new Vector3(course.SolidWidth,course.Height+toe,length);
            var normal=new Vector3(0,1,-course.Height/length).normalized;
            var cells=new List<PowerWall.Cell>();
            var ids=new Dictionary<int,int>();
            foreach(var cell in InterlockedWall.MeteredCells(size,ConcreteCellPitch,1847)){
                var faces=PowerWall.Clip(cell.Faces.ToList(),normal,toe*.5f*normal.y,-7);
                if(faces.Count<4)continue;
                var clipped=new PowerWall.Cell{Id=cells.Count,Faces=faces.ToArray()};
                PowerWall.Measure(clipped);
                if(clipped.Volume<=0)continue;
                ids.Add(cell.Id,cells.Count);cells.Add(clipped);
            }
            foreach(var cell in cells)foreach(var face in cell.Faces)
                if(face.Other>=0)face.Other=ids[face.Other];
            var family=cells.ToArray();
            if(!PowerWall.PairFaces(family))throw new System.InvalidOperationException("Disconnected ramp fracture cells");
            var offset=new Vector3(0,(course.Height-toe)*.5f,(course.Approach+course.Edge)*.5f);
            var parts=AddParts(family,size,offset);
            AddConcreteJoints(parts,offset,null,0);IndexLinks();
        }

        internal int LiveRodCount => joints.Sum(j => j.Bars?.Count(b => b.Remaining > 0) ?? 0);
        internal float RodIntegrity => joints.Sum(j => j.Bars?.Sum(b => b.Remaining) ?? 0);
        internal int[] VolumeRodAxes { get; private set; }
        internal int[] VolumeRodPaths { get; private set; }

        void BuildSteel(SteelLayout layout)
        {
            var size = WallHalfSize;
            var x = new List<float> { -size.x };
            for (int half = 0; half < 2; half++)
                for (int i = 0; i < 9; i++) x.Add((half - 1 + (i + .63f) / 9) * size.x);
            x.Add(size.x);
            var y = Enumerable.Range(0, 8).Select(i => (i + .63f) / 8 * size.y)
                .Prepend(0).Append(size.y).ToArray();
            if(fence){
                x=Enumerable.Range(0,13).Select(i=>Mathf.Lerp(-size.x,size.x,i/12f)).ToList();
                y=new[]{0,.18f,.36f,.51f,.75f,.98f,1.2f,1.38f,1.54f,1.72f,1.88f};
            }
            if(layout!=null){
                x=layout.Columns.ToList();
                y=layout.Rows;
            }
            bool Upright(int i)=>fence||layout!=null||i>0&&i<x.Count-1;
            var nodes = new Piece[x.Count, y.Length];
            for (int i = 0; i < x.Count; i++)
            for (int j = 0; j < y.Length; j++)
            {
                var at = new Vector3(x[i], y[j], 0);
                var node = new GameObject("Rebar crossing").transform;
                node.SetParent(Root, false);
                node.localPosition = at;
                nodes[i,j] = new Piece { Id = Pieces.Count, Owner = this, Rest = at, T = node,
                    Foot = j == 0 && Upright(i) ? 1.6f : 0 };
                Pieces.Add(nodes[i,j]);
            }
            void Connect(Piece a, Piece b, Vector3 offset)
            {
                var endA = a.Rest + offset;
                var endB = b.Rest + offset;
                var mid = (endA + endB) * .5f;
                joints.Add(new Joint { A = a, B = b, Concrete = 0, At = mid,
                    Bars = new[] { new BarSpan { EndA = endA, EndB = endB, Seam = mid } } });
            }
            for (int i = 0; i < x.Count; i++)
            for (int j = 0; j < y.Length; j++)
            {
                if (j > 0 && j < y.Length - 1 && i + 1 < x.Count&&(!fence||y[j]==.51f||y[j]==1.54f))
                    Connect(nodes[i,j], nodes[i+1,j], Vector3.back * .008f);
                if (Upright(i) && j + 1 < y.Length)
                    Connect(nodes[i,j], nodes[i,j+1], Vector3.forward * .008f);
            }
            Pieces.RemoveAll(p => !joints.Any(j => j.A == p || j.B == p));
            IndexLinks();
            foreach (var face in joints) DrawBars(face);
        }

        void BuildVolume()
        {
            var size = Vector3.one * WallHalfSize.y;
            var layout = new InterlockedWall(size, 1847, volume:true);
            var offset = Vector3.up * size.y * .5f;
            var parts = AddParts(layout.Cells, size, offset);
            VolumeRodAxes = new int[3];
            var levels = new[] { -.23f, 0f, .23f };
            var crossingPaths = new HashSet<(int axis, float u, float v)>();
            foreach (var piece in parts)
            {
                (piece.Shell, piece.Core) = layout.Owners[piece.Cell.Id];
                foreach (var face in piece.Cell.Faces.Where(f => f.Other > piece.Cell.Id))
                {
                    var peer = parts[face.Other];
                    var bars = new List<BarSpan>();
                    for (int axis = 0; axis < 3; axis++)
                    {
                        var direction = Vector3.zero;
                        direction[axis] = 1;
                        float dot = Vector3.Dot(face.Normal, direction);
                        // Test the true crossing and its containment in both convex pieces.
                        if (Mathf.Abs(dot) < .00002f) continue;
                        foreach (float u in levels)
                        foreach (float v in levels)
                        {
                            var origin = Vector3.zero;
                            origin[(axis + 1) % 3] = u * size.x;
                            origin[(axis + 2) % 3] = v * size.x;
                            var hit = origin + direction * (Vector3.Dot(face.Normal, face.Loop[0] - origin) / dot);
                            if (!piece.Cell.Contains(hit) || !peer.Cell.Contains(hit)) continue;
                            var intoPeer = direction * Mathf.Sign(dot);
                            Vector3 End(PowerWall.Cell owner, Vector3 inward)
                            {
                                float distance = .122f;
                                while (distance > .012f && !owner.Contains(hit + inward * distance)) distance *= .72f;
                                return offset + hit + inward * distance;
                            }
                            bars.Add(new BarSpan { Seam = offset + hit, EndA = End(piece.Cell, -intoPeer),
                                EndB = End(peer.Cell, intoPeer) });
                            VolumeRodAxes[axis]++;
                            crossingPaths.Add((axis,u,v));
                        }
                    }
                    joints.Add(new Joint { A = piece, B = peer,
                        At = bars.Count == 0 ? face.Centre + offset : bars[0].Seam, Bars = bars.ToArray() });
                }
            }
            VolumeRodPaths=Enumerable.Range(0,3).Select(axis=>crossingPaths.Count(path=>path.axis==axis)).ToArray();
            IndexLinks();
        }
    }
}
