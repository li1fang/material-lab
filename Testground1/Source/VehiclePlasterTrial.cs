using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        IEnumerator ExerciseVehiclePlaster(string proof)
        {
            HouseRequire(ornamentStop>=0,"Vehicle trial requires the shared Testground scene");
            var parts=proof.Split('-');
            HouseRequire(parts.Length==4&&new[]{"open","pure","drag","bare","thin","solid"}.Contains(parts[2])&&new[]{"slow","fast"}.Contains(parts[3]),
                "Unknown vehicle plaster condition");
            string surface=parts[2],speed=parts[3];
            bool backed=surface is "bare" or "thin" or "solid";
            var origin=new Vector3(-.15f,0,15f);
            var core=backed?GalleryCore("车辆石膏对照/混凝土芯",origin,0,OrnamentCoreSize,false):null;
            if(core)core.Wall.Root.name=core.name;
            var coat=surface switch{
                "thin"=>PlasterVolume.BondedWall(coatRoot,core,origin,origin.z-OrnamentCoreSize.z*.5f,OrnamentCoreSize,.054f,lime,Paint("B39C7D"),false),
                "solid"=>PlasterVolume.SolidOrnament(coatRoot,origin,core,lime,Paint("B39C7D")),
                "pure" or "drag"=>PlasterVolume.PureSweepFixture(coatRoot,origin,lime,Paint("B39C7D")),
                _=>null};
            if(coat!=null){sculptures.Add(coat);coat.RegisterVehicleHulls(vehiclePlaster,vehiclePlasterMeshes);}
            vehicle.EnableMomentum();
            vehicle.Driving=true;
            float cap=speed=="slow"?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
            vehicle.DriveCap=cap;
            var start=origin-Vector3.forward*9.5f;
            walker.Capsule.gameObject.SetActive(false);
            vehicle.ResetAt(start,0);
            Physics.SyncTransforms();
            var approaching=vehicle.ProbeFixtureApproach(start,9.5f);
            bool TestCore(Collider collider)=>core&&core.Targets.ContainsKey(collider);
            HouseRequire(backed?approaching.collider&&TestCore(approaching.collider):!approaching.collider,"Unexpected blocking collider on the trial route");
            ViewNext(origin+new Vector3(3.0f,1.85f,-4.7f),origin+new Vector3(0,.77f,-1f));
            yield return new WaitForEndOfFrame();SaveHouseFrame("01-approach");
            int step=0,coreTick=0,exitTick=0;
            float closingSpeed=0,impulse=0,penetrationM=0,blockZ=0,blockX=0;
            Vector3 tails=default;
            var hits=new List<(int step,string cell,float speed,int cuts)>();
            var path=new List<object>();
            observeFinishVehicleContact=(cell,actualSpeed,cuts)=>hits.Add((step,cell.root.name,actualSpeed,cuts));
            var dispatch=vehicle.ImpactPatch;
            vehicle.ImpactPatch=(patch,urgency)=>{
                if(coreTick==0&&patch.Count>0&&patch.Any(hit=>TestCore(hit.Collider))){
                    coreTick=step;
                    closingSpeed=vehicle.ImpactClosingSpeed;
                    impulse=patch.Aggregate(Vector3.zero,(sum,hit)=>sum+hit.Impulse).magnitude;
                    blockZ=patch[0].Point.z;blockX=patch[0].Point.x;
                }
                dispatch(patch,urgency);
            };
            for(step=1;step<=430;step++){
                int priorHits=hits.Count;
                vehicle.Input(1,0,origin+Vector3.up*.42f,false,false);
                NextStep();
                if(core){
                    vehicle.FindBodyOverlap(vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,TestCore,0,out float depth);
                    penetrationM=Mathf.Max(penetrationM,depth);
                }
                tails=vehicle.WallTrialTails();
                if(exitTick==0&&Mathf.Min(tails.x,Mathf.Min(tails.y,tails.z))>origin.z+1.43f)exitTick=step;
                path.Add(new{step,z=vehicle.Position.z,y=vehicle.Position.y,speed=vehicle.RoadSpeed});
                if((priorHits==0&&hits.Count>0)||(hits.Count==0&&coreTick==step)){
                    yield return new WaitForEndOfFrame();SaveHouseFrame("02-first-contact");
                }
                if(backed?coreTick>0&&step-coreTick>=48:exitTick>0)break;
            }
            yield return new WaitForEndOfFrame();SaveHouseFrame("03-final");
            NextReport(new{passed=true,proof,surface,speed,build=materialSuiteBuild,vehicle=vehicle.Version,digest=vehicle.Digest,
                renderers=vehicle.Renderers,cap,coreTick,closingSpeed,impulse,penetrationM,blockZ,blockX,exitTick,
                tailZ=new[]{tails.x,tails.y,tails.z},plasterDrag,plasterLossApplied,
                coatCuts=coat?.Cuts.Count??0,coatLossM3=coat?.Cuts.Sum(c=>c.removedM3)??0,coreChipped=core?core.Wall.Pieces.Count(p=>p.ChipVolume>0):0,
                contacts=hits.Select(hit=>new{hit.step,hit.cell,hit.speed,hit.cuts}).ToArray(),path});
            Application.Quit(0);
        }

        sealed partial class PlasterVolume
        {
            public static PlasterVolume PureSweepFixture(Transform parent,Vector3 origin,Material skin,Material fracture,int rows=2)
            {
                var art=new PlasterVolume(parent,Array.Empty<ConcreteWallRuntime>());
                for(int depth=0;depth<rows;depth++)for(int side=0;side<2;side++){
                    var at=origin+new Vector3((side-.5f)*.62f,.40f,depth*.48f);
                    var node=new GameObject($"纯石膏/{depth}/{side}").transform;
                    node.SetParent(parent,false);node.position=at;
                    var solid=new PowerWall.Cell{Faces=PowerWall.Box(new Vector3(.60f,.50f,.10f)).ToArray()};
                    PowerWall.Measure(solid);
                    var cell=new Cell{root=node,rest=at,solids=new(){solid},skin=skin,cut=fracture,anchors=Array.Empty<Anchor>()};
                    art.cells.Add(cell);
                    art.RenderFlatPlaster(cell);
                }
                return art;
            }
        }
    }
}
