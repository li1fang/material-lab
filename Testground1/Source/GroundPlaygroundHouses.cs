using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialDestruction.Campus;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class HousePlacement { public string id; public float x,z,yaw; }
        [Serializable] sealed class VillagePlan { public string schema,site,template; public HousePlacement[] houses; }
        sealed class InstalledHouse
        {
            internal HousePlacement plan;
            internal Transform root;
            internal Dictionary<string,ConcreteWallRuntime> members;
            internal ConcreteWallRuntime[] walls;
            internal ConcreteSplice[] rods;
            internal Specimen.Piece[] decks;
            internal BoxCollider[] boxes;
            internal int[] bonds;
            internal ConcreteWallRuntime Front=>walls.Single(w=>w.name=="front-s");
        }
        readonly List<InstalledHouse> village=new();
        string villageRecipe, villageOutput, villageProblem;
        readonly List<object> villageInstall=new();
        static string GetHouseArg(string[] args,string key) {
            int at=Array.IndexOf(args,key);
            return at>=0 && at+1<args.Length ?args[at+1]:null;
        }
        static void HouseRequire(bool valid,string reason){if(!valid)throw new InvalidDataException(reason);}
        void StartVillage(string[] args){
            villageOutput=GetHouseArg(args,"--house-output");
            try{
                var json=JObject.Parse(File.ReadAllText(villageRecipe),new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                void Keys(JObject o,params string[] expected){
                    HouseRequire(o!=null && o.Properties().Select(p=>p.Name).ToHashSet().SetEquals(expected),"Unexpected or missing house recipe fields");
                }
                Keys(json,"schema","site","template","houses");
                foreach(var entry in json["houses"])Keys(entry as JObject,"id","x","z","yaw");
                var recipe=json.ToObject<VillagePlan>();
                HouseRequire(recipe.schema=="playground.houses.v1" && recipe.site=="courtyard-m1" && recipe.template=="material-testground-house.v1" &&
                    recipe.houses?.Length>0 && recipe.houses.Select(p=>p.id).Distinct().Count()==recipe.houses.Length,"Invalid Playground CAD recipe");
                LoadConnectionLayout("house",recipe.template);
                HouseRequire(connectionLayoutSha.Equals("A9B82BB1D774F55BEDD259B03B37DEDBC40CF4535596909650C33196621389A6",StringComparison.OrdinalIgnoreCase),"House template changed");
                var ground=JsonUtility.FromJson<YardPlan>(File.ReadAllText(Path.Combine(Application.dataPath,"..","house-site.json"))).parts.Single(p=>p.role=="terrain");
                Shape(PrimitiveType.Cube,new Vector3(ground.x,ground.bottom+ground.height*.5f,ground.z),
                    new Vector3(ground.width,ground.height,ground.depth),Paint("788B75"),true).name="三门小院地面";
                field=new GameObject("Playground One").transform;
                houseKit=new CampusKit();
#if HOUSE_FACADE
                ReadFacadeSchedule();
                HouseRequire(recipe.houses.Length==1,"Façade study expects one house");
#endif
                foreach(var place in recipe.houses){
                    HouseRequire(!string.IsNullOrEmpty(place.id)&&float.IsFinite(place.x)&&float.IsFinite(place.z)&&float.IsFinite(place.yaw),"Invalid placement");
                    MountVillageHouse(place,GetHouseArg(args,"--house-missing"));
                }
                previousSimulationMode=Physics.simulationMode;Physics.simulationMode=SimulationMode.Script;ownsMasonryPhysics=true;
                var extent=Rect.MinMaxRect(ground.x-ground.width/2+.5f,ground.z-ground.depth/2+.5f,ground.x+ground.width/2-.5f,ground.z+ground.depth/2-.5f);
                vehicle.TravelBounds=extent;walker.WalkingBounds=extent;
                vehicle.EnableMomentum(); vehicle.DriveCap=GroundVehicle.CrawlCap;
                vehicle.WallContactGeometry=IsDriveTarget;vehicle.UpperClearanceBoxes=village.SelectMany(h=>h.boxes).ToList();
                vehicle.ResetAt(new Vector3(18,.003f,22),0); vehicle.Driving=false;
                riderSeated=false;rider.Hide();walker.Capsule.gameObject.SetActive(true);walker.ShowPrototype(true);
                var start=village[0];walker.Warp(start.root.position+start.root.rotation*new Vector3(-2,.04f,-3.9f));
                yaw=start.plan.yaw;pitch=9;power=7;candidateReady=true;Physics.SyncTransforms();Look();
#if HOUSE_FACADE
                SetUpFacade(start,args);
#endif
                Debug.Log("PLAYGROUND_HOUSES_READY "+string.Join(",",village.Select(h=>h.plan.id)));
                if(villageOutput!=null){accessProof=true;StartCoroutine(WitnessVillage());}
            }catch(Exception ex){RejectVillage(ex);}
        }
        void RejectVillage(Exception ex){
            villageProblem=ex.ToString();Debug.LogError("PLAYGROUND_HOUSES_REJECT "+villageProblem);
            if(villageOutput!=null){Directory.CreateDirectory(villageOutput);File.WriteAllText(Path.Combine(villageOutput,"rejected.txt"),villageProblem);}
            Application.Quit(2);
        }
        void MountVillageHouse(HousePlacement p,string missing){
            var site=field;
            var root=new GameObject(p.id).transform;
            root.SetParent(site,false);
            root.SetPositionAndRotation(new Vector3(p.x,0,p.z),Quaternion.Euler(0,p.yaw,0));
            field=root;
            connectionMembers.Clear();connectionRods.Clear();loadedRods.Clear();houseWalls.Clear();
            AssembleConnectionBays(SingleHooked,root.position,p.yaw);
            AssembleHouseShell(root.position,p.yaw);
            var h=new InstalledHouse{plan=p,root=root,members=new(connectionMembers),walls=houseWalls.ToArray(),rods=connectionRods.ToArray(),
                decks=connectionDecks.ToArray(),boxes=houseRoofBoxes.ToArray(),bonds=houseRoofBonds.ToArray()};
            field=site;
            Physics.SyncTransforms();
            float[] Plan(ConcreteWallRuntime runtime,bool visible){
                var bounds=new Bounds();bool first=true;
                void Add(Vector3 v){if(first){bounds=new Bounds(v,Vector3.zero);first=false;}else bounds.Encapsulate(v);}
                if(visible){
                    foreach(var part in runtime.Wall.Pieces){
                        var mesh=part.T.GetComponent<MeshFilter>();
                        foreach(var v in mesh.sharedMesh.vertices)Add(mesh.transform.TransformPoint(v));
                    }
                }else foreach(var binding in runtime.Targets.Keys.OfType<MeshCollider>()){
                    foreach(var v in binding.sharedMesh.vertices)Add(binding.transform.TransformPoint(v));
                }
                return new[]{bounds.min.x,bounds.min.z,bounds.max.x,bounds.max.z};
            }
            foreach(var w in h.walls){
                string id=p.id+"/"+w.name;
                if(missing==id){
                    var binding=w.Targets.First(b=>b.Value.Id==0);w.Targets.Remove(binding.Key);
                    Debug.Log("HOUSE_BINDING_REMOVED "+id);
                }
                try{SoftMasonryMaterial.CheckSingleModule(w);}
                catch(Exception ex){throw new InvalidDataException(id+": "+ex.Message,ex);}
                villageInstall.Add(new{id,material=SoftMasonryMaterial.Id,halves=w.Wall.Pieces.Count,bindings=w.Targets.Count,
                    visible=Plan(w,true),collision=Plan(w,false)});
            }
            foreach(var entry in h.members){
                var r=entry.Value;
                fixtures.Add(r);
                var parts=r.Wall.Pieces;
                foreach(var piece in parts){
                    var hull=piece.Hull;
                    HouseRequire(hull && hull.enabled && hull.convex && hull.sharedMesh && hull.transform.IsChildOf(piece.T) &&
                        r.Targets.TryGetValue(hull,out var bound)&&bound==piece,p.id+"/"+entry.Key+" collision/impact "+piece.Id);
                }
                villageInstall.Add(new{id=p.id+"/"+entry.Key,material=connectionLayout.material,pieces=parts.Count,bindings=r.Targets.Count,
                    visible=Plan(r,true),collision=Plan(r,false)});
            }
            foreach(var rod in h.rods)rod.Prepare(0);
            HouseRequire(h.rods.Length==3 && h.rods.All(r=>r.Connected && r.Specification.Hook==Hooked.Hook),p.id+" splice installation");
            var fitted=h.walls.Concat(h.members.Values).Select(r=>Plan(r,false)).ToArray();
            var footprint=Rect.MinMaxRect(fitted.Min(v=>v[0]),fitted.Min(v=>v[1]),fitted.Max(v=>v[2]),fitted.Max(v=>v[3]));
            HouseRequire(footprint.xMin>4 && footprint.xMax<32 && footprint.yMin>24 && footprint.yMax<43 &&
                !villageFootprints.Any(old=>old.Overlaps(footprint)),p.id+" is outside the plot or overlaps an existing house");
            villageFootprints.Add(footprint);
            village.Add(h);
        }
        readonly List<Rect> villageFootprints=new();
        void StepVillage(){
            foreach(var wall in village.SelectMany(h=>h.walls))
                wall.Wall.SettleMasonry(Time.fixedDeltaTime,FixtureTime,vehicle.Driving?vehicle.Pushing:walker.WantsPush);
            if(wallLastBeat!=vehicle.SupportBeat){
                wallLastBeat=vehicle.SupportBeat;ReadWallPressure(candidateLoads);candidateLoads.pressure.Clear();
            }
            foreach(var h in village){
                RefreshRoofEnvelopes(h.boxes,h.decks,h.bonds);
                foreach(var rod in h.rods)rod.Prepare(connectionStep);
            }
            SimulateMasonryPhysics(Time.fixedDeltaTime,seconds=>{
                foreach(var h in village)foreach(var rod in h.rods)rod.AccumulateReaction(seconds);
            });
            foreach(var h in village)foreach(var rod in h.rods){rod.FinishReaction(connectionStep,Time.fixedDeltaTime);rod.Draw();}
            connectionStep++;
#if HOUSE_FACADE
            StepFacade();
#endif
        }
        void DrawVillage(){
            GUI.skin.font=font;
#if HOUSE_FACADE
            DrawFacade();
            return;
#endif
            if(villageProblem!=null){GUI.Box(new Rect(12,12,680,50),villageProblem);return;}
            GUI.Box(new Rect(12,12,635,56),vehicle.Driving?"Playground One · T-34     WASD 驾驶    1/2 调速    E 下车":
                $"Playground One · 小院    力度 {power}/10    左键发球 · 滚轮调力 · 右键转向");
            GUI.Label(new Rect(26,40,600,24),"WASD 移动    V 视角    R 重新开始    G 灯泡    1 放置或触发脉冲贴");
            foreach(var h in village){
                var pos=eye.WorldToScreenPoint(h.root.TransformPoint(new Vector3(0,3.1f,2)));
                if(pos.z>0 && pos.y<Screen.height-70)GUI.Box(new Rect(pos.x-48,Screen.height-pos.y,96,24),h.plan.id);
            }
        }
    }
}
