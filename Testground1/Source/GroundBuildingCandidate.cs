using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
using MaterialDestruction.Campus;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        // The hash covers pristine local geometry, physical bindings and the live bond graph.
        // World placement and instance IDs intentionally vary from one installation to the next.
        internal string appName=>app.name;
        internal string MasonrySignature(){
            ValidateSoftMaterial();
            using var bytes=new MemoryStream();
            using var writer=new BinaryWriter(bytes);
            void Scalar(float value)=>writer.Write(Mathf.RoundToInt(value*100000));
            void Vector(Vector3 value){Scalar(value.x);Scalar(value.y);Scalar(value.z);}
            void MeshData(Mesh mesh){
                writer.Write(mesh.vertexCount);
                foreach(var v in mesh.vertices)Vector(v);
                writer.Write(mesh.subMeshCount);
                for(int s=0;s<mesh.subMeshCount;s++){
                    var indices=mesh.GetTriangles(s);writer.Write(indices.Length);
                    foreach(int index in indices)writer.Write(index);
                }
            }
            writer.Write((int)masonryForm);Scalar(mortarScale);Scalar(brickScale);
            foreach(var p in Pieces){
                writer.Write(p.Id);Vector(p.Rest);Scalar(p.Mass);Scalar(p.Foot);
                MeshData(p.T.GetComponent<MeshFilter>().sharedMesh);
                foreach(var c in p.T.GetComponents<MeshCollider>()){
                    writer.Write(c.convex);Scalar(c.contactOffset);Scalar(c.sharedMaterial.staticFriction);
                    Scalar(c.sharedMaterial.dynamicFriction);Scalar(c.sharedMaterial.bounciness);MeshData(c.sharedMesh);
                }
            }
            foreach(var link in joints){
                writer.Write(link.A.Id);writer.Write(link.B.Id);
                Vector(link.At);Vector(link.MortarNormal);Scalar(link.Concrete);
            }
            writer.Flush();using var sha=SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-","");
        }
    }

    public sealed partial class GroundLab
    {
        bool candidate,candidateReady,candidateMap;
        CandidatePier candidatePier;
        static readonly Vector3 houseOrigin=new(16,0,8.65f), bridgeOrigin=new(-22,0,-5);
        static readonly Vector3 spliceOrigin=new(-10,0,1), supportedOrigin=new(-3,0,-8);
        static readonly Vector3 dropOrigin=new(5,0,-8), pierPosition=new(13,0,-8);
        static readonly Vector3 entryPosition=new(7.5f,0,8.8f);
        static readonly Vector3[] comparisonPositions={new(-12,-.011f,24),new(-3,-.011f,24),new(6,-.011f,24)};
        readonly List<ConcreteSplice> candidateRods=new();
        readonly List<(string name,Vector3 point)> candidateStations=new();
        readonly ConcreteWallRuntime[] comparisonWalls=new ConcreteWallRuntime[3];
        string candidateSignature,candidateIssue;
        int comparisonStart=-100,spanShotCursor;
        float repeatBallAt;
        List<ConcreteWallRuntime> extraClay=new();
        int candidateLastBeat;
        WallDriveResult candidateLoads=new();
        static string ShortHash(string sha)=>sha.Substring(0,12);
        [Serializable] sealed class CandidateIntake {
            public string build,materialAssembly,geometry,vehicle,issue;
            public string[] stations,houseWallIds;
            public int vehicleParts,rods,entranceParts,houseFrontParts,initialSplits,initialDetached;
            public bool mounted,manualAccepted;
        }
        void EnterBuildingCandidate(){
            try{
                previousSimulationMode=Physics.simulationMode;Physics.simulationMode=SimulationMode.Script;ownsMasonryPhysics=true;
                vehicle.EnableMomentum();vehicle.TravelBounds=Rect.MinMaxRect(-34,-30,34,39);
                walker.WalkingBounds=vehicle.TravelBounds;
                ResetCandidate();
            }catch(Exception e){
                candidateIssue=e.Message;Debug.LogException(e);
                candidateReady=false;
            }
            var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"--candidate-intake");
            if(index>=0)StartCoroutine(CandidateIntakeOnly(args[index+1]));
            int access=Array.IndexOf(args,"--candidate-bridge-intake");
            if(access>=0 && candidateReady)StartAccessProof(args[access+1]);
        }
        System.Collections.IEnumerator CandidateIntakeOnly(string path){
            for(int i=0;i<8 && candidateReady;i++)yield return new WaitForFixedUpdate();
            var row=new CandidateIntake{build=Directory.GetParent(Path.GetFullPath(Application.dataPath+"/..")).Name,
                materialAssembly=typeof(ConcreteWallRuntime).Assembly.ManifestModule.ModuleVersionId.ToString(),
                stations=candidateStations.Select(s=>s.name).ToArray(),houseWallIds=houseWalls.Select(w=>w.name).ToArray(),
                vehicle=vehicle.Version,vehicleParts=vehicle.Renderers,rods=candidateRods.Count,geometry=candidateSignature,
                manualAccepted=false,issue=candidateIssue};
            if(candidateReady){
                var entrance=SoftWall();var front=houseWalls.Single(w=>w.name=="front-s").Wall;
                row.entranceParts=entrance.Pieces.Count;row.houseFrontParts=front.Pieces.Count;
                row.initialSplits=entrance.SplitBricks+front.SplitBricks;row.initialDetached=entrance.Free+front.Free;
                bool AimAt(Specimen s){
                    var target=s.Root.TransformPoint(new Vector3(.24f,.36f,-.115f));
                    return Physics.Raycast(target-Vector3.forward,Vector3.forward,out var hit,1.2f,~(1<<2))&&TryPiece(hit.collider,out var picked)&&picked.Owner==s;
                }
                row.mounted=row.entranceParts==row.houseFrontParts&&row.initialSplits==0&&row.initialDetached==0&&
                    row.vehicleParts==203&&vehicle.Version=="t34-game-candidate-v2-8"&&candidateRods.Count==6&&
                    candidateStations.Count==13&&!vehicle.Driving&&walker.Capsule.enabled&&AimAt(entrance)&&AimAt(front);
            }
            File.WriteAllText(path,JsonUtility.ToJson(row,true));Application.Quit(row.mounted?0:1);
        }
        void ResetCandidate(){
            candidateReady=false;courses.Clear();candidateStations.Clear();candidateRods.Clear();extraClay.Clear();
            candidateMap=false;wallPressureTime.Clear();wallPressureSides.Clear();candidateLoads=new();
            houseKit?.Dispose();houseKit=new CampusKit();
            connectionMembers.Clear();connectionRods.Clear();loadedRods.Clear();houseWalls.Clear();
            ResetWall();
            var reference=collection.Entries.Single(e=>e.Id=="S").Structure;
            candidateSignature=reference.Wall.MasonrySignature();
            reference.Wall.MasonryPoseObstacle=vehicle.ChassisCollider;
            candidateStations.Add(("完整 S 墙",entryPosition));
            candidateStations.Add(("小屋 · 正面 S 墙",houseOrigin+new Vector3(-2.037f,0,.15f)));
            candidateStations.Add(("钢筋与混凝土墙",Vector3.zero));
            candidateStations.Add(("铁栅栏",collection.Fence.Root.position));
            candidateStations.Add(("三维箍筋柱",pierPosition));
            candidateStations.Add(("板和两处支撑",supportedOrigin));
            candidateStations.Add(("单回钩双跨",spliceOrigin));
            candidateStations.Add(("上下楼板",dropOrigin));
            candidateStations.Add(("短桥",bridgeOrigin));
            candidateStations.Add(("完整双段错层墙",new Vector3(-14,0,11)));
            for(int i=0;i<3;i++)candidateStations.Add((new[]{"两端承托","单侧窄接头","窄接头垫残砖"}[i],comparisonPositions[i]));
            AssembleSupportedSlab(0,supportedOrigin);fixtures.AddRange(supportMembers);
            LoadConnectionLayout("connections","material-testground-connections.v1");
            AssembleConnectionBays(SingleHooked,spliceOrigin);
            candidateRods.AddRange(connectionRods);fixtures.AddRange(connectionMembers.Values);
            connectionMembers.Clear();connectionRods.Clear();loadedRods.Clear();
            LoadConnectionLayout("house","material-testground-house.v1");
            AssembleConnectionBays(SingleHooked,houseOrigin);
            candidateRods.AddRange(connectionRods);fixtures.AddRange(connectionMembers.Values);
            AssembleHouseShell(houseOrigin);
            foreach(var w in houseWalls){
                var hash=w.Wall.MasonrySignature();
                if(hash!=candidateSignature)throw new InvalidDataException(w.name+" S material mismatch "+ShortHash(hash)+" expected "+ShortHash(candidateSignature));
                extraClay.Add(w);
            }
            AssembleBridge(bridgeOrigin);AssembleFallingSlabs(1.1f,DropPlacement.Midspan,dropOrigin);
            MountAccessRamp(false);MountAccessRamp(true);
            var stand=MountConcreteBox("箍筋试台 · 独立支座",pierPosition+new Vector3(-1.67f,1.09f,.014f),new Vector3(.29f,2.18f,.84f),Quaternion.identity);
            var plate=MountConcreteBox("箍筋试台 · 承压板",pierPosition+new Vector3(-.83f,2.259f,0),new Vector3(2.66f,.91f,.155f),Quaternion.Euler(90,0,0));
            var pierDeck=plate.Wall.ReleaseWholeConcretePanel();pierDeck.mass=1.34f;
            var host=new GameObject("三维箍筋柱 · 1847");host.transform.SetParent(field,false);
            candidatePier=host.AddComponent<CandidatePier>();candidatePier.Install(pierPosition,plate.Wall,stand);
            var full=MountLongWall("完整双段错层墙",new Vector3(-14,-.011f,11));
            string fullSignature=full.Wall.MasonrySignature();
            for(int i=0;i<3;i++){
                comparisonWalls[i]=MountLongWall(candidateStations[10+i].name,comparisonPositions[i]);
                if(comparisonWalls[i].Wall.MasonrySignature()!=fullSignature)
                    throw new InvalidDataException("running-bond mounting differs: "+i);
            }
            for(int i=0;i<comparisonWalls.Length;i++)comparisonWalls[i].Wall.PrepareOpening(i);
            comparisonStart=-100;spanShotCursor=2;
            Physics.SyncTransforms();
            vehicle.IsCourseSurface=c=>courses.Any(r=>r.Targets.ContainsKey(c));
            vehicle.WallContactGeometry=IsDriveTarget;vehicle.DriveCap=GroundVehicle.FastCap;
            vehicle.ResetAt(new Vector3(11.3f,0,-.8f),0);vehicle.Driving=false;
            walker.Capsule.gameObject.SetActive(true);walker.ShowPrototype(!firstPerson);
            walker.Warp(entryPosition+new Vector3(0,.04f,-3.6f));yaw=0;pitch=6;
            rider.Hide();riderSeated=false;boardingElapsed=-1;power=8;candidateLastBeat=vehicle.SupportBeat;
            connectionStep=0;inspected=null;status="正前方是完整 S 墙，小屋在右手边。";Look();
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--bridge-start")>=0){
                vehicle.ResetAt(bridgeOrigin+new Vector3(0,.003f,-17f),0);vehicle.DriveCap=GroundVehicle.CrawlCap;
                riderSeated=true;walker.Capsule.gameObject.SetActive(false);vehicle.Driving=true;Look();
            }
            candidateReady=true;
            Debug.Log($"BUILDING_V2_MOUNTED entry={candidateSignature} house={houseWalls.Count} sites={candidateStations.Count} rods={candidateRods.Count} vehicle={vehicle.Version} renderers={vehicle.Renderers} candidate-only");
        }
        ConcreteWallRuntime MountLongWall(string label,Vector3 position){
            var host=new GameObject(label);host.transform.SetParent(field,false);
            var runtime=host.AddComponent<ConcreteWallRuntime>();
            runtime.Mount(position,Quaternion.identity,0,shader,Specimen.Fill.Masonry,houseKit,Specimen.MasonryForm.SoftWall,
                stripCentres:new[]{-1.76f,1.76f},runningBond:true);
            runtime.Wall.MasonryPoseObstacle=vehicle.ChassisCollider;
            fixtures.Add(runtime);extraClay.Add(runtime);return runtime;
        }
        void MountAccessRamp(bool far){
            var host=new GameObject(far?"短桥北引坡":"短桥南引坡");host.transform.SetParent(field,false);
            var surface=host.AddComponent<ConcreteWallRuntime>();
            float sign=far?-1:1;
            float shoulder=BridgeEnd+BridgeGap+5.80f;
            surface.Mount(bridgeOrigin-Vector3.forward*(shoulder*sign),Quaternion.Euler(0,far?180:0,0),0,shader,
                Specimen.Fill.Concrete,course:new Specimen.Course(-6,0,0,BridgeTop,false,4.5f));
            courses.Add(surface);
        }
        void PrepareComparisons(){
            for(int i=0;i<comparisonWalls.Length;i++){
                var old=comparisonWalls[i];fixtures.Remove(old);extraClay.Remove(old);
                old.gameObject.SetActive(false);Destroy(old.gameObject);
                var next=MountLongWall(candidateStations[10+i].name,comparisonPositions[i]);
                next.Wall.PrepareOpening(i);comparisonWalls[i]=next;
            }
            Physics.SyncTransforms();comparisonStart=tick;spanShotCursor=0;
        }
        bool CandidatePierHit(Collider collider,Vector3 point,Vector3 direction,int force)=>
            candidatePier&&candidatePier.Hit(collider,point,direction,Mathf.Clamp(3.0f+.34f*force,3,14));
        void StepCandidateWorld(){
            if(!candidateReady)return;
            bool pushing=vehicle.Driving?vehicle.Pushing:walker.WantsPush;
            foreach(var clay in extraClay)clay.Wall.SettleMasonry(Time.fixedDeltaTime,FixtureTime,pushing);
            if(spanShotCursor<2 && tick-comparisonStart>=(spanShotCursor==0?1:6)){
                foreach(var c in comparisonWalls){
                    Vector3 at=c.transform.TransformPoint(new Vector3(spanShotCursor==0?.80f:.77f,.365f,-.68f));
                    Spawn(new Shot{power=1,scale=1,origin=at,direction=Vector3.forward});
                }
                spanShotCursor++;
            }
            RefreshRoofEnvelopes();
            bridgeStep++;cascadeStep++;
            bridgeLoadN=ApplyConcreteTreadLoad();AdvanceMovingBridgeCut();
            foreach(var seat in spanSeats)seat.Step=bridgeStep;
            if(candidateLastBeat!=vehicle.SupportBeat){
                wallLastBeat=candidateLastBeat=vehicle.SupportBeat;
                ReadWallPressure(candidateLoads);candidateLoads.pressure.Clear();
            }
            foreach(var rod in candidateRods)rod.Prepare(connectionStep);
            SimulateMasonryPhysics(Time.fixedDeltaTime,seconds=>{
                foreach(var rod in candidateRods)rod.AccumulateReaction(seconds);
            });
            foreach(var rod in candidateRods){rod.FinishReaction(connectionStep,Time.fixedDeltaTime);rod.Draw();}
            ObserveMovingBridgeCut();connectionStep++;
        }
        void VisitCandidate(int index){
            if(vehicle.Driving){status="先下车，再使用步行定位。";return;}
            var at=candidateStations[index].point;
            walker.Warp(at+new Vector3(0,.05f,index==8?-10:-3.6f));yaw=0;pitch=6;
            candidateMap=false;Look();
        }
        bool CandidateInput(){
            if(!candidateReady)return true;
            if(Input.GetKeyDown(KeyCode.Tab))candidateMap=!candidateMap;
            if(candidateMap){
                walker.Input(Vector2.zero,false);
                vehicle.Input(0,0,vehicle.Position+Vector3.forward,false,false,true);return true;
            }
            if(Input.GetKeyDown(KeyCode.J))PrepareComparisons();
            if(Input.GetKeyDown(KeyCode.U))WithdrawSupport(0);
            if(Input.GetKeyDown(KeyCode.I))WithdrawSupport(1);
            if(Input.GetKeyDown(KeyCode.K)&&cascadeUpper){cascadeUpper.isKinematic=false;cascadeUpper.WakeUp();}
            if(Input.GetKeyDown(KeyCode.B))candidatePier.ToggleCage();
            if(Input.GetKeyDown(KeyCode.N))ArmMovingBridgeCut();
            if(cascadeUpper && cascadeUpper.isKinematic){
                float heightStep=(Input.GetKeyDown(KeyCode.RightBracket)?1:0)-(Input.GetKeyDown(KeyCode.LeftBracket)?1:0);
                if(heightStep!=0){
                    float lowestStart=LowerSeat+LowerSize.z+UpperSize.z*.5f+.05f;
                    Vector3 position=cascadeUpper.position;
                    position.y=Mathf.Clamp(position.y+heightStep*.5f,lowestStart,lowestStart+8f);
                    cascadeUpper.position=position;
                    Physics.SyncTransforms();
                }
            }
            if(!vehicle.Driving&&boardingElapsed<0&&Input.GetKeyDown(KeyCode.F)&&Vector3.Distance(walker.Foot,vehicle.Position)<3.5f){
                FlushPush();walker.Capsule.gameObject.SetActive(false);riderSeated=true;vehicle.Driving=true;Look();return true;
            }
            return false;
        }
        void DrawCandidate(){
            GUI.skin.font=font;
            if(!candidateReady){GUI.Box(new Rect(14,12,700,60),"候选版装配失败  "+candidateIssue);return;}
            bool driving=vehicle.Driving;
            GUI.Box(new Rect(12,10,748,56),"建筑 Testground v2 候选版    ·    "+(driving?"T‑34 v2‑8":$"步行    力度 {power}/10")+"    ·    Tab 场地图");
            GUI.Label(new Rect(24,40,725,24),driving?"H 开合舱盖   E 下车   WASD 驾驶   1 / 2 限速   空格刹车   左键开火":
                "近车 H 开合舱盖、F 上车   WASD 移动   右键转向   左键发球   滚轮调力   Shift 顶推   G 灯泡   1 脉冲贴");
            if(candidateMap){
                GUI.Box(new Rect(12,76,450,288),"步行定位  ·  保留全场损伤");
                for(int i=0;i<candidateStations.Count;i++)
                    if(GUI.Button(new Rect(22+i%2*215,106+i/2*32,205,28),candidateStations[i].name))VisitCandidate(i);
                return;
            }
            if(Event.current.type==EventType.Repaint){
                foreach(var item in candidateStations){
                    if((eye.transform.position-item.point).sqrMagnitude>175)continue;
                    var p=eye.WorldToScreenPoint(item.point+Vector3.up*2.28f);
                    if(p.z>0&&p.y>70&&p.y<Screen.height-70)GUI.Box(new Rect(p.x-70,Screen.height-p.y,140,22),item.name);
                }
            }
            string source=null;
            if(Physics.Raycast(eye.ScreenPointToRay(Input.mousePosition),out var hit,26,~(1<<2))&&TryPiece(hit.collider,out var piece)){
                source=piece.Owner.IsSoftMasonry?$"S 砖  #{piece.Id}   {piece.Owner.appName}   ·   Testground 1":piece.Owner.Describe(piece);
            }
            if(!driving && Mathf.Abs(walker.Foot.z-comparisonPositions[0].z)<5){
                for(int i=0;i<comparisonPositions.Length;i++)
                    if(Mathf.Abs(walker.Foot.x-comparisonPositions[i].x)<4.3f)
                        source=i==0?"两端承托 · 看第二排横跨洞口的砖，两端都有邻砖接住。":
                            i==1?"单侧窄接头 · 第二排右端下方悬空，停手后看左端连接。":
                            "窄接头垫残砖 · 和中组同洞，第二排下面多一块自由的底砖。";
            }
            GUI.Box(new Rect(12,Screen.height-61,Screen.width-24,48),source??status);
            GUI.Label(new Rect(24,Screen.height-37,Screen.width-48,24),"J 重放后排三组预挖洞    U / I 撤支撑    [ / ] 调高度、K 放板    N 上桥拆墩    B 查看箍筋    R 复位全场");
            DrawRubbleControls();
        }
    }
}
