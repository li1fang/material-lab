#if S_MASONRY_OPENING
using System;
using System.Collections.Generic;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;

namespace MaterialDestruction.Campus
{
    internal sealed partial class StyledBrickSpan
    {
        // Reuse the material's render AND convex cooking path for a cut-to-length jamb brick.
        internal Transform[] Closure(float x0,float x1,float y0,float y1,int row,int col,Material paint)
        {
            var halves=new Transform[2];
            for(int side=0;side<2;side++){
                AddPiece(x0,y0,x1-x0,y1-y0,side,row,paint,CutIndex(seed,row,col));
                halves[side]=chips[chips.Count-1].node;
            }
            return halves;
        }
    }
}

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        // CAD course schedule. Surviving bricks retain their original seed, half IDs,
        // volume, contact shapes, damage receiver, and mortar to every surviving neighbour.
        internal int[] FormSoftMasonryOpening(float center, float clearWidth, int sillCourses)
        {
            if (!IsSoftMasonry || masonryUnits.Count != 52 || Free != 0 ||
                !(clearWidth > .60f && clearWidth <= 1.5f && Mathf.Abs(center)+clearWidth/2<1.46f) || sillCourses < 0 || sillCourses > 5)
                throw new InvalidOperationException("Opening needs a pristine, single S panel and two bearing jambs.");
            SoftMasonryMaterial.CheckSingleModule(app);
            var brickBonds=joints.Where(j=>j.MortarNormal==Vector3.zero)
                .ToDictionary(j=>j.A.Brick.Id);
            float lo=center-clearWidth/2,hi=center+clearWidth/2;
            var omitted=new List<int>();
            foreach(var row in masonryUnits.ToArray().GroupBy(u=>u.Row)){
                if(row.Key<sillCourses)continue;
                int col=-1;
                foreach(var u in row.OrderBy(unit=>unit.Rest.center.x)){
                    col++;
                    var b=u.Rest;
                    if(b.min.x>=hi || b.max.x<=lo)continue;
                    var paint=u.Left.T.GetComponent<MeshRenderer>().sharedMaterial;
                    int leftId=u.Left.Id,rightId=u.Right.Id;
                    foreach(var p in new[]{u.Left,u.Right}){
                        foreach(var c in p.BrickShapes)app.Targets.Remove(c);
                        Pieces.Remove(p);
                        p.T.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(p.T.gameObject);
                    }
                    float x0=b.min.x<lo?b.min.x:hi, x1=b.min.x<lo?lo:b.max.x;
                    if(x1<=x0+.01f){masonryUnits.Remove(u);omitted.Add(u.Id);continue;}
                    var halves=masonryGeometry.Single().Closure(x0,x1,b.min.y,b.max.y,u.Row,col,paint);
                    var bounds=BoundsInWall(halves[0]);bounds.Encapsulate(BoundsInWall(halves[1]));
                    u.Rest=bounds;
                    u.Left=AddBrickHalf(u,halves[0],Vector3.zero);u.Left.Id=leftId;
                    u.Right=AddBrickHalf(u,halves[1],Vector3.zero);u.Right.Id=rightId;
                }
            }
            Pieces.Sort((a,b)=>a.Id.CompareTo(b.Id));
            joints.Clear();
            foreach(var u in masonryUnits){
                var bond=brickBonds[u.Id];
                bond.A=u.Left;bond.B=u.Right;bond.At=u.Rest.center;
                joints.Add(bond);
            }
            JoinMasonryWall(true);
            incidentLinks.Clear();
            IndexLinks();
            Physics.SyncTransforms();
            if (!CheckInitialMasonrySupport() || !app.ReceivesMaterialSteps ||
                Pieces.Any(p => p.BrickShapes.Any(s => !s.enabled || !app.Targets.TryGetValue(s,out var owner) || owner!=p)) ||
                masonryUnits.GroupBy(u=>u.Row).Any(row=>!row.Any(u=>u.Rest.center.x<0)||!row.Any(u=>u.Rest.center.x>0)))
                throw new InvalidOperationException("Authored S opening has incomplete bearings or impact routing.");
            ValidateSoftMaterial();
            return omitted.ToArray();
        }
    }
}
#endif

