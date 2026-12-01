using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    // Passive PhysX observation. Never applies forces or submits material work.
    internal sealed class LayerContactWitness : MonoBehaviour
    {
        internal Action<Collision> Capture;
        void OnCollisionEnter(Collision collision)=>Capture?.Invoke(collision);
        void OnCollisionStay(Collision collision)=>Capture?.Invoke(collision);
    }

    public sealed partial class GroundLab
    {
        static readonly string[] LayerNames={"单砖墙","单混凝土","砖与混凝土贴合","砖与混凝土留缝"};
        static readonly int[] LayerPowers={5,5,10,5,8,10};
        static readonly Vector3 LayerOrigin=new(.14f,.855f,-2.4f);
        float LayerGap=.30f;
        // The ordinary shot runner retires a missed ball after 160 flight steps.
        const int FirstBall=12,BallSpacing=38,RestTicks=175;
        const string OriginalS=SoftMasonryMaterial.HistoricalGeometry, SeededS=SoftMasonryMaterial.Geometry;
        static string LayerGeometry=>SoftMasonryMaterial.ExpectedGeometry;

        [Serializable] sealed class BallMark {
            public int tick,shot,level,piece;
            public string material,path;
            public Vector3 point;
        }
        [Serializable] sealed class PairMark {
            public int tick,brickHalf,concretePiece;
            public Vector3 point;
            public float normalSpeed,normalImpulse,brickTowardConcreteMps,concreteTowardBrickMps;
        }
        [Serializable] sealed class WorkMark {
            public int tick;
            public ConcreteContactReading reading;
            public bool sourceIsBrick;
            public string sourceKind;
        }
        [Serializable] sealed class Bay {
            public string name,brickHash;
            public int shots,splitBricks,bricksWithBrokenMortar,proofStepsWithPhysicsLoss,concreteBallCount;
            public bool witnessedPair;
            public int supportedBrickPoints,supportedBrickBatches,supportedBrickDamagedPieces,supportedBrickOpenedBonds;
            public int firstSupportedBrickTick=-1;
            public float supportedBrickChipVolume,looseBrickChipVolume,concreteDebrisChipVolume,otherContactChipVolume;
            public List<BearingFrame> supportedFrames=new();
            public float measuredGap,frontConcreteZ,frontBrickZ,brickRearZ,ballBondLoss,physicsBondLoss,ballChipVolume,physicsChipVolume;
            public List<BallMark> ballHits=new();
            public List<PairMark> brickContacts=new();
            public List<WorkMark> concreteContactWork=new();
            [NonSerialized] internal ConcreteWallRuntime brick,back;
            [NonSerialized] internal Vector3 origin;
            [NonSerialized] internal readonly HashSet<(int,int)> pairs=new();
            [NonSerialized] internal readonly HashSet<int> concreteBalls=new();
            [NonSerialized] internal Specimen.LayerCues clayCues,concreteCues;
            [NonSerialized] internal Action<Vector3> SeamCue,ChipCue;
            internal Transform Anchor=>brick?brick.transform:back.transform;
        }
        [Serializable] sealed class BearingFrame {
            public int tick,points,qualifiedPoints;
            public int brickHalf,wallPiece;
            public float maxClosingMps,maxImpulseNs;
        }
        [Serializable] sealed class LayerResult {
            public string originalBuild="20261128-203029-845";
            public float dt,gap;
            public Vector3 localShotOrigin,direction;
            public int[] powers;
            public int firstBall,spacing,steps,rest;
            public bool passed;
            public List<string> failures=new();
            public List<Bay> bays;
        }

        readonly List<Bay> layerBays=new();
        readonly LayerChipClock layerChipClock=new();
        bool useLayerChipClock;
        bool layerTrial,layerPlaying,layerSide,layerFinished;
        string layerDirectory;
        int layerIndex=2,layerClock,layerSerial;
        readonly Dictionary<Rigidbody,(Vector3 centre,Vector3 linear,Vector3 angular)> layerMotion=new();
        void CaptureLayerMotion(ConcreteWallRuntime runtime){
            if(!runtime)return;
            foreach(var p in runtime.Wall.Pieces){
                var b=p.Group;
                if(b&&!layerMotion.ContainsKey(b))layerMotion.Add(b,(b.worldCenterOfMass,b.linearVelocity,b.angularVelocity));
            }
        }
        Vector3 LayerVelocity(Rigidbody b,Vector3 point){
            if(!b)return Vector3.zero;
            return layerMotion.TryGetValue(b,out var m)?m.linear+Vector3.Cross(m.angular,point-m.centre):b.GetPointVelocity(point);
        }
        void EnterLayerTrial(string directory){
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--layer-start-gap")>=0)layerIndex=3;
            layerTrial=true;layerDirectory=directory;
            useLayerChipClock=Array.IndexOf(Environment.GetCommandLineArgs(),"--legacy-chip-clock")<0;
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;ownsMasonryPhysics=true;
            houseKit=new CampusKit();
            ReadLayerRecipe();InitLayerTakes(directory);InitLayerAudio();
            ResetLayers();
            layerPlaying=directory!=null;
            var kitProof=GetHouseArg(Environment.GetCommandLineArgs(),"--kit-measure");
            if(kitProof!=null){MeasureKitPair(kitProof);return;}
            if(StartCutWitness())return;
            Debug.Log($"LAYER_READY bays=4 gap={LayerGap}");
        }
        static Bounds LayerSolidBounds(ConcreteWallRuntime runtime){
            bool first=true;
            Bounds bounds=default;
            foreach(var collider in runtime.Targets.Keys.OfType<MeshCollider>()){
                if(!collider.enabled)continue;
                foreach(var vertex in collider.sharedMesh.vertices){
                    var p=collider.transform.TransformPoint(vertex);
                    if(first){bounds=new Bounds(p,Vector3.zero);first=false;}
                    else bounds.Encapsulate(p);
                }
            }
            if(first)throw new InvalidDataException("Missing registered wall collider meshes");
            return bounds;
        }
        void ResetLayers(){
            layerChipClock.Reset();
            sculptures.Clear(); layerCoats.Clear();
            foreach(var b in flying)if(b.t)Destroy(b.t.gameObject);
            flying.Clear();contacts.Clear();
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            field=new GameObject("Layer comparison").transform;
            fixtures.Clear();layerBays.Clear();layerSerial=layerClock=tick=0;
            layerFinished=layerPlaying=false;ResetTakeSession();layerMarks.Clear();
            float rearReference=0;
            for(int i=0;i<4;i++){
                var bay=new Bay{name=LayerNames[i],origin=new Vector3((i-1.5f)*8,0,4)};
                layerBays.Add(bay);
                if(i!=1){
                    var spec=new HouseWall{id="S",width=3.52f,height=1.959f,depth=.23f};
                    bay.brick=AssembleSWalls(new[]{spec},field,houseKit,origin:bay.origin).Single();
                    fixtures.Add(bay.brick);
                    bay.brickHash=bay.brick.Wall.MasonrySignature();
                    var bounds=LayerSolidBounds(bay.brick);
                    bay.brickRearZ=bounds.max.z-bay.origin.z;
                    bay.frontBrickZ=bounds.min.z-bay.origin.z;
                    if(i==0)rearReference=bay.brickRearZ;
                    if(i>=2 && layerCoatThickness>0)
                        CoatRecordedWall(bay);
                }
                if(i!=0){
                    MountFixture(bay.origin,Specimen.Fill.Concrete);
                    bay.back=fixtures[fixtures.Count-1];
                    if(useLayerChipClock)bay.back.ScheduleChipContact=layerChipClock.Schedule;
                    float target=bay.origin.z+rearReference+(i==3?LayerGap:0);
                    bay.back.transform.position+=Vector3.forward*(target-LayerSolidBounds(bay.back).min.z);
                    Physics.SyncTransforms();
                    bay.frontConcreteZ=LayerSolidBounds(bay.back).min.z-bay.origin.z;
                    bay.measuredGap=bay.brick?bay.frontConcreteZ-bay.brickRearZ:0;
                    bay.back.Wall.ObserveBearingPoint=(source,target,speed,impulse)=>{
                        if(!bay.brick||source.Owner!=bay.brick.Wall)return;
                        bay.supportedBrickPoints++;
                        if(bay.firstSupportedBrickTick<0)bay.firstSupportedBrickTick=tick;
                        if(layerDirectory==null)return;
                        var frames=bay.supportedFrames;
                        if(frames.Count==0||frames[frames.Count-1].tick!=tick)frames.Add(new BearingFrame{tick=tick});
                        var frame=frames[frames.Count-1];
                        frame.points++;
                        if(speed>=.75f&&impulse>=.02f)frame.qualifiedPoints++;
                        if(frame.points==1||speed>frame.maxClosingMps){
                            frame.maxClosingMps=speed;frame.brickHalf=source.Id;frame.wallPiece=target.Id;
                        }
                        frame.maxImpulseNs=Mathf.Max(impulse,frame.maxImpulseNs);
                    };
                    bay.back.Wall.ObserveConcreteContact=reading=>{
                        bool fromBrick=bay.brick&&reading.SourceMaterial==bay.brick.Wall;
                        bool fromConcrete=reading.SourceMaterial!=null&&reading.SourceMaterial.IsConcrete;
                        if(fromBrick&&reading.targetFixed){
                            bay.supportedBrickBatches++;bay.supportedBrickDamagedPieces+=reading.damagedPieces;
                            bay.supportedBrickOpenedBonds+=reading.openedBonds;bay.supportedBrickChipVolume+=reading.newChipVolumeM3;
                        }else if(fromBrick)bay.looseBrickChipVolume+=reading.newChipVolumeM3;
                        else if(fromConcrete)bay.concreteDebrisChipVolume+=reading.newChipVolumeM3;
                        else bay.otherContactChipVolume+=reading.newChipVolumeM3;
                        if(layerDirectory!=null||bay.concreteContactWork.Count<1024)
                            bay.concreteContactWork.Add(new WorkMark{tick=tick,reading=reading,sourceIsBrick=fromBrick,
                                sourceKind=fromBrick?"brick":fromConcrete?"concrete":"other"});
                    };
                }
                if(bay.brick&&bay.back){
                    foreach(var collider in bay.back.Targets.Keys)AttachWitness(bay,collider.gameObject);
                }
                if(bay.brick)bay.clayCues=new Specimen.LayerCues(bay.brick.Wall);
                if(bay.back)bay.concreteCues=new Specimen.LayerCues(bay.back.Wall);
            }
            Physics.SyncTransforms();LayerView();
        }
        void AttachWitness(Bay bay,GameObject obj){
            if(obj.TryGetComponent<LayerContactWitness>(out _))return;
            obj.AddComponent<LayerContactWitness>().Capture=collision=>{
                for(int i=0;i<collision.contactCount;i++){
                    var p=collision.GetContact(i);
                    bottomTrace?.Contact(bay,tick,p);
                    if(!TryPiece(p.thisCollider,out var a)||!TryPiece(p.otherCollider,out var b))continue;
                    Vector3 normal=-p.normal;
                    if(b.Owner==bay.brick.Wall){(a,b)=(b,a);normal=-normal;}
                    if(a.Owner!=bay.brick.Wall||b.Owner!=bay.back.Wall||!bay.pairs.Add((a.Id,b.Id)))continue;
                    bay.witnessedPair=true;
                    if(layerDirectory==null&&bay.brickContacts.Count>=512)continue;
                    bay.brickContacts.Add(new PairMark{tick=tick,brickHalf=a.Id,concretePiece=b.Id,point=p.point,
                        brickTowardConcreteMps=Vector3.Dot(LayerVelocity(a.Group,p.point),normal),
                        concreteTowardBrickMps=Vector3.Dot(LayerVelocity(b.Group,p.point),-normal),
                        normalSpeed=Mathf.Abs(Vector3.Dot(collision.relativeVelocity,p.normal)),
                        normalImpulse=Mathf.Abs(Vector3.Dot(p.impulse,p.normal))});
                }
            };
        }
        void LayerBallHit(Shot shot,Specimen.Piece piece,Vector3 point,bool through){
            foreach(var bay in layerBays){
                bool back=bay.back&&piece.Owner==bay.back.Wall;
                if(!back&&(!bay.brick||piece.Owner!=bay.brick.Wall))continue;
                if(back&&bay.concreteBalls.Add(shot.number))bay.concreteBallCount++;
                if(!back)LayerCue(bay,LayerCueType.Tap,point);
                bay.ballHits.Add(new BallMark{tick=tick,shot=shot.number,level=shot.power,piece=piece.Id,
                    material=back?"concrete":"brick",path=through?"continuation":"first",point=point-bay.origin});
                break;
            }
        }
        void LayerShoot(Bay bay,Ray ray,int level,int number,int flightTick){
            RememberLayerShot(bay,ray,level,number,flightTick);
            bay.shots++;
            Spawn(new Shot{origin=ray.origin,direction=ray.direction,number=number,power=level,scale=1,tick=tick});
        }
        static (float bonds,float chips) LayerState(Bay b)=>b.back?
            (b.back.Wall.TrialConcreteIntegrity(),b.back.Wall.Pieces.Sum(p=>p.ChipVolume)):(0,0);
        readonly (float bonds,float chips)[] beforeLayerBalls=new (float,float)[4],afterLayerBalls=new (float,float)[4];
        void LayerFixedUpdate(){
            if(layerFinished&&layerDirectory!=null)return;
            if(layerDirectory==null&&!layerPlaying&&playingTake==null&&layerSerial==0)return;
            if(useLayerChipClock)layerChipClock.BeginStep();
            tick++;
            if(takeProofPhase==1)DriveTakeCheck();
            if(playingTake!=null)DispatchTake();
            if(layerPlaying){
                layerClock++;
                int elapsed=layerClock-FirstBall;
                if(elapsed>=0&&elapsed%BallSpacing==0&&elapsed/BallSpacing<LayerPowers.Length){
                    int ordinal=elapsed/BallSpacing;layerSerial++;
                    foreach(var bay in layerBays)LayerShoot(bay,new Ray(bay.origin+LayerOrigin,Vector3.forward),LayerPowers[ordinal],layerSerial,tick);
                }
            }
            for(int i=0;i<4;i++)beforeLayerBalls[i]=LayerState(layerBays[i]);
            if(bottomTrace!=null&&flying.Count>0)bottomTrace.BeforeShots(layerBays[3]);
            StepGroundBalls();
            layerMotion.Clear();
            for(int i=0;i<4;i++){
                var bay=layerBays[i];
                afterLayerBalls[i]=LayerState(bay);
                bay.ballBondLoss+=beforeLayerBalls[i].bonds-afterLayerBalls[i].bonds;
                bay.ballChipVolume+=afterLayerBalls[i].chips-beforeLayerBalls[i].chips;
                bay.pairs.Clear();
                if(bay.brick)bay.brick.Wall.SettleMasonry(Time.fixedDeltaTime,FixtureTime,false);
                if(bay.brick&&bay.back){
                    CaptureLayerMotion(bay.brick);CaptureLayerMotion(bay.back);
                    foreach(var p in bay.brick.Wall.Pieces)if(p.Group)AttachWitness(bay,p.Group.gameObject);
                }
            }
            bottomTrace?.BeforePhysics(layerBays[3],tick);
            if(useLayerChipClock)layerChipClock.Advance(Time.fixedDeltaTime);
            Physics.SyncTransforms();ConcreteContactPhysics.Step(Time.fixedDeltaTime);
            bottomTrace?.AfterPhysics(layerBays[3],tick);
            if(layerCoats.Count!=0){connectionStep=tick;StepFacade();}
            for(int i=0;i<4;i++){
                var bay=layerBays[i];var now=LayerState(bay);
                float loss=afterLayerBalls[i].bonds-now.bonds;
                bay.physicsBondLoss+=loss;bay.physicsChipVolume+=now.chips-afterLayerBalls[i].chips;
                if(loss>.00001f)bay.proofStepsWithPhysicsLoss++;
                ReadLayerCues(bay);
            }
            if(playingTake!=null&&tick>=playingTake.endTick){playingTake=null;takeMessage="打法回放结束，可继续敲击";}
            if(takeProofPhase!=0){FinishTakeCheckStep();return;}
            if(layerPlaying&&layerClock>=FirstBall+(LayerPowers.Length-1)*BallSpacing+RestTicks){
                layerPlaying=false;layerFinished=true;
                if(layerDirectory!=null)FinishLayers();
            }
        }
        void FinishLayers(){
            var r=new LayerResult{bays=layerBays,gap=LayerGap,dt=Time.fixedDeltaTime,localShotOrigin=LayerOrigin,direction=Vector3.forward,
                powers=LayerPowers,firstBall=FirstBall,spacing=BallSpacing,steps=tick,rest=RestTicks};
            void Check(bool ok,string error){if(!ok)r.failures.Add(error);}
            foreach(var bay in layerBays){
                if(bay.brick){
                    bay.bricksWithBrokenMortar=bay.brick.Wall.TrialBrokenMortar().Length;
                    bay.splitBricks=bay.brick.Wall.SplitBricks;
                    Check(bay.brickHash==LayerGeometry&&bay.brick.ReceivesMaterialSteps,"S runtime: "+bay.name+" "+bay.brickHash);
                }
                Check(bay.shots==LayerPowers.Length&&bay.ballHits.Any(),"Input sequence or first hit: "+bay.name);
            }
            var bare=layerBays[1];var touching=layerBays[2];var gap=layerBays[3];
            Check(layerBays[0].concreteBallCount==0&&layerBays[0].bricksWithBrokenMortar>0,"Brick control");
            Check(bare.ballHits.All(e=>e.material=="concrete")&&bare.concreteBallCount>0&&bare.ballBondLoss>0,"Concrete control");
            Check(Mathf.Abs(bare.frontConcreteZ-touching.frontConcreteZ)<.0001f&&Mathf.Abs(touching.measuredGap)<.0001f,"Touching plane");
            Check(Mathf.Abs(gap.measuredGap-LayerGap)<.0001f,"Air gap");
            Check(new[]{touching,gap}.All(b=>b.bricksWithBrokenMortar>0&&b.ballHits.First().material=="brick"),"Front layer reception");
            Check(new[]{touching,gap}.Any(b=>b.brickContacts.Any(e=>e.normalImpulse>.00001f||e.normalSpeed>.001f)),"No moving brick/concrete contact witness");
            Check(new[]{touching,gap}.Any(b=>b.ballHits.Any(e=>e.material=="concrete"&&e.path=="continuation")),"Second-layer ball provenance");
            var firstBack=touching.ballHits.FirstOrDefault(e=>e.material=="concrete");
            Check(touching.supportedBrickPoints>0&&firstBack!=null&&touching.firstSupportedBrickTick<firstBack.tick,
                "Fixed receiver must see the brick before the first direct concrete hit in the touching bay");
            Check(bare.concreteContactWork.Any(e=>e.sourceKind=="concrete"&&e.reading.targetFixed&&e.reading.newChipVolumeM3>0),
                "Positive control: a real material contact must chip a still-supported part of the bare concrete wall");
            Check(layerBays[0].supportedBrickPoints==0&&bare.supportedBrickPoints==0,"False brick attribution in single-material controls");
            foreach(var bay in layerBays){
                var scored=bay.concreteContactWork.Where(e=>e.sourceIsBrick&&e.reading.targetFixed).ToLookup(e=>e.tick);
                Check(bay.supportedFrames.All(f=>f.qualifiedPoints==scored[f.tick].Sum(e=>e.reading.points))&&
                    scored.All(g=>bay.supportedFrames.Any(f=>f.tick==g.Key)&&bay.brickContacts.Any(p=>p.tick==g.Key)),
                    "Supported brick contact samples and scored material patches disagree in "+bay.name);
                Check(Mathf.Abs(bay.physicsChipVolume-bay.concreteContactWork.Sum(mark=>mark.reading.newChipVolumeM3))<.000002f,
                    "Unaccounted contact chip volume in "+bay.name);
            }
            Check(flying.Count==0,"Balls still in flight");
            r.passed=r.failures.Count==0;
            Directory.CreateDirectory(layerDirectory);File.WriteAllText(Path.Combine(layerDirectory,"layer-contact.json"),JsonUtility.ToJson(r,true));
            Debug.Log("LAYER_RESULT passed="+r.passed+" "+string.Join(", ",r.failures));
            if(r.passed)BeginTakeCheck();else Application.Quit(1);
        }
        void LayerView(){
            var centre=layerBays[layerIndex].origin+new Vector3(0,.94f,.18f);
            eye.transform.position=centre+(layerSide?new Vector3(4.5f,1.1f,-1.8f):new Vector3(1.25f,.85f,-4.25f));
            eye.transform.LookAt(centre);eye.orthographic=true;eye.orthographicSize=1.78f;
        }
        void LayerInput(){
            if(layerDirectory!=null)return;
            for(int i=0;i<4;i++)if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i))){layerIndex=i;LayerView();}
            if(Input.GetKeyDown(KeyCode.Tab)){layerSide=!layerSide;LayerView();}
            if(Input.GetKeyDown(KeyCode.R)&&ArchiveBeforeReset())ResetLayers();
            if(Input.GetKeyDown(KeyCode.Space)&&ArchiveBeforeReset()){ResetLayers();layerPlaying=true;}
            if(Input.GetKeyDown(KeyCode.F5))SaveUserTake();
            if(Input.GetKeyDown(KeyCode.P))ReplaySelectedTake();
            if(Input.GetKeyDown(KeyCode.M))layerMuted=!layerMuted;
            float scroll=Input.mouseScrollDelta.y;
            if(scroll!=0)power=Mathf.Clamp(power+(int)Mathf.Sign(scroll),1,10);
            float pointerY=Screen.height-Input.mousePosition.y;
            if(!layerPlaying&&playingTake==null&&Input.GetMouseButtonDown(0)&&pointerY>131&&pointerY<Screen.height-100)
                ManualLayerShot(eye.ScreenPointToRay(Input.mousePosition),power,tick+1);
        }
        void DrawLayerTrial(){
            if(layerBays.Count<4)return;
            GUI.skin.font=font;GUI.skin.button.fontSize=15;GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(10,9,Mathf.Min(Screen.width-20,746),74),"");
            var bay=layerBays[layerIndex];
            DrawLayerMarks(bay);
            GUI.Label(new Rect(22,12,710,26),"材料对照    /    "+bay.name+(layerIndex==3?$"    间隙 {bay.measuredGap*100:F1} cm":"")+"     ·     力度 "+power+"/10");
            for(int i=0;i<4;i++)if(GUI.Button(new Rect(20+i*139,43,133,31),(i+1)+"  "+LayerNames[i])){layerIndex=i;LayerView();}
            if(GUI.Button(new Rect(580,43,108,31),layerSide?"看正面":"看侧面")){layerSide=!layerSide;LayerView();}
            DrawTakeControls();
            GUI.Box(new Rect(10,Screen.height-98,Mathf.Min(Screen.width-20,1000),88),"");
            GUI.Label(new Rect(20,Screen.height-94,970,26),
                (layerPlaying?"标准球串回放中":playingTake!=null?"你的打法回放中":"点击敲击")+"   ·   滚轮调力   ·   空格标准六球   ·   R 开新局   ·   M "+(layerMuted?"开声音":"静音"));
            GUI.Label(new Rect(20,Screen.height-70,980,26),
                $"混凝土崩角体积（cm³）    球直接命中 {bay.ballChipVolume*1e6f:0.#}（{bay.concreteBallCount} 发）     砖撞仍有支撑处 {bay.supportedBrickChipVolume*1e6f:0.#}（{(bay.supportedBrickPoints>0?"已接触":"未接触")}）");
            GUI.Label(new Rect(20,Screen.height-45,980,26),
                $"砖撞已脱落块 {bay.looseBrickChipVolume*1e6f:0.#}     混凝土碎块回撞 {bay.concreteDebrisChipVolume*1e6f:0.#}     其他碰撞 {bay.otherContactChipVolume*1e6f:0.#}");
        }
    }
}
