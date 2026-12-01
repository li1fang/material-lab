using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        IEnumerator ExerciseFactoryTank()
        {
            HouseRequire(factoryPlaster&&(tankCoreOnly||factoryTank!=null),"Tank proof did not enter Testground 1");
            var origin=FactoryTankPosition;
            var shots=new List<object>();
            var frames=new List<string>();
            var core=fixtures.Where(w=>w.name.StartsWith("石膏 T-34/")).ToArray();
            HouseRequire(core.Length==2,"Both registered cores must be mounted");
            for(int i=0;i<20;i++)NextStep();
            ViewNext(origin+new Vector3(-7,3.2f,-6.7f),origin+new Vector3(0,1.6f,0));
            yield return new WaitForEndOfFrame();SaveHouseFrame("intact");frames.Add("intact");
            foreach(var (id,sign,height,z,level) in new[]{
                ("through-air",1,1.38f,2.62f,7),("underbody-gap",0,.40f,2.60f,7),
                ("brick-light",1,1.33f,.32f,1),("brick-heavy",1,1.33f,.32f,8),("brick-repeat",1,1.33f,.43f,8),
                ("concrete-light",-1,1.33f,.32f,1),("concrete-heavy",-1,1.33f,.32f,8),("concrete-repeat",-1,1.33f,.43f,8)}){
                var ray=new Ray(origin+new Vector3(sign*-4.85f,height,sign==0?4.9f:z),
                    sign==0?Vector3.back:Vector3.right*sign);
                // A short shot through the open space forward of the core runs parallel to the sides.
                if(sign==0)ray=new Ray(origin+new Vector3(0,height,2.35f),Vector3.forward);
                if(id=="brick-light"||id=="concrete-light")
                    ViewNext(origin+new Vector3(-sign*4.15f,1.65f,.77f),origin+new Vector3(-sign*1.55f,1.33f,.32f));
                if(id=="through-air")ViewNext(origin+new Vector3(-6,3.25f,5.8f),origin+new Vector3(0,1.43f,2.36f));
                int from=contacts.Count;
                int before=record.Count;
                int at=connectionStep;
                AimAction(ray,level,0);
                for(int i=0;i<45;i++)NextStep();
                var impacts=contacts.Skip(from).Where(c=>c.shot==before+1&&c.target!=null&&c.target.StartsWith("石膏 T-34/")).
                    Select(c=>new{c.piece,c.target,c.tick,c.shell,c.core,c.chipVolume,c.anchored,
                        point=new[]{c.point.x,c.point.y,c.point.z}}).ToArray();
                var panels=factoryTank?.PanelHits.Where(h=>h.ball==before+1).ToArray()??System.Array.Empty<PlasterVolume.PanelHit>();
                var state=core.Select(w=>new{id=w.name,loose=w.Wall.Free,bricks=w.Wall.TrialBrokenMortar().Length}).ToArray();
                shots.Add(new{id,level,at,from=new[]{ray.origin.x,ray.origin.y,ray.origin.z},
                    direction=new[]{ray.direction.x,ray.direction.y,ray.direction.z},impacts,panels,state});
                if(id=="brick-light"||id=="brick-repeat"||id=="concrete-heavy"||id=="through-air"){
                    yield return new WaitForEndOfFrame();SaveHouseFrame(id);frames.Add(id);
                }
            }
            NextReport(new{passed=true,tankCoreOnly,shots,frames,artwork=factoryTank?.ArtworkMeshes??0,
                textureSlots=factoryTank?.TextureSlots??0,panelCount=factoryTank?.Count??0,source=factoryTank?.Source,
                cuts=factoryTank?.Cuts});
            Application.Quit(0);
        }
    }
}
