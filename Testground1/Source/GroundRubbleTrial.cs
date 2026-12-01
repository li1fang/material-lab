using System;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class RubbleTrial
        {
            internal readonly Specimen Wall;
            internal readonly Specimen.MasonryUnit Unit;
            internal readonly Vector3 Origin;
            internal Transform Frame;
            internal Rigidbody Plate;
            internal Collider PlateHull;
            internal int Detached=-1, Rested=-1, Dropped=-1, StableTicks, LastScan;
            internal bool Clear;
            internal Specimen.Piece Support;
            internal RubbleTrial(Specimen wall,Specimen.MasonryUnit unit)
            {
                Wall=wall;Unit=unit;Origin=wall.Root.TransformPoint(unit.Rest.center);
            }
        }

        RubbleTrial rubble;
        Material rubblePlatePaint,rubbleGuidePaint;
        static Rect RubblePanel=>new(16,125,380,83);
        static readonly Vector3 PlateSize=new(.53f,.075f,.38f);
        readonly RaycastHit[] rubbleHits=new RaycastHit[24];

        Specimen SoftWall()=>collection.Entries.Single(entry=>entry.Id=="S").Structure.Wall;

        void BeginRubble()
        {
            var soft=SoftWall();
            rubble=new RubbleTrial(soft,RubbleEdge(soft));
            MountRubblePlate(rubble);
            rubble.Frame.gameObject.SetActive(false);
        }

        static Specimen.MasonryUnit RubbleEdge(Specimen wall)=>wall.Pieces.Select(p=>p.Brick).Distinct()
            .Where(b=>b.Row==1).OrderByDescending(b=>b.Rest.max.x).First();

        void UpdateRubble()
        {
            var test=rubble;
            if(test==null||tick-test.LastScan<4)return;
            test.LastScan=tick;
            if(test.Dropped>=0){
                var previous=test.Support;
                test.Support=ReadRubbleSupport(out _);
                if(previous!=null&&test.Support==null&&test.Plate.IsSleeping())test.Plate.WakeUp();
                return;
            }
            var left=test.Unit.Left;
            var right=test.Unit.Right;
            if(!left.Group||left.Group!=right.Group)return;
            if(test.Detached<0)test.Detached=tick;
            var bounds=left.Hull.bounds;
            bounds.Encapsulate(right.Hull.bounds);
            bool singleBrick=test.Wall.Pieces.Count(p=>p.Group==left.Group)==2;
            bool still=left.Group.linearVelocity.sqrMagnitude<.008f&&left.Group.angularVelocity.sqrMagnitude<.09f&&
                bounds.min.y<.055f&&bounds.max.y>.075f;
            test.StableTicks=singleBrick&&still?test.StableTicks+1:0;
            if(test.StableTicks<5){test.Clear=false;return;}
            Vector3 at=bounds.center;
            float top=bounds.max.y;
            var envelope=new Vector3(PlateSize.x*.5f,.43f,PlateSize.z*.5f);
            if(Physics.CheckBox(new Vector3(at.x,top+.445f,at.z),envelope,Quaternion.identity,~(1<<2),QueryTriggerInteraction.Ignore)){
                // Ignore the existing held board and its own clearance envelope.
                if(Physics.OverlapBox(new Vector3(at.x,top+.445f,at.z),envelope,Quaternion.identity,~(1<<2),QueryTriggerInteraction.Ignore)
                    .Any(hit=>hit!=test.PlateHull)){test.Clear=false;return;}
            }
            if(test.Rested<0)test.Rested=tick;
            test.Frame.position=new Vector3(at.x,top+.55f,at.z);
            if(!test.Frame.gameObject.activeSelf)test.Frame.gameObject.SetActive(true);
            test.Clear=true;
        }

        void MountRubblePlate(RubbleTrial test)
        {
            if(!rubblePlatePaint)rubblePlatePaint=Paint("E1AA57");
            if(!rubbleGuidePaint)rubbleGuidePaint=Paint("607C79");
            var rail=new GameObject("S · 试板架").transform;
            rail.SetParent(field,false);test.Frame=rail;
            // The marked guide rails explain the plate's vertical travel constraint.
            foreach(float side in new[]{-1f,1f}){
                float x=side*(PlateSize.x*.5f+.10f);
                Shape(PrimitiveType.Cube,new Vector3(x,-.32f,.23f),new Vector3(.045f,1.13f,.045f),rubbleGuidePaint,false,rail);
                Shape(PrimitiveType.Cube,new Vector3(x,-.85f,.23f),new Vector3(.15f,.045f,.18f),rubbleGuidePaint,false,rail);
            }
            var plate=Shape(PrimitiveType.Cube,Vector3.zero,PlateSize,rubblePlatePaint,true,rail);
            plate.name="S-P01";
            test.PlateHull=plate.GetComponent<Collider>();
            test.Plate=test.PlateHull.gameObject.AddComponent<Rigidbody>();
            test.Plate.isKinematic=true;
            test.Plate.mass=.32f;
            test.Plate.constraints=RigidbodyConstraints.FreezeRotation|RigidbodyConstraints.FreezePositionX|RigidbodyConstraints.FreezePositionZ;
            test.Plate.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
        }

        void DropRubblePlate()
        {
            if(rubble==null||!rubble.Clear||rubble.Dropped>=0)return;
            rubble.Plate.transform.SetParent(field,true);
            rubble.Plate.isKinematic=false;
            rubble.Plate.WakeUp();
            rubble.Dropped=tick;
        }

        void PushRubblePiece(Specimen.Piece piece,bool whole)
        {
            if(piece==null||!piece.Group)return;
            var impulse=whole?new Vector3(.24f,0,4.85f):Vector3.forward*4.65f;
            RoutePush(new GroundPushContact(piece.Hull,piece.Group.worldCenterOfMass,impulse));
        }

        Specimen.Piece ReadRubbleSupport(out Vector3 contact)
        {
            contact=Vector3.zero;
            if(rubble==null||rubble.Dropped<0||!rubble.Plate||Mathf.Abs(rubble.Plate.linearVelocity.y)>.15f)return null;
            var origin=rubble.Plate.position-Vector3.up*(PlateSize.y*.5f-.022f);
            var half=new Vector3(PlateSize.x*.5f-.002f,.004f,PlateSize.z*.5f-.002f);
            int size=Physics.BoxCastNonAlloc(origin,half,Vector3.down,rubbleHits,Quaternion.identity,.031f,
                ~(1<<2),QueryTriggerInteraction.Ignore);
            float best=float.PositiveInfinity;
            Specimen.Piece result=null;
            for(int i=0;i<size;i++){
                var hit=rubbleHits[i];
                if(hit.distance<.0001f||hit.distance>=best||hit.normal.y<.28f||
                    !TryPiece(hit.collider,out var candidate)||candidate.Brick!=rubble.Unit)continue;
                best=hit.distance;result=candidate;contact=hit.point;
            }
            return result;
        }

        bool RubbleControlsVisible()=>rubble!=null||(!vehicle.Driving&&
            (walker.Foot-new Vector3(7.5f,0,8.8f)).sqrMagnitude<15f);

        void DrawRubbleControls()
        {
            if(!RubbleControlsVisible())return;
            GUI.Box(RubblePanel,"");
            if(rubble==null){
                if(GUI.Button(new Rect(24,132,155,29),"S 墙 · 承托试位"))BeginRubble();
                GUI.Label(new Rect(24,169,356,24),"用墙上掉下来的砖托住试板");
                return;
            }
            var test=rubble;
            if(test.Dropped<0){
                GUI.enabled=test.Clear;
                if(GUI.Button(new Rect(24,132,132,29),"放下试板"))DropRubblePlate();
                GUI.enabled=true;
                if(test.Detached>=0&&!test.Clear&&test.Unit.Left.Group==test.Unit.Right.Group&&
                    GUI.Button(new Rect(168,132,130,29),"顶出试砖"))PushRubblePiece(test.Unit.Right,true);
                GUI.Label(new Rect(24,170,364,25),test.Clear?"砖已落稳。放下板后从侧面敲砖。":
                    test.Detached>=0?"整砖已脱离。从墙前 Shift 顶出，等它落稳。":"瞄准 S 右端标记砖，用 2 档球连敲。");
                if(!test.Clear&&Event.current.type==EventType.Repaint){
                    var position=test.Detached<0?test.Origin:test.Unit.Right.Hull.bounds.center;
                    var mark=eye.WorldToScreenPoint(position);
                    if(mark.z>eye.nearClipPlane)
                        GUI.Box(new Rect(mark.x-25,Screen.height-mark.y-23,50,22),"试砖");
                }
            }else{
                var support=test.Support;
                bool split=test.Unit.Left.Group!=test.Unit.Right.Group;
                if(split&&support!=null&&GUI.Button(new Rect(253,132,132,29),"侧推半砖"))
                    PushRubblePiece(support,false);
                string state=support!=null?(split?"半砖托板 · Shift 侧推余下半砖":"整砖托板 · 从侧面用 8 档敲开砖身"):
                    test.Plate.position.y<.12f?"试板已落到底面 · R 复位":"试板正在下落";
                GUI.Label(new Rect(24,140,split&&support!=null?228:354,23),state);
                GUI.Label(new Rect(24,170,352,23),"原板 S-P01");
            }
        }
    }
}
