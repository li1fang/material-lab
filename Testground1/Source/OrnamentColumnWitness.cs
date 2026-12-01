using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        IEnumerator WitnessOrnamentColumn(string proof)
        {
            bool coated=proof=="ornament-column-coated";
            bool control=proof=="ornament-column-control";
            var origin=new Vector3(9f,0,11f);
            var column=MountOrnamentCore("装饰柱承压对照/混凝土芯",origin);
            column.Wall.Root.name=column.name;
            var shell=coated?PlasterVolume.SolidOrnament(coatRoot,origin,column,lime,Paint("B39C7D")):null;
            if(shell!=null)sculptures.Add(shell);
            var farCorner=MountOrnamentCore("装饰柱另一角/裸混凝土",origin+Vector3.right*2.5f);
            farCorner.Wall.Root.name=farCorner.name;
            var panel=GalleryCore("装饰柱承压对照/试板",origin+Vector3.up*(OrnamentCoreSize.y+.007f),0,new Vector3(2.95f,.42f,1.58f),false);
            var body=panel.Wall.ReleaseWholeConcretePanel();
            body.constraints=RigidbodyConstraints.FreezePositionX|RigidbodyConstraints.FreezePositionZ|
                RigidbodyConstraints.FreezeRotationX|RigidbodyConstraints.FreezeRotationY|RigidbodyConstraints.FreezeRotationZ;
            body.sleepThreshold=0;
            var pressure=column.Wall.Compression;
            pressure.SuppressFailure=control;
            var trace=new List<object>();
            int lastImpact=-1,firstFailure=-1;
            float maxLoad=0,minResidual=pressure.FullArea,maxRatio=0;
            void Advance(int count){
                for(int i=0;i<count;i++){
                    NextStep();
                    if(pressure.Load>40&&pressure.Area>0){
                        maxLoad=Mathf.Max(maxLoad,pressure.Load);
                        minResidual=Mathf.Min(minResidual,pressure.Area);
                        maxRatio=Mathf.Max(maxRatio,pressure.Ratio);
                    }
                    if(pressure.Failures>0&&firstFailure<0)firstFailure=connectionStep;
                    trace.Add(new{step=connectionStep,load=pressure.Load,area=pressure.Area,failures=pressure.Failures,
                        y=body.position.y,free=column.Wall.Free});
                }
            }
            Ray At(ConcreteWallRuntime cast,float x,float y)=>new(cast.transform.position+new Vector3(x,y,-.85f),Vector3.forward);
            int Shot(ConcreteWallRuntime cast,float x,float y,int level,int wait){
                int before=contacts.Count;
                AimAction(At(cast,x,y),level,0);
                Advance(wait);
                var hit=contacts.Skip(before).FirstOrDefault(c=>c.target==cast.name);
                if(hit!=null&&cast==column)lastImpact=connectionStep;
                return hit?.piece??-1;
            }
            ViewNext(origin+new Vector3(1.12f,1.65f,-3.55f),origin+Vector3.up*.78f);
            Advance(80);
            float initialY=body.position.y,startLoad=pressure.Load;
            yield return new WaitForEndOfFrame();SaveHouseFrame("01-supported");
            int left=Shot(farCorner,-.235f,.78f,1,16);
            int right=Shot(column,.235f,.78f,1,18);
            float chipLeft=farCorner.Wall.Pieces.Where(p=>p.Id==left).Sum(p=>p.ChipVolume);
            float chipRight=column.Wall.Pieces.Where(p=>p.Id==right).Sum(p=>p.ChipVolume);
            int firstShot=contacts.LastOrDefault(c=>c.target==column.name)?.shot??0;
            bool hitThroughShell=shell?.Cuts.Any(c=>c.shot==firstShot)??false;
            var rightPart=column.Wall.Pieces.FirstOrDefault(p=>p.Id==right);
            float rightChipSpan=rightPart?.Cell.Points.Max(p=>p.x)-rightPart?.Cell.Points.Min(p=>p.x)??0;
            int firstFree=column.Wall.Free;
            foreach(var (x,y) in new[]{(.225f,.26f),(.23f,.44f),(.22f,.28f),(.18f,.40f),(.19f,.24f),(.16f,.33f)})
                Shot(column,x,y,8,4);
            int stop=connectionStep;
            yield return new WaitForEndOfFrame();SaveHouseFrame("02-stop-input");
            Advance(155);
            yield return new WaitForEndOfFrame();SaveHouseFrame("03-settled");
            NextReport(new{passed=true,proof,build=materialSuiteBuild,coated,control,cells=column.Wall.Pieces.Count,
                left,right,chipLeft,chipRight,rightChipSpan,firstFree,hitThroughShell,startLoad,maxLoad,minResidual,fullArea=pressure.FullArea,maxRatio,
                lastImpact,stop,firstFailure,failures=pressure.Failures,drop=initialY-body.position.y,trace});
            Application.Quit(0);
        }
    }
}
