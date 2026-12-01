using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab:MonoBehaviour
    {
        public Shader shader;
        Material ballPaint;
        Dictionary<Collider,Specimen.Piece> Targets=>wallRuntime.Targets;
        Transform field;
        ConcreteWallRuntime wallRuntime;
        Specimen wall=>wallRuntime.Wall;
        readonly List<ConcreteWallRuntime> fixtures=new(4);
        readonly List<ConcreteWallRuntime> courses=new(2);
        Specimen steel,concrete,cube;
        GroundCollection collection;
        Camera eye;
        GroundWalker walker;
        GroundVehicle vehicle;
        GroundTankRider rider;
        int boardingElapsed=-1;
        Vector3 boardingFrom;
        bool riderSeated,firstPerson;
        Font font;
        float yaw,pitch;
        float chaseDistance=float.PositiveInfinity;
        const float ChaseRadius=.19f;
        const int ChaseMask=~((1<<2)|RegisteredTankBoarding.ContactMask);
        int power=5,tick,replayTick,nextShot,recordOrigin;
        bool replaying,proof;
        bool ownsMasonryPhysics;
        SimulationMode previousSimulationMode;
        string status="后场墙前白线   ·   Shift + 前进顶推";
        string pointed;
        [Serializable] struct Shot {public int number,tick,power,scale,tool;public Vector3 origin,direction;}
        sealed class Ball {internal Transform t;internal Shot shot;internal int age;internal Vector3 velocity;internal long queryTicks;internal HashSet<PlasterVolume.Cell> plasterPanels;}
        readonly List<Shot> record=new();
        readonly List<Ball> flying=new();
        [Serializable] sealed class Contact {public int shot,tick,piece,shell,core,liveBars,bar=-1;public string target;public bool anchored,steelHeld;public Vector3 point;public float chipVolume;public double strikeMs,queryMs;public long managedBytes;}
        Specimen.Piece inspected;
        bool inspectBars;
        readonly List<Contact> contacts=new();
        const int ShotCap=6000;
        Material Paint(string hex)=>ConcreteWallRuntime.Paint(shader,hex);
        GameObject Shape(PrimitiveType primitive,Vector3 pos,Vector3 size,Material mat,bool collide,Transform parent=null)
        {
            var g=GameObject.CreatePrimitive(primitive);
            g.transform.SetParent(parent,false);g.transform.position=pos;g.transform.localScale=size;
            g.GetComponent<Renderer>().sharedMaterial=mat;
            if(!collide){var col=g.GetComponent<Collider>();col.enabled=false;Destroy(col);}
            return g;
        }
        void Start()
        {
            Application.targetFrameRate=60;Application.runInBackground=true;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Arial"},19);
            ballPaint=Paint("E18D2F");
            accentPaint=Paint("F4B658");lampPaint=Paint("4DE2BB");
            var floor=Paint("657971");var stripe=Paint("829589");var plinth=Paint("546B65");
            var args=Environment.GetCommandLineArgs();
            LayerChipClock.FactoryClock=Array.IndexOf(args,"--material-suite")>=0||Array.IndexOf(args,"--lighthouse")>=0
                ? new LayerChipClock() : null;
            impactYard=Array.IndexOf(args,"--impact-yard")>=0; lighthouseMode=Array.IndexOf(args,"--lighthouse")>=0; villageRecipe=lighthouseMode?"lighthouse":GetHouseArg(args,"--playground-houses"); candidate=villageRecipe!=null || Array.IndexOf(args,"--building-v2-candidate")>=0;
            int yard=Array.IndexOf(args,"--cad-courtyard");
            if(yard<0 && villageRecipe==null){
            bool extendedFactory=Array.IndexOf(args,"--material-suite")>=0;
            Shape(PrimitiveType.Cube,new Vector3(0,-.13f,extendedFactory?12:5),extendedFactory?new Vector3(36,.26f,52):candidate?new Vector3(76,.26f,78):new Vector3(36,.26f,38),floor,true).name="地面";
            for(int i=-16;i<=16;i+=2)
                Shape(PrimitiveType.Cube,new Vector3(i,.001f,5),new Vector3(.014f,.002f,36),stripe,false);
            for(int i=-12;i<=22;i+=2){
                Shape(PrimitiveType.Cube,new Vector3(0,.001f,i),new Vector3(34,.002f,.014f),stripe,false);
            }
            for(int i=-1;i<=1;i++)
                Shape(PrimitiveType.Cube,new Vector3(i*3,.004f,.74f),new Vector3(1,.005f,.034f),plinth,false);
            }
            var sun=new GameObject("Afternoon light").AddComponent<Light>();sun.type=LightType.Directional;
            sun.transform.rotation=Quaternion.Euler(44,-37,0);sun.intensity=.85f;sun.shadows=LightShadows.Soft;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=new Color(.46f,.49f,.48f);
            eye=new GameObject("Player view").AddComponent<Camera>();
            eye.tag="MainCamera";
            eye.clearFlags=CameraClearFlags.SolidColor;
            eye.backgroundColor=new Color(.78f,.84f,.82f);eye.nearClipPlane=.04f;eye.fieldOfView=51;
            int layerProof=Array.IndexOf(args,"--verify-layer-contact");
            if(layerProof>=0||Array.IndexOf(args,"--layer-contact")>=0){
                EnterLayerTrial(layerProof>=0?args[layerProof+1]:null);
                return;
            }
            if(yard>=0){EnterCourtyard(args[yard+1],args);return;}
            int at=Array.IndexOf(args,"--testground-load-only");
            int seam=Array.IndexOf(args,"--cad-seam");
            if(seam>=0){EnterSeam(args[seam+1],args);return;}
            int perimeter=Array.IndexOf(args,"--verify-cad-perimeter");
            if(perimeter>=0){
                VerifyCadPerimeter(args[perimeter+1],args[perimeter+2],
                    Array.IndexOf(args,"--omit-impact") is int omit && omit>=0 ? args[omit+1] : null);
                enabled=false;
                return;
            }
            int bridge=Array.IndexOf(args,"--verify-testground-bridge");
            bridgeTrial=bridge>=0||Array.IndexOf(args,"--testground-bridge")>=0;
            int cascade=Array.IndexOf(args,"--verify-testground-cascade");
            cascadeTrial=cascade>=0||Array.IndexOf(args,"--testground-cascade")>=0;
            int house=Array.IndexOf(args,"--verify-testground-house");
            houseTrial=house>=0||Array.IndexOf(args,"--testground-house")>=0;
            int connections=Array.IndexOf(args,"--verify-testground-connections");
            if(connections>=0||Array.IndexOf(args,"--testground-connections")>=0){
                EnterConnectionTrial(connections>=0?args[connections+1]:null);
                return;
            }
            int landing=Array.IndexOf(args,"--verify-testground-two-landing");
            int support=Array.IndexOf(args,"--verify-testground-two");
            if(landing>=0||support>=0||Array.IndexOf(args,"--testground-two")>=0){
                EnterSupportTrial(landing>=0?args[landing+1]:support>=0?args[support+1]:null,landing>=0);
                return;
            }
            walker=new GroundWalker(shader,new Vector3(.25f,.03f,-6.1f));
            walker.PushWall=RoutePush;
            walker.EndPush=FlushPush;
            int wallDrive=Array.IndexOf(args,"--verify-vehicle-wall");
            string[] diagnostics={"--steel-preview","--verify-vehicle-momentum","--vehicle-momentum",
                "--verify-vehicle-track-compliance","--vehicle-track-compliance","--verify-vehicle-rubble",
                "--verify-vehicle-rubble-crush","--vehicle-rubble-crush","--vehicle-rubble",
                "--testground-load-only","--t34-shared-playground","--testground-rubble-perf"};
            vehicleWallTrial=!candidate&&!bridgeTrial&&!houseTrial&&!cascadeTrial&&(wallDrive>=0||!Array.Exists(diagnostics,arg=>Array.IndexOf(args,arg)>=0));
            if(!candidate&&!vehicleWallTrial&&!houseTrial&&!cascadeTrial&&!bridgeTrial)ResetWall();
            vehicle=new GroundVehicle(shader,contact=>{
                InspectCrushPush(contact);
                ObserveWallTrialContact(contact);
                RoutePush(contact);
            },FlushPush,ApplyVehicleShellImpact);
            vehicle.ImpactPatch=RouteVehicleImpact;
            vehicle.UnsettledMasonryPanel=collider=>{
                if(!TryPiece(collider,out var piece)||!piece.DrivenMasonryPanel||!piece.Group||piece.Group.mass<=4*piece.Mass)return false;
                var physical=piece.Group.rotation*Quaternion.Inverse(piece.Group.transform.rotation);
                return Mathf.Abs((physical*piece.T.forward).y)<.82f;
            };
            rider=new GroundTankRider();
            walker.AcceptTankLanding=AcceptTankLanding;
            walker.TankJumpPose=ShowTankJump;
            vehicle.IsCourseSurface=collider=>courses.Exists(course=>course.Targets.ContainsKey(collider));
            vehicle.IsSteelSurface=collider=>collider is CapsuleCollider&&
                (steel!=null&&collider.transform.IsChildOf(steel.Root)||
                 collection?.Fence!=null&&collider.transform.IsChildOf(collection.Fence.Root));
            walker.Capsule.gameObject.SetActive(false);
            pitch=14.5f;
            if(impactYard){EnterImpactYard(args);BeginImpactManualSmoke(args);return;} if(lighthouseMode){StartLighthouse(args);return;} if(villageRecipe!=null){StartVillage(args);return;} if(candidate){EnterBuildingCandidate();return;}
            if(bridgeTrial){EnterBridgeTrial(bridge>=0?args[bridge+1]:null);return;}
            if(cascadeTrial){EnterCascadeTrial(cascade>=0?args[cascade+1]:null);return;}
            if(houseTrial){EnterHouseTrial(house>=0?args[house+1]:null);if(house<0)CheckMountedSIfRequested(args);return;}
            if(vehicleWallTrial){EnterVehicleWallTrial(wallDrive>=0?args[wallDrive+1]:null);if(wallDrive<0)CheckMountedSIfRequested(args); if(Array.IndexOf(args,"--plaster-factory")>=0)StartPlasterFactory(args);return;}
            if(Array.IndexOf(args,"--steel-preview")>=0){
                vehicle.Driving=false;
                walker.Capsule.gameObject.SetActive(true);
                walker.Warp(new Vector3(-2.25f,.03f,-4.2f));
                power=5;
                status="左边敲裸钢筋 · 中间敲开混凝土再敲露筋";
                Debug.Log("TESTGROUND_STEEL_PREVIEW on foot");
            }
            Look();
            Debug.Log("TESTGROUND_READY blind collection");
            int momentum=Array.IndexOf(args,"--verify-vehicle-momentum");
            if(momentum>=0){EnterMomentumTrial(args[momentum+1]);return;}
            if(Array.IndexOf(args,"--vehicle-momentum")>=0){EnterMomentumTrial(null);return;}
            int flexible=Array.IndexOf(args,"--verify-vehicle-track-compliance");
            if(flexible>=0){EnterTrackComparison(args[flexible+1]);return;}
            if(Array.IndexOf(args,"--vehicle-track-compliance")>=0){EnterTrackComparison(null);return;}
            int crossing=Array.IndexOf(args,"--verify-vehicle-rubble");
            if(crossing>=0){EnterVehicleRubble(args[crossing+1]);return;}
            int crush=Array.IndexOf(args,"--verify-vehicle-rubble-crush");
            if(crush>=0){EnterVehicleRubble(args[crush+1],true);return;}
            if(Array.IndexOf(args,"--vehicle-rubble-crush")>=0){EnterVehicleRubble(null,true);return;}
            if(Array.IndexOf(args,"--vehicle-rubble")>=0){EnterVehicleRubble(null);return;}
            if(at>=0){proof=true;StartCoroutine(VerifyLoad(args[at+1]));return;}
            int shared=Array.IndexOf(args,"--t34-shared-playground");
            if(shared>=0){proof=true;StartCoroutine(VerifySharedTank(args[shared+1]));return;}
            int rubbleTiming=Array.IndexOf(args,"--testground-rubble-perf");
            if(rubbleTiming>=0){proof=true;StartCoroutine(VerifyRubbleTiming(args[rubbleTiming+1],args[rubbleTiming+2]=="on"));return;}
            vehicle.EnableMomentum();
            vehicle.DriveCap=GroundVehicle.CrawlCap;
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            Debug.Log($"TESTGROUND_FREE_DRIVE momentum={vehicle.HasMomentum} cap={vehicle.DriveCap:F1} recoil={vehicle.RecoilSource}");
        }

        void ApplyVehicleShellImpact(RaycastHit hit,Vector3 direction)
        {
            if(ToyTap(hit.collider,hit.point,direction,34))status="命中 · "+(inspected?.Owner.Root.name??status);
            else status="炮击接触 · 场地";
            Physics.SyncTransforms();
        }

        const float CourseStartX=-11.8f, CourseDeckX=-5.4f, CourseDropX=-2.8f;
        const float LowCourseZ=20.9f, HighCourseZ=17.8f, LowCourseY=.26f, HighCourseY=1.52f;

        void AddVehicleCourse()
        {
            courses.Clear();
            AddLane(LowCourseZ,LowCourseY,"低落差坡道",false);
            AddLane(HighCourseZ,HighCourseY,"高落差坡道",true);
            void AddLane(float z,float y,string name,bool strip)
            {
                var host=new GameObject(name).transform;
                host.SetParent(field,false);
                var concrete=host.gameObject.AddComponent<ConcreteWallRuntime>();
                var recipe=new Specimen.Course(CourseStartX,CourseDeckX,CourseDropX,y,strip);
                concrete.Mount(new Vector3(0,0,z),Quaternion.identity,0,shader,Specimen.Fill.Concrete,course:recipe);
                concrete.RenderRoot.name=name;
                courses.Add(concrete);
            }
        }
        void ResetWall()
        {
            rubble=null;
            ClearPush();
            foreach(var b in flying)Destroy(b.t.gameObject);flying.Clear();
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            collection?.Dispose();
            contacts.Clear();
            field=new GameObject("Test area").transform;
            inspected=null;charge=null;
            wallRuntime=field.gameObject.AddComponent<ConcreteWallRuntime>();
            wallRuntime.Initialize(Vector3.zero,Quaternion.identity,0,shader);
            fixtures.Clear();
            fixtures.Add(wallRuntime);
            steel=MountFixture(Array.IndexOf(Environment.GetCommandLineArgs(),"--material-suite")>=0 ? ImpactSteelMount : new Vector3(-4.5f,0,0),Specimen.Fill.Steel);
            concrete=MountFixture(new Vector3(4.5f,0,0),Specimen.Fill.Concrete);
            cube=vehicleWallTrial||candidate?null:MountFixture(new Vector3(0,0,4.5f),Specimen.Fill.Volume);
            if(vehicleWallTrial||candidate)steel.AdmitBareRodShotColliders();
            collection=new GroundCollection(field,shader,selectedFixtures:vehicleWallTrial||candidate);
            if(!vehicleWallTrial&&!candidate)AddVehicleCourse();
            foreach(var specimen in StrandSpecimens())specimen.RebarFloorY=0;
            Physics.SyncTransforms();
            AddPushMarks();
        }
        Specimen MountFixture(Vector3 position,Specimen.Fill fill)
        {
            var host=new GameObject(fill.ToString()).transform;
            host.SetParent(field,false);
            var runtime=host.gameObject.AddComponent<ConcreteWallRuntime>();
            runtime.Mount(position,Quaternion.identity,0,shader,fill);
            fixtures.Add(runtime);
            return runtime.Wall;
        }
        bool TryPiece(Collider collider,out Specimen.Piece piece)
        {
            if(collider){
                foreach(var fixture in fixtures)
                    if(fixture.Targets.TryGetValue(collider,out piece))return true;
                foreach(var course in courses)
                    if(course.Targets.TryGetValue(collider,out piece))return true;
                if(collection!=null&&collection.TryPiece(collider,out piece))return true;
            }
            piece=null;
            return false;
        }
        bool TrySample(Collider collider,out GroundCollection.Entry entry)
        {
            if(collider&&collection!=null)return collection.TryGet(collider,out entry);
            entry=null;return false;
        }
        bool TryRebarContact(Collider collider,Vector3 point,out Specimen.StrandHit hit)
        {
            hit=default;
            if(!collider)return false;
            if(steel!=null&&collider.transform.IsChildOf(steel.Root))return steel.TryContactStrand(collider,point,out hit);
            if(glassPane!=null&&collider.transform.IsChildOf(glassPane.Steel.Root))return glassPane.Steel.TryContactStrand(collider,point,out hit);
            if(TryLighthouseFrameContact(collider,point,out hit))return true;
            var fence=collection?.Fence;
            return fence!=null&&collider.transform.IsChildOf(fence.Root)&&fence.TryContactStrand(collider,point,out hit);
        }
        IEnumerable<Specimen> StrandSpecimens()
        {
            foreach(var fixture in fixtures)yield return fixture.Wall;
            if(collection?.Fence!=null)yield return collection.Fence;
        }
        float FixtureTime=>tick*Time.fixedDeltaTime;
        void HitSample(GroundCollection.Entry sample,Vector3 point,Vector3 direction,int strength)
        {
            collection.Hit(sample,point,direction,strength,FixtureTime);
            inspected=null;
            status=sample.Id;
        }
        bool PickStrand(Vector3 origin,Vector3 direction,float radius,float limit,out Specimen.StrandHit hit)
        {
            hit=default;
            bool found=false;
            foreach(var specimen in StrandSpecimens()){
                if(!specimen.TryPickStrand(origin,direction,radius,limit,out var candidate))continue;
                found=true;hit=candidate;limit=candidate.Distance;
            }
            return found;
        }
        Vector3 AimPoint(Ray ray)
        {
            bool solid=Physics.Raycast(ray,out var hit,35f,~((1<<2)|RegisteredTankBoarding.ContactMask),QueryTriggerInteraction.Ignore);
            if(PickStrand(ray.origin,ray.direction,.014f,solid?hit.distance:35f,out var link))return link.Point;
            return solid?hit.point:ray.GetPoint(35f);
        }
        void Look()
        {
            if(impactYard&&impactSideView&&vehicle.Driving){LookAtImpactLane();return;}
            if(firstPerson)
            {
                chaseDistance=float.PositiveInfinity;
                if(vehicle!=null && vehicle.Driving)
                {
                    var forward=Quaternion.Euler(0,vehicle.Heading,0)*Vector3.forward;
                    eye.transform.SetPositionAndRotation(vehicle.SeatFoot+Vector3.up*.87f+forward*.24f,
                        Quaternion.LookRotation(forward));
                }
                else
                {
                    var feet=boardingElapsed>=0?RegisteredTankBoarding.Descend(boardingFrom,vehicle.SeatFoot,boardingElapsed):walker.Foot;
                    eye.transform.SetPositionAndRotation(feet+Vector3.up*.97f,Quaternion.Euler(pitch,yaw,0));
                }
                return;
            }
            if(vehicle!=null&&vehicle.Driving){
                var orbit=Quaternion.Euler(0,vehicle.Heading,0);
                var pivot=vehicle.Position+Vector3.up*1.06f;
                var lookAt=pivot+orbit*Vector3.forward*1.35f;
                var chaseOffset=orbit*new Vector3(.75f,2.68f,-5.35f);
                Vector3 viewPosition=ResolveChaseCamera(pivot,lookAt+chaseOffset);
                eye.transform.SetPositionAndRotation(viewPosition,Quaternion.LookRotation(lookAt-viewPosition));
                return;
            }
            chaseDistance=float.PositiveInfinity;
            var turn=Quaternion.Euler(0,yaw,0);
            var rotation=Quaternion.Euler(pitch,yaw,0);
            var shoulder=walker.Foot+Vector3.up*1.27f;
            var offset=turn*new Vector3(.52f,.40f,-2.82f);
            float distance=offset.magnitude;
            if(Physics.SphereCast(shoulder,.10f,offset.normalized,out var hit,distance,~(1<<2),QueryTriggerInteraction.Ignore))
                distance=Mathf.Max(.12f,hit.distance-.075f);
            eye.transform.SetPositionAndRotation(shoulder+offset.normalized*distance,rotation);
        }

        Vector3 ResolveChaseCamera(Vector3 pivot,Vector3 desired)
        {
            bool Blocked(Vector3 point)=>Physics.CheckSphere(point,ChaseRadius,ChaseMask,QueryTriggerInteraction.Ignore);
            // A falling brick can already overlap the start volume. In that case
            // use a clear origin above the chassis before running any sweep.
            for(int i=0;i<5&&Blocked(pivot);i++)pivot+=Vector3.up*.38f;
            if(Blocked(pivot))return eye.transform.position;
            var offset=desired-pivot;
            float distance=offset.magnitude;
            if(distance<.001f)return pivot;
            var direction=offset/distance;
            float allowed=Physics.SphereCast(pivot,ChaseRadius,direction,out var block,distance,ChaseMask,QueryTriggerInteraction.Ignore)
                ?Mathf.Max(0,block.distance-.06f):distance;
            chaseDistance=Mathf.Min(allowed,Mathf.MoveTowards(chaseDistance,allowed,Time.deltaTime*10f));
            var view=pivot+direction*chaseDistance;
            return Blocked(view)?pivot:view;
        }
        bool AcceptTankLanding(Vector3 before,Vector3 actual,float rise)
        {
            if(vehicle.Driving || !vehicle.TryBoard(before,actual,rise,out boardingFrom))return false;
            FlushPush();
            boardingElapsed=0;
            walker.Capsule.gameObject.SetActive(false);
            status="乘员入舱";
            Debug.Log(FormattableString.Invariant($"T34_SHARED_BOARDING hatch-cross from={boardingFrom:F5} seat={vehicle.SeatFoot:F5}"));
            return true;
        }

        void ShowTankJump(int elapsed)
        {
            walker.ShowPrototype(elapsed<0&&!firstPerson);
            if(elapsed<0||firstPerson)rider.Hide();
            else rider.Air(walker.Foot,elapsed,eye);
        }

        void AnimateTankBoarding()
        {
            if(boardingElapsed>=0)
            {
                var seat=vehicle.SeatFoot;
                if(firstPerson)rider.Hide();
                else rider.Boarding(RegisteredTankBoarding.Descend(boardingFrom,seat,boardingElapsed),boardingElapsed,eye);
                if(boardingElapsed++==RegisteredTankBoarding.DescentTicks+rider.RecoveryTicks)
                {
                    boardingElapsed=-1;
                    riderSeated=true;
                    vehicle.Driving=true;
                    status="T-34 · 驾驶";
                    Debug.Log("T34_SHARED_BOARDING seat-recovered");
                }
            }
            else if(riderSeated)
            {
                if(vehicle.PassengerVisible&&!firstPerson)rider.Seated(vehicle.SeatFoot,eye);
                else rider.Hide();
            }
        }

        void Update()
        {
            if(layerTrial){LayerInput();return;}
            if(accessProof)return;
            if(impactYard&&ImpactYardInput())return;
            if(yardMode){CourtyardInput();return;}
            if(seamMode){if(spanMode)SpanInput();else SeamInput();return;}
            if(bridgeTrial){UpdateBridgeTrial();return;}
            if(cascadeTrial){UpdateCascadeTrial();return;}
            if(houseTrial){UpdateHouseTrial();return;}
            if(connectionTrial){UpdateConnectionTrial();return;}
            if(supportTrial){UpdateSupportTrial();return;}
            if(vehicleWallTrial){UpdateVehicleWallTrial();return;}
            if(momentumTrial){UpdateMomentumTrial();return;}
            if(rubbleCrossingMode){UpdateVehicleRubble();return;}
            if(proof)return;
            if(villageRecipe==null && candidate&&CandidateInput())return;
            if(Input.GetKeyDown(KeyCode.V))
            {
                firstPerson=!firstPerson;
                walker.ShowPrototype(!firstPerson);
                if(firstPerson)rider.Hide();
                Look();
            }
            if(boardingElapsed>=0){if(firstPerson)Look();return;}
            var m=Input.mousePosition;
            if(Input.GetKeyDown(KeyCode.E)&&vehicle.Driving)ExitGroundVehicle();
            if(!vehicle.Driving && Input.GetKeyDown(KeyCode.H) && Vector3.Distance(walker.Foot,vehicle.Position)<3.1f)
                vehicle.ToggleHatch();
            if(vehicle.Driving){
                if(Input.GetKeyDown(KeyCode.R))StartAgain();
                if(Input.GetKeyDown(KeyCode.Alpha1))vehicle.DriveCap=GroundVehicle.CrawlCap;
                if(Input.GetKeyDown(KeyCode.Alpha2))vehicle.DriveCap=GroundVehicle.FastCap;
                Look();
                float throttle=(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0);
                float steer=(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
                bool fieldPointer=m.y<Screen.height-85&&m.y>64;
                var target=eye.ScreenPointToRay(m);
                vehicle.Input(throttle,steer,AimPoint(target),fieldPointer&&Input.GetMouseButtonDown(0),
                    Input.GetKeyDown(KeyCode.H),Input.GetKey(KeyCode.Space));
                return;
            }
            if(Input.GetMouseButton(1)){
                yaw+=Input.GetAxisRaw("Mouse X")*2.5f;pitch=Mathf.Clamp(pitch-Input.GetAxisRaw("Mouse Y")*2,-60,75);
            }
            float x=(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
            float z=(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0);
            Vector3 move=Quaternion.Euler(0,yaw,0)*new Vector3(x,0,z);
            bool pushing=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
            Look();
            var scroll=Input.mouseScrollDelta.y;
            if(scroll!=0)power=Mathf.Clamp(power+(scroll>0?1:-1),1,10);
            walker.Input(new Vector2(move.x,move.z),Input.GetKeyDown(KeyCode.Space),pushing,power);
            if(Input.GetKeyDown(KeyCode.R))StartAgain();
            var ray=eye.ScreenPointToRay(m);pointed=null;
            bool overInspector=(fullPlaster && m.x>=12 && m.x<=476 && Screen.height-m.y>=119 && Screen.height-m.y<=149) || (m.x>=12 && m.x<=166 && Screen.height-m.y>=76 && Screen.height-m.y<=110) || m.x>=16&&m.x<=153&&Screen.height-m.y>=84&&Screen.height-m.y<=119;
            bool onField=!MaterialControlAt(m.x,Screen.height-m.y) && m.y<Screen.height-85&&m.y>64&&!overInspector&&
                !(RubbleControlsVisible()&&RubblePanel.Contains(new Vector2(m.x,Screen.height-m.y)));
            if(onField){
                bool solid=Physics.Raycast(ray,out var focus,35f,~(1<<2));
                if(PickStrand(ray.origin,ray.direction,.008f,solid?focus.distance:35f,out var link))
                    pointed=$"{link.Piece.Owner.Root.name} · 钢筋 #{link.BarId}    滚轮调档 · 绕到反侧可扳回";
                else if(solid&&TryPiece(focus.collider,out var picked))pointed=picked.Owner.Describe(picked);
                else if(solid&&TrySample(focus.collider,out var sample))pointed=sample.Id;
            }
            if(onField&&!replaying){
                if(!pushing)walker.Aim(AimPoint(ray));
                if(candidate?Input.GetMouseButton(0)&&Time.time>=repeatBallAt:Input.GetMouseButtonDown(0)){
                    walker.Queue(ray,power,0);repeatBallAt=Time.time+.15f;
                }
                if(Input.GetKeyDown(KeyCode.G))walker.Queue(ray,power,1);
                if(Input.GetKeyDown(KeyCode.Alpha1)||Input.GetKeyDown(KeyCode.Keypad1))
                    walker.Queue(ray,power,2);
            }
        }
        void ExitGroundVehicle()
        {
            vehicle.Driving=false;
            FlushPush();
            riderSeated=false;
            rider.Hide();
            walker.ShowPrototype(!firstPerson);
            walker.Capsule.gameObject.SetActive(true);
            walker.Warp(vehicle.ExitPoint());
            yaw=vehicle.Heading;pitch=14.5f;
            status="步行 · H 开盖，跳进舱口可上车";
        }

        void AimAction(Ray ray,int level,int action)
        {
            int tool=action==2&&charge?3:action;
            var origin=action==2?ray.origin:ray.origin+ray.direction*.12f;
            Record(origin,ray.direction,level,1,tool);
        }
        void Record(Vector3 origin,Vector3 dir,int strength,int scale=0,int tool=0)
        {
            if(record.Count>=ShotCap){status="本轮记录已满，可重放或新开一轮。";return;}
            if(record.Count==0)recordOrigin=tick;
            var s=new Shot{number=record.Count+1,tick=tick-recordOrigin,power=strength,scale=scale,tool=tool,origin=origin,direction=dir.normalized};
            record.Add(s);Spawn(s);
        }
        void Spawn(Shot s){
            if(s.tool>=2){UsePatch(s);return;}
            var g=Shape(PrimitiveType.Sphere,s.origin,Vector3.one*(s.tool==1?.16f:.084f),s.tool==1?lampPaint:ballPaint,false,field);
            if(s.scale==1&&s.power==10&&s.tool==0){
                g.transform.rotation=Quaternion.LookRotation(s.direction);g.transform.localScale=new Vector3(.055f,.055f,.45f);
                var side=g.transform.right;
                foreach(float sign in new[]{-1f,1f}){
                    var sleeve=Shape(PrimitiveType.Cube,s.origin+s.direction*.68f+side*sign*.08f,new Vector3(.04f,.07f,.15f),accentPaint,false,field);
                    sleeve.transform.rotation=g.transform.rotation;
                    var fx=sleeve.AddComponent<Rigidbody>();fx.linearVelocity=s.direction*.55f+side*sign*1.7f;
                    fx.angularVelocity=g.transform.up*(sign*5);Destroy(sleeve,.28f);
                }
            }
            flying.Add(new Ball{t=g.transform,shot=s,velocity=s.direction*6.5f+Vector3.up*2f});
        }
        void StartAgain()
        {
            if(villageRecipe!=null||factoryPlaster){UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.name);return;} record.Clear();replaying=false;if(candidate){ResetCandidate();return;}ResetWall();status="已复位。";
            if(vehicle!=null&&vehicle.Driving)vehicle.Reset();
        }
        void Replay()
        {
            if(record.Count==0)return;
            if(candidate)ResetCandidate();else ResetWall();replaying=true;nextShot=0;replayTick=tick+1;
            recordOrigin=replayTick;status="按原出手位置、方向、力度和时间重放。";
        }
        void FixedUpdate()
        {
            if(layerTrial){AdvanceLayerTrial();return;}
            if(candidate&&!candidateReady || accessProof&&!accessStepping)return;
            if(yardMode){if(!yardProof)WalkYard(Time.fixedDeltaTime);return;}
            if(seamMode){if(seamOutput==null){if(spanMode)SpanStep();else SeamStep();}return;}
            if(bridgeTrial){if(bridgeProof==null)StepBridgeTrial();return;}
            if(cascadeTrial){if(cascadeProof==null)StepCascadeTrial();return;}
            if(houseTrial){if(houseProof==null)StepHouseTrial();return;}
            if(connectionTrial){if(connectionProof==null)StepConnectionTrial();return;}
            if(supportTrial){if(supportProof==null)StepSupportTrial();return;}
            if(vehicleWallTrial){if(vehicleWallProof==null)StepVehicleWallTrial(Time.fixedDeltaTime);return;}
            if(momentumTrial){if(momentumProof==null)StepMomentum(Time.fixedDeltaTime);return;}
            if(rubbleCrossingMode){AdvanceVehicleRubble();return;}
            tick++;FollowPatch();
            UpdateRubble();
            if(impactYard)wallDriveSample.SettleMasonry(Time.fixedDeltaTime,FixtureTime,vehicle.Driving?vehicle.Pushing:walker.WantsPush);
            if(!proof)collection?.Pose(FixtureTime,vehicle.Driving?vehicle.Pushing:walker.WantsPush);
            if(!proof)vehicle.Fixed(Time.fixedDeltaTime,c=>candidate?vehicle.IsSteelSurface(c):c.transform.IsChildOf(steel.Root));
            if(impactYard)StepImpactTrackPressure(); else if(factoryPlaster)AdvanceFactoryWallPressure();
            if(!proof)AnimateTankBoarding();
            if((!proof&&!vehicle.Driving&&boardingElapsed<0)||verifyWalker)walker.Advance(Time.fixedDeltaTime,AimPoint,(sight,level,action)=>{
                if(!replaying)AimAction(sight,level,action);
            });
            if(replaying)while(nextShot<record.Count&&record[nextShot].tick<=tick-replayTick)Spawn(record[nextShot++]);
            StepFactoryTake();
            StepGroundBalls();
            if(factoryPlaster){connectionStep++;StepFacade();} if(replaying&&nextShot==record.Count&&flying.Count==0){replaying=false;status="重放结束 · 可继续试敲";}
            if(lighthouseMode)StepLighthouse();else if(villageRecipe!=null)StepVillage();else if(candidate)StepCandidateWorld();else if(ownsMasonryPhysics)SimulateMasonryPhysics(Time.fixedDeltaTime,(impactYard&&accessProof||impactPhysicsObserved!=null)?(Action<float>)ObserveImpactSubstep:ObserveFactoryWallSubstep());
        }
        void StepGroundBalls()
        {
            for(int i=0;i<flying.Count;){
                var b=flying[i];
                if(b.shot.tool==1){
                    if(!AdvanceLamp(b)){i++;continue;}
                    Destroy(b.t.gameObject);flying.RemoveAt(i);continue;
                }
                int force=b.shot.scale==1?Dial(b.shot.power):b.shot.power;
                float step=(7+2.5f*b.shot.power)*Time.fixedDeltaTime;
                // Start at the eye near plane; exclude the player's capsule from ball queries.
                long query=System.Diagnostics.Stopwatch.GetTimestamp();
                bool solid=Physics.SphereCast(b.t.position,.042f,b.shot.direction,out var hit,step,~(1<<2),QueryTriggerInteraction.Ignore);
                // Include the backing contact point at the end of the ball sweep.
                float coatingLimit=solid?Mathf.Clamp(Vector3.Dot(hit.point-b.t.position,b.shot.direction),hit.distance,hit.distance+.042f):step;
                Specimen.StrandHit link=default;
                bool bare=PickStrand(b.t.position,b.shot.direction,.042f,solid?hit.distance:step,out link)&&
                    (!solid||link.Distance+.0001f<hit.distance);
                CutTransparentPlaster(b,bare?link.Distance:coatingLimit,force);
                if(!bare&&solid)bare=TryRebarContact(hit.collider,hit.point,out link);
                b.queryTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-query;
                if(bare||solid){
                    bool through=b.shot.scale==1&&b.shot.power==10&&!bare;
                    // Entry damage can replace this collider before the depth query.
                    bool entered=through&&ToySurface(hit.collider);
                    var entryPiece=entered&&TryPiece(hit.collider,out var entry)?entry:null;
                    var piece=link.Piece;
                    if(bare||TryPiece(hit.collider,out piece)){
                        var struck=piece.Owner;
                        var point=bare?link.Point:hit.point;
                        long bytes=GC.GetAllocatedBytesForCurrentThread();
                        long stamp=System.Diagnostics.Stopwatch.GetTimestamp();
                        if(bare)struck.StrikeStrand(link,b.shot.direction,force);
                        else struck.Strike(piece,point,b.shot.direction,force);
                        if(layerTrial)LayerBallHit(b.shot,piece,point,false);
                        double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-stamp)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                        bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
                        contacts.Add(new Contact{shot=b.shot.number,tick=tick-recordOrigin,piece=piece.Id,target=struck.Root.name,anchored=!piece.Group,
                            strikeMs=ms,managedBytes=bytes,bar=bare?link.BarId:-1,queryMs=b.queryTicks*1000.0/System.Diagnostics.Stopwatch.Frequency,
                            shell=piece.Shell,core=piece.Core,point=point,chipVolume=piece.ChipVolume,liveBars=struck.LiveBars(piece),steelHeld=struck.SteelHeld(piece)});
                        inspected=piece;
                        status=struck.Root.name+(bare?"  ·  钢筋 "+link.BarId:"  ·  碎片 "+piece.Id)+(piece.Group?"  已失撑":"  仍有连接");
                        Physics.SyncTransforms();
                    }else if(candidate&&CandidatePierHit(hit.collider,hit.point,b.shot.direction,force)){
                        status="箍筋柱 · 已命中";
                    }else if((glassPane!=null&&glassPane.Hit(hit,b.shot.direction,force)) || HitLighthouseGlass(hit,b.shot.direction,force)){
                        contacts.Add(new Contact{shot=b.shot.number,tick=tick-recordOrigin,piece=-1,target=GlassPane.Id,point=hit.point});
                        Physics.SyncTransforms();
                    }else if(TrySample(hit.collider,out var sample)){
                        HitSample(sample,hit.point,b.shot.direction,force);
                        contacts.Add(new Contact{shot=b.shot.number,tick=tick-recordOrigin,piece=-1,target=sample.Id,point=hit.point});
                    }else contacts.Add(new Contact{shot=b.shot.number,tick=tick-recordOrigin,piece=-1,target="场地"});
                    if(through)ThroughFlash(b,hit,entered,entryPiece);
                }else if(++b.age<160){b.t.position+=b.shot.direction*step;i++;continue;}
                else contacts.Add(new Contact{shot=b.shot.number,tick=tick-recordOrigin,piece=-1,target="飞出"});
                Destroy(b.t.gameObject);flying.RemoveAt(i);
            }
        }
        void DrawStrandOverlay()
        {
            if(Event.current.type!=EventType.Repaint)return;
            var style=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=17,fontStyle=FontStyle.Bold};
            foreach(var bar in inspected.Owner.Strands(inspected)){
                Vector3 v=eye.WorldToScreenPoint(bar.World);
                if(v.z<eye.nearClipPlane)continue;
                bool alive=bar.Remaining>0;
                var rect=new Rect(v.x-10,Screen.height-v.y-10,20,20);
                style.normal.textColor=Color.black;
                GUI.Label(new Rect(rect.x+1,rect.y+1,20,20),alive?"●":"×",style);
                style.normal.textColor=alive?new Color(.43f,.96f,.85f):new Color(1,.64f,.35f);
                GUI.Label(rect,alive?"●":"×",style);
            }
            GUI.Box(new Rect(161,84,320,35),$"墙片 #{inspected.Id}     ● 仍连接     × 已断");
        }
        void OnGUI()
        {
            if(impactYard){DrawImpactYard();return;} if(lighthouseMode){DrawLighthouse();return;} if(factoryPlaster){DrawVillagePlaster();return;}
            if(layerTrial){DrawLayerTrial();return;}
            if(villageRecipe!=null){DrawVillage();return;} if(candidate){DrawCandidate();return;}
            if(yardMode){GUI.Box(new Rect(12,12,430,36),"三门小院    WASD 走场    H 显隐屋顶    Tab 全景");return;}
            if(seamMode){if(spanMode)DrawSpan();else DrawSeam();return;}
            if(bridgeTrial){DrawBridgeTrial();return;}
            if(cascadeTrial){DrawCascadeTrial();return;}
            if(houseTrial){DrawHouseTrial();return;}
            if(connectionTrial){DrawConnectionTrial();return;}
            if(supportTrial){DrawSupportTrial();return;}
            if(vehicleWallTrial){DrawVehicleWallTrial();return;}
            if(momentumTrial){DrawMomentumTrial();return;}
            if(rubbleCrossingMode){DrawVehicleRubble();return;}
            if(!eye)return;
            GUI.skin.font=font;GUI.skin.button.fontSize=15;GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(10,10,Mathf.Min(Screen.width-20,810),67),"");
            bool driving=vehicle!=null&&vehicle.Driving;
            GUI.Label(new Rect(23,14,780,26),driving
                ?$"TESTGROUND     T‑34     实速 {Mathf.Abs(vehicle.RoadSpeed):F1} m/s     限速 {vehicle.DriveCap:F1} m/s"
                :$"TESTGROUND     材质盲评     力度 {power} / 10{(power==10?" · 穿甲弹":"")}     已录 {record.Count} 次");
            GUI.Label(new Rect(23,43,780,25),driving
                ?"WASD 驾驶   空格刹车   1 慢  2 快   左键开火   E 下车   H 舱盖   V 视角   R 复位"
                :"WASD 移动   Shift 顶推   左键发球   滚轮调档   G 手雷   1 C4   H 开盖   跳进舱口上车   V 视角");
            if(GUI.Button(new Rect(16,84,137,35),inspectBars?"收起连接标记":"显示连接标记"))inspectBars=!inspectBars;
            if(inspectBars&&inspected!=null)DrawStrandOverlay();
            float y=Screen.height-54;
            GUI.enabled=record.Count>0&&!replaying;
            if(GUI.Button(new Rect(12,y,116,40),"重放本轮"))Replay();
            GUI.enabled=true;
            if(GUI.Button(new Rect(136,y,86,40),"复位全场"))StartAgain();
            GUI.Box(new Rect(230,y,Screen.width-240,40),"");
            GUI.Label(new Rect(240,y+6,Screen.width-252,34),pointed??status);
            if(steel!=null&&Event.current.type==EventType.Repaint)DrawFixtureLabels();
            DrawRubbleControls();
        }
        void DrawFixtureLabels()
        {
            var style=new GUIStyle(GUI.skin.box){fontSize=14};
            void Label(Transform root,string title,float height,float width){
                var point=eye.WorldToScreenPoint(root.position+Vector3.up*height);
                if(point.z<=eye.nearClipPlane||point.y>Screen.height-122||point.y<66)return;
                var bounds=new Rect(point.x-width*.5f,Screen.height-point.y-15,width,25);
                GUI.Box(bounds,title,style);
            }
            Label(steel.Root,"纯钢筋",1.82f,90);
            Label(wall.Root,"原钢筋混凝土墙",1.82f,128);
            Label(concrete.Root,"纯混凝土",1.82f,90);
            if(cube!=null)Label(cube.Root,"三维配筋立方体",2.12f,140);
            if(collection!=null)foreach(var entry in collection.Entries){
                string title=entry.Id switch{
                    "P"=>"P · 砖柱",
                    "S" when vehicleWallTrial=>"S · 砖墙",
                    "E" when vehicleWallTrial=>"E · 铁栅栏",
                    _=>entry.Id
                };
                Label(entry.Root,title,entry.LabelHeight,title.Length>1?86:32);
            }
        }
        void OnDestroy()
        {
            DisposeVehiclePlasterContacts();
            houseKit?.Dispose();
            if(ownsMasonryPhysics)Physics.simulationMode=previousSimulationMode;
            collection?.Dispose();
        }
    }
}
