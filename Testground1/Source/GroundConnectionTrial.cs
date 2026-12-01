using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class ConnectionLayout
        {
            public string schema,units,axis,material;
            public CadMember[] members;
            public ConnectionSeat[] bearings;
            public HouseWall[] masonry;
            public float frontM,rearM,leftLaneX,rightLaneX;
        }

        [Serializable] sealed class ConnectionSeat
        {
            public string support,deck;
            public float x0,x1,z0,z1,seatY;
        }

        sealed class SpliceCase
        {
            internal readonly string Name;
            internal readonly float DeckStrength;
            internal readonly ConcreteSplice.Anchorage[] Anchors;
            internal SpliceCase(string name,float deckStrength,params ConcreteSplice.Anchorage[] anchors)
            {Name=name;DeckStrength=deckStrength;Anchors=anchors;}
        }

        [Serializable] sealed class SpliceResult
        {
            public string id,failure;
            public float deckDepthM,columnDepthM,hookM,deckCapacityN,columnCapacityN,peakForceN,failureForceN;
            public int startDeckPiece,startColumnPiece,failureStep;
        }

        [Serializable] sealed class PullResult
        {
            public string name;
            public float deckStrength,slabMass,forceAtReleaseN,forceAtLiftN,heldDisplacementM,rightDeckDriftM;
            public int releaseStep,liftStep;
            public SpliceResult[] rods;
        }

        [Serializable] sealed class StrengthHit
        {
            public float strength,slabMass;
            public int hitPiece,openedBonds;
            public Vector3 point;
        }

        [Serializable] sealed class ConnectedCollapseResult
        {
            public int hits,freeColumnPieces,initialRods,rodsStillConnected;
            public float lostConcreteBond,leftDropM,rightDropM,leftTiltDeg,rightTiltDeg,peakSpliceForceN;
            public SpliceResult[] rods;
            public bool passed;
        }

        [Serializable] sealed class ConnectionReport
        {
            public string layoutSha256;
            public float stepSeconds;
            public PullResult[] pull;
            public StrengthHit[] strengthHits;
            public ConnectedCollapseResult collapse;
            public bool passed;
        }

        static readonly ConcreteSplice.Anchorage Shallow=new(.045f,.060f,0);
        static readonly ConcreteSplice.Anchorage Hooked=new(.15f,.20f,.08f);
        static readonly SpliceCase SingleHooked=new("hooked",1,Hooked);
        static readonly SpliceCase Mixed=new("mixed",1,Shallow,Hooked);
        readonly Dictionary<string,ConcreteWallRuntime> connectionMembers=new();
        readonly List<ConcreteSplice> connectionRods=new();
        readonly HashSet<ConcreteSplice> loadedRods=new();
        readonly Specimen.Piece[] connectionDecks=new Specimen.Piece[2];
        ConnectionLayout connectionLayout;
        string connectionLayoutSha,connectionProof;
        bool connectionTrial;
        int connectionStep;
        float nextConnectionHit;

        void EnterConnectionTrial(string proofPath)
        {
            connectionTrial=true;
            connectionProof=proofPath;
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            eye.fieldOfView=40;
            var camera=new Vector3(4.1f,3.7f,-10.6f);
            eye.transform.SetPositionAndRotation(camera,Quaternion.LookRotation(new Vector3(0,.61f,0)-camera));
            LoadConnectionLayout("connections","material-testground-connections.v1");
            if(proofPath==null)ResetConnectionTrial(SingleHooked);
            else StartCoroutine(VerifyConnectionTrial());
            Debug.Log("TESTGROUND_CONNECTIONS_READY two CAD bays");
        }

        void LoadConnectionLayout(string directory,string schema)
        {
            var bytes=File.ReadAllBytes(Path.Combine(Application.dataPath,"..","Testground2",directory,"layout.json"));
            using var sha=SHA256.Create();
            connectionLayoutSha=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            connectionLayout=JsonUtility.FromJson<ConnectionLayout>(System.Text.Encoding.UTF8.GetString(bytes));
            if(connectionLayout?.schema!=schema||connectionLayout.units!="m"||
               connectionLayout.axis!="unity-y-up"||connectionLayout.material!="testground-1/plain-concrete"||
               connectionLayout.members?.Length!=5||connectionLayout.bearings?.Length!=4)
                throw new InvalidDataException("The two-bay splice layout has a different contract.");
        }

        void ResetConnectionTrial(SpliceCase profile)
        {
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            field=new GameObject("Testground 2 / Concrete connections").transform;
            connectionMembers.Clear();
            connectionRods.Clear();
            loadedRods.Clear();
            connectionStep=0;
            nextConnectionHit=0;
            AssembleConnectionBays(profile,Vector3.zero);
        }

        void AssembleConnectionBays(SpliceCase profile,Vector3 origin,float heading=0)
        {
            var rotation=Quaternion.Euler(0,heading,0);
            foreach(var member in connectionLayout.members){
                bool deck=member.role=="deck";
                var host=new GameObject(member.id);
                host.transform.SetParent(field,false);
                var runtime=host.AddComponent<ConcreteWallRuntime>();
                connectionMembers.Add(member.id,runtime);
                var mount=deck?member.Centre-Vector3.forward*member.depth*.5f:member.Centre-Vector3.up*member.height*.5f;
                var size=deck?new Vector3(member.width,member.depth,member.height):member.Size;
                runtime.Mount(origin+rotation*mount,rotation*(deck?Quaternion.Euler(90,0,0):Quaternion.identity),0,shader,Specimen.Fill.Concrete,
                    concreteDimensions:size,concreteStrength:member.id=="left-deck"?profile.DeckStrength:1);
                if(deck){
                    runtime.Wall.ReleaseWholeConcretePanel();
                    connectionDecks[member.id=="left-deck"?0:1]=runtime.Wall.ConcreteAtRest(origin+rotation*member.Centre);
                }
            }
            foreach(var seat in connectionLayout.bearings){
                bool loaded=seat.support=="centre"&&seat.deck=="left-deck";
                var anchors=loaded?profile.Anchors:seat.deck=="right-deck"?new[]{Hooked}:Array.Empty<ConcreteSplice.Anchorage>();
                var rectangle=new Vector2(seat.x1-seat.x0,seat.z1-seat.z0);
                if(rectangle.x<=0||rectangle.y<=0||anchors.Length>2)throw new InvalidDataException("Invalid splice seat.");
                bool alongX=rectangle.x>=rectangle.y;
                var axis=rotation*(alongX?Vector3.right:Vector3.forward);
                float span=alongX?rectangle.x:rectangle.y;
                var centre=origin+rotation*new Vector3((seat.x0+seat.x1)*.5f,seat.seatY,(seat.z0+seat.z1)*.5f);
                var top=connectionMembers[seat.deck];
                for(int i=0;i<anchors.Length;i++){
                    float offset=anchors.Length==1?0:(i==0?-1:1)*span*.25f;
                    var rod=new ConcreteSplice($"{seat.support}/{seat.deck}/{i+1}",top.Wall,connectionMembers[seat.support].Wall,
                        centre+axis*offset,offset>0?-axis:axis,anchors[i],field,top.BareSteel);
                    connectionRods.Add(rod);
                    if(loaded)loadedRods.Add(rod);
                }
            }
            Physics.SyncTransforms();
        }

        void StepConnectionTrial()
        {
            foreach(var rod in connectionRods)rod.Prepare(connectionStep);
            ConcreteContactPhysics.Step(Time.fixedDeltaTime);
            foreach(var rod in connectionRods){rod.ReadLoad(connectionStep);rod.Draw();}
            connectionStep++;
        }

        bool StrikeConnection(Ray ray,ConcreteWallRuntime expected=null)
        {
            if(!Physics.Raycast(ray,out var hit,24,~(1<<2),QueryTriggerInteraction.Ignore))return false;
            var owner=connectionMembers.Values.FirstOrDefault(member=>member.Targets.ContainsKey(hit.collider));
            return owner&&(!expected||owner==expected)&&StrikeConcretePatch(owner,hit,ray.direction);
        }

        void UpdateConnectionTrial()
        {
            if(connectionProof!=null)return;
            if(Input.GetKeyDown(KeyCode.R))ResetConnectionTrial(SingleHooked);
            if(Input.GetMouseButton(0)&&Time.time>=nextConnectionHit){
                StrikeConnection(eye.ScreenPointToRay(Input.mousePosition));
                nextConnectionHit=Time.time+.12f;
            }
        }

        void DrawConnectionTrial()
        {
            GUI.skin.font=font;
            GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(12,12,635,90),"");
            GUI.Label(new Rect(25,20,600,26),"Testground 2 · 两跨共用柱 · 局部插筋");
            GUI.Label(new Rect(25,48,600,26),"按住左键敲击构件    R 复位");
            GUI.Label(new Rect(25,74,600,24),$"有效插筋 {connectionRods.Count(rod=>rod.Connected)} / {connectionRods.Count}");
        }

        static SpliceResult DescribeSplice(ConcreteSplice rod)=>new(){id=rod.Id,deckCapacityN=rod.DeckCapacity,
            deckDepthM=rod.Specification.DeckDepth,columnDepthM=rod.Specification.ColumnDepth,hookM=rod.Specification.Hook,
            columnCapacityN=rod.ColumnCapacity,startDeckPiece=rod.DeckPiece,startColumnPiece=rod.ColumnPiece,
            failure=rod.Failure??"",failureStep=rod.FailureStep,peakForceN=rod.PeakForce,failureForceN=rod.FailureForce};

        PullResult PullConnection(SpliceCase profile)
        {
            ResetConnectionTrial(profile);
            for(int i=0;i<45;i++)StepConnectionTrial();
            var active=loadedRods.OrderBy(rod=>rod.Id,StringComparer.Ordinal).ToArray();
            var readings=active.Select(DescribeSplice).ToArray();
            var board=connectionDecks[0].Group;
            var neighbour=connectionDecks[1].Group;
            var start=board.worldCenterOfMass;
            var rightStart=neighbour.worldCenterOfMass;
            var direction=new Vector3(-.12f,1,0).normalized;
            var result=new PullResult{name=profile.Name,deckStrength=profile.DeckStrength,slabMass=board.mass,
                rods=readings,releaseStep=-1,liftStep=-1};
            for(int i=0;i<225;i++){
                float force=i*45f;
                board.AddForce(direction*force);
                StepConnectionTrial();
                if(result.releaseStep<0&&active.Length>0&&active.All(rod=>rod.Failure!=null)){
                    result.forceAtReleaseN=force;
                    result.releaseStep=connectionStep-1;
                }
                if(result.liftStep<0&&board.worldCenterOfMass.y-start.y>.09f){
                    result.forceAtLiftN=force;
                    result.liftStep=connectionStep-1;
                }
                if(result.liftStep>=0&&(active.Length==0||result.releaseStep>=0))break;
                if(active.Length>0&&result.releaseStep<0)
                    result.heldDisplacementM=Mathf.Max(result.heldDisplacementM,Vector3.Distance(start,board.worldCenterOfMass));
            }
            result.rightDeckDriftM=Vector3.Distance(rightStart,neighbour.worldCenterOfMass);
            for(int i=0;i<active.Length;i++){
                var after=DescribeSplice(active[i]);
                after.deckCapacityN=readings[i].deckCapacityN;
                after.columnCapacityN=readings[i].columnCapacityN;
                readings[i]=after;
            }
            return result;
        }

        StrengthHit MeasureConcreteStrength(float strength)
        {
            ResetConnectionTrial(new SpliceCase("strength-hit",strength));
            var runtime=connectionMembers["left-deck"];
            var specimen=runtime.Wall;
            int before=specimen.IntactConcreteBonds;
            float startMass=connectionDecks[0].Group.mass;
            var origin=connectionLayout.members.Single(member=>member.id=="left-deck").Centre+new Vector3(.025f,1,.09f);
            if(!Physics.Raycast(origin,Vector3.down,out var hit,2,~(1<<2),QueryTriggerInteraction.Ignore)||
                !runtime.Targets.TryGetValue(hit.collider,out var piece)||!runtime.TryImpact(hit,Vector3.down,4))
                throw new InvalidOperationException("Concrete strength control missed the common impact point.");
            return new StrengthHit{strength=strength,hitPiece=piece.Id,point=hit.point,
                slabMass=startMass,openedBonds=before-specimen.IntactConcreteBonds};
        }

        IEnumerator VerifyConnectionTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(connectionProof);
            var variants=new[]{new SpliceCase("unconnected",1),new SpliceCase("shallow",1,Shallow),
                SingleHooked,new SpliceCase("hooked-weak",.55f,Hooked),new SpliceCase("hooked-strong",1.8f,Hooked),
                new SpliceCase("two-hooked",1,Hooked,Hooked),Mixed};
            var results=new List<PullResult>();
            foreach(var variant in variants){
                var result=PullConnection(variant);
                results.Add(result);
                Debug.Log("SPLICE_PULL "+JsonUtility.ToJson(result));
                yield return null;
            }
            var strengths=new[]{.55f,1f,1.8f}.Select(MeasureConcreteStrength).ToArray();
            bool strengthPassed=strengths.All(hit=>hit.hitPiece==strengths[0].hitPiece&&
                Vector3.Distance(hit.point,strengths[0].point)<.0001f&&Mathf.Abs(hit.slabMass-strengths[0].slabMass)<.001f)&&
                strengths[0].openedBonds>=strengths[1].openedBonds&&strengths[1].openedBonds>=strengths[2].openedBonds&&
                strengths[0].openedBonds>strengths[2].openedBonds;
            ResetConnectionTrial(Mixed);
            for(int i=0;i<45;i++)StepConnectionTrial();
            yield return CaptureConnectionFrame("two-bays-intact");
            var column=connectionMembers["centre"];
            var first=connectionDecks.Select(piece=>piece.Group.worldCenterOfMass.y).ToArray();
            var rotations=connectionDecks.Select(piece=>piece.Group.rotation).ToArray();
            float bond=column.Wall.TrialConcreteIntegrity();
            var collapse=new ConnectedCollapseResult{initialRods=connectionRods.Count};
            var wait=new WaitForFixedUpdate();
            var origin=new Vector3(0,1.45f,-5);
            for(int shot=0;shot<35;shot++){
                var aim=new Vector3((shot%5-2)*.115f,.39f+(shot/5%3)*.18f,-.24f);
                if(StrikeConnection(new Ray(origin,(aim-origin).normalized),column))collapse.hits++;
                for(int i=0;i<6;i++){yield return wait;StepConnectionTrial();}
                SampleBayDrop();
                if(column.Wall.Free>35&&Mathf.Min(collapse.leftDropM,collapse.rightDropM)>.16f)break;
            }
            for(int i=0;i<70;i++){yield return wait;StepConnectionTrial();SampleBayDrop();}
            void SampleBayDrop(){
                var left=connectionDecks[0].Group;
                var right=connectionDecks[1].Group;
                collapse.leftDropM=Mathf.Max(collapse.leftDropM,first[0]-left.worldCenterOfMass.y);
                collapse.rightDropM=Mathf.Max(collapse.rightDropM,first[1]-right.worldCenterOfMass.y);
                collapse.leftTiltDeg=Mathf.Max(collapse.leftTiltDeg,Quaternion.Angle(rotations[0],left.rotation));
                collapse.rightTiltDeg=Mathf.Max(collapse.rightTiltDeg,Quaternion.Angle(rotations[1],right.rotation));
            }
            collapse.freeColumnPieces=column.Wall.Free;
            collapse.lostConcreteBond=bond-column.Wall.TrialConcreteIntegrity();
            collapse.rodsStillConnected=connectionRods.Count(rod=>rod.Connected);
            collapse.peakSpliceForceN=connectionRods.Max(rod=>rod.PeakForce);
            collapse.rods=connectionRods.Select(DescribeSplice).ToArray();
            collapse.passed=collapse.hits>0&&collapse.freeColumnPieces>35&&collapse.lostConcreteBond>0&&
                collapse.peakSpliceForceN>100&&Mathf.Min(collapse.leftDropM,collapse.rightDropM)>.16f;
            yield return CaptureConnectionFrame("two-bays-struck");
            bool passed=strengthPassed&&results.All(row=>(row.rods.Length==0||row.releaseStep>=0)&&row.liftStep>=0&&
                row.rightDeckDriftM<.03f&&row.rods.All(rod=>rod.failureForceN>100))&&
                results[2].forceAtReleaseN>results[1].forceAtReleaseN&&results[2].forceAtReleaseN>results[3].forceAtReleaseN&&
                results[2].rods[0].failure=="pullout-deck"&&results[4].rods[0].failure=="pullout-column"&&
                results[4].forceAtReleaseN>=results[2].forceAtReleaseN-45&&results[5].forceAtReleaseN>results[2].forceAtReleaseN&&
                results[6].rods[0].failureStep<results[6].rods[1].failureStep&&collapse.passed;
            var report=new ConnectionReport{layoutSha256=connectionLayoutSha,stepSeconds=Time.fixedDeltaTime,
                pull=results.ToArray(),strengthHits=strengths,collapse=collapse,passed=passed};
            File.WriteAllText(Path.Combine(connectionProof,"connections.json"),JsonUtility.ToJson(report,true));
            Debug.Log("SPLICE_COLLAPSE "+JsonUtility.ToJson(collapse));
            Debug.Log("SPLICE_VERIFIED "+passed);
            Application.Quit(passed?0:1);
        }

        IEnumerator CaptureConnectionFrame(string name)
        {
            yield return new WaitForEndOfFrame();
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(connectionProof,name+".png"),frame.EncodeToPNG());
            Destroy(frame);
        }
    }
}
