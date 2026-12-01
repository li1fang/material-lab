using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace DormPlay
{
    internal sealed class DeckContacts : MonoBehaviour
    {
        internal ConcreteWallRuntime Left, Right;
        internal int LeftBearings, RightBearings, FloorBearings, RubbleBearings, StumpBearings;
        internal int Step,LastLeftBearingStep=-100,LastRightBearingStep=-100,LastLowBearingStep=-100;
        internal float SeatY;

        internal void ContinueFrom(DeckContacts old)
        {
            LeftBearings=old.LeftBearings;RightBearings=old.RightBearings;FloorBearings=old.FloorBearings;
            RubbleBearings=old.RubbleBearings;StumpBearings=old.StumpBearings;Step=old.Step;
            LastLeftBearingStep=old.LastLeftBearingStep;LastRightBearingStep=old.LastRightBearingStep;
            LastLowBearingStep=old.LastLowBearingStep;
        }

        void OnCollisionEnter(Collision collision)=>Record(collision);
        void OnCollisionStay(Collision collision)=>Record(collision);

        void Record(Collision collision)
        {
            if(!enabled||Mathf.Abs(collision.impulse.y)<.001f)return;
            var collider=collision.collider;
            bool left=Left.Targets.TryGetValue(collider,out var piece);
            if(!left&&!Right.Targets.TryGetValue(collider,out piece)){
                if(collider.name=="地面")FloorBearings++;
                return;
            }
            if(piece.Group){RubbleBearings++;LastLowBearingStep=Step;return;}
            for(int i=0;i<collision.contactCount;i++)
                if(collision.GetContact(i).point.y>=SeatY-.18f){
                    if(left){LeftBearings++;LastLeftBearingStep=Step;}
                    else{RightBearings++;LastRightBearingStep=Step;}
                    return;
                }
            StumpBearings++;
            LastLowBearingStep=Step;
        }
    }

    public sealed partial class GroundLab
    {
        [Serializable] sealed class CadMember
        {
            public string id,role;
            public float cx,cy,cz,width,height,depth;
            internal Vector3 Centre=>new(cx,cy,cz);
            internal Vector3 Size=>new(width,height,depth);
        }

        [Serializable] sealed class CadBearing
        {
            public string support,deck;
            public float areaM2,gapM;
        }

        [Serializable] sealed class CadLayout
        {
            public string schema,units,axis,material;
            public float spanM;
            public CadMember[] members;
            public CadBearing[] bearings;
        }

        [Serializable] sealed class SupportResult
        {
            public string name,layoutSha256;
            public float cadSpanM,actualSpanM,maxBoundsErrorM,initialDriftM,firstTiltDeg,finalDropM;
            public int leftBearingSamples,rightBearingSamples,remainingBearingSamples,floorBearingSamples,originalDeckPieces;
            public float deckHitConcreteLoss,deckHitChipM3;
            public bool deckHit,passed;
            public ImpactCollapseResult impact;
        }

        [Serializable] sealed class ImpactCollapseResult
        {
            public int firstHits,secondHits,firstReleased,secondReleased,lostBearingSamples,remainingBearingSamples,
                finalBearingSamples,floorBearingSamples,rubbleBearingSamples,stumpBearingSamples;
            public float firstBondLoss,secondBondLoss,firstTiltDeg,heldClearanceM,finalDropM;
            public bool bothSupportsRemainActive,deckUndamaged,passed;
        }

        [Serializable] sealed class SupportReport
        {
            public string material="testground-1/plain-concrete", bearing="real rigidbody collision";
            public SupportResult[] layouts;
            public bool passed;
        }

        [Serializable] sealed class LandingFrame
        {
            public int step,floorSamples;
            public float lowestM,centreY,tiltDeg,verticalMps,angularRps;
        }

        [Serializable] sealed class LandingRun
        {
            public string layout,release,layoutSha256;
            public int releaseStep;
            public LandingFrame[] frames;
        }

        [Serializable] sealed class LandingReport
        {
            public float stepSeconds;
            public LandingRun[] runs;
        }

        bool supportTrial;
        int supportLayoutIndex;
        string supportProof;
        CadLayout supportLayout;
        readonly ConcreteWallRuntime[] supportMembers=new ConcreteWallRuntime[3];
        Rigidbody supportDeck;
        DeckContacts supportContacts;
        string supportLayoutSha;
        float nextSupportShot;
        const int SupportShotPower=34;
        static readonly float[] SupportAimHeights={1.24f,.70f,1.60f,.43f,1.05f};

        void EnterSupportTrial(string proofPath,bool landingOnly)
        {
            supportTrial=true;
            supportProof=proofPath;
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            eye.fieldOfView=40;
            var cameraPosition=new Vector3(3.3f,2.55f,-5.8f);
            eye.transform.SetPositionAndRotation(cameraPosition,
                Quaternion.LookRotation(new Vector3(0,.58f,0)-cameraPosition));
            if(proofPath==null)ResetSupportTrial(0);
            else StartCoroutine(landingOnly?VerifyDeckLandings():VerifySupportTrial());
            Debug.Log("TESTGROUND_TWO_READY CAD deck and concrete bearings");
        }

        void ResetSupportTrial(int index)
        {
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            field=new GameObject("Testground 2").transform;
            AssembleSupportedSlab(index,Vector3.zero);
        }

        void AssembleSupportedSlab(int index,Vector3 origin){
            nextSupportShot=0;
            supportLayoutIndex=index;
            string variant=index==0?"base":"wide";
            var bytes=File.ReadAllBytes(Path.Combine(Application.dataPath,"..","Testground2",variant,"layout.json"));
            using var sha=SHA256.Create();
            supportLayoutSha=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            supportLayout=JsonUtility.FromJson<CadLayout>(System.Text.Encoding.UTF8.GetString(bytes));
            if(supportLayout?.schema!="material-testground-two.v1"||supportLayout.units!="m"||
                supportLayout.axis!="unity-y-up"||supportLayout.material!="testground-1/plain-concrete"||
                supportLayout.members?.Length!=3||supportLayout.bearings?.Length!=2)
                throw new InvalidDataException("The CAD support layout has a different contract.");
            var ids=new[]{"support-left","support-right","deck"};
            for(int i=0;i<ids.Length;i++){
                var member=supportLayout.members[i];
                bool deck=i==2;
                if(member.id!=ids[i]||member.role!=(deck?"deck":"support")||
                    member.width<=0||member.height<=0||member.depth<=0)
                    throw new InvalidDataException("Unexpected CAD member "+member.id);
                if(!deck){
                    var bearing=supportLayout.bearings[i];
                    if(bearing.deck!="deck"||bearing.support!=member.id||bearing.areaM2<=0||Mathf.Abs(bearing.gapM)>.001f)
                        throw new InvalidDataException("Missing CAD bearing "+member.id);
                }
                var host=new GameObject(member.id);
                host.transform.SetParent(field,false);
                var runtime=supportMembers[i]=host.AddComponent<ConcreteWallRuntime>();
                var bottom=deck?member.Centre-Vector3.forward*member.depth*.5f:member.Centre-Vector3.up*member.height*.5f;
                var dimensions=deck?new Vector3(member.width,member.depth,member.height):member.Size;
                runtime.Mount(origin+bottom,deck?Quaternion.Euler(90,0,0):Quaternion.identity,0,shader,Specimen.Fill.Concrete,
                    concreteDimensions:dimensions);
            }
            supportDeck=supportMembers[2].Wall.ReleaseWholeConcretePanel();
            supportContacts=WatchDeck(supportDeck);
            Physics.SyncTransforms();
        }

        DeckContacts WatchDeck(Rigidbody body)
        {
            var contacts=body.gameObject.GetComponent<DeckContacts>();
            if(!contacts)contacts=body.gameObject.AddComponent<DeckContacts>();
            contacts.Left=supportMembers[0];
            contacts.Right=supportMembers[1];
            var deck=supportLayout.members[2];
            contacts.SeatY=deck.cy-deck.height*.5f;
            contacts.enabled=true;
            return contacts;
        }

        void WithdrawSupport(int index)
        {
            supportMembers[index].gameObject.SetActive(false);
            if(supportDeck)supportDeck.WakeUp();
            Physics.SyncTransforms();
        }

        void UpdateSupportTrial()
        {
            if(supportProof!=null)return;
            if(Input.GetKeyDown(KeyCode.R))ResetSupportTrial(supportLayoutIndex);
            if(Input.GetKeyDown(KeyCode.Tab))ResetSupportTrial(1-supportLayoutIndex);
            if(Input.GetKeyDown(KeyCode.Alpha1))WithdrawSupport(0);
            if(Input.GetKeyDown(KeyCode.Alpha2))WithdrawSupport(1);
            if(Input.GetKeyDown(KeyCode.H)){WithdrawSupport(0);WithdrawSupport(1);}
            if(Input.GetMouseButton(0)&&Time.time>=nextSupportShot){
                FireSupportTrial(eye.ScreenPointToRay(Input.mousePosition));
                nextSupportShot=Time.time+.12f;
            }
        }

        int PickSupportTrialMember(Ray ray,out RaycastHit hit)
        {
            const int mask=~(1<<2);
            if(!Physics.Raycast(ray,out hit,20,mask,QueryTriggerInteraction.Ignore))return -1;
            var collider=hit.collider;
            return Array.FindIndex(supportMembers,part=>part.Targets.ContainsKey(collider));
        }

        void FireSupportTrial(Ray ray)
        {
            int member=PickSupportTrialMember(ray,out var hit);
            if(member>=0)StrikeSupportTrial(hit,ray.direction,member);
        }

        void StrikeSupportTrial(RaycastHit hit,Vector3 direction,int member)
        {
            var target=supportMembers[member];
            if(!StrikeConcretePatch(target,hit,direction))return;
            if(member==2)FollowRemainingSupportDeck();
            if(supportDeck)supportDeck.WakeUp();
        }

        void FollowRemainingSupportDeck()
        {
            var pieces=supportMembers[2].Wall.Pieces;
            if(supportDeck&&pieces.Any(piece=>piece.Group==supportDeck))return;
            var primary=pieces.Select(piece=>piece.Group).Where(body=>body).Distinct()
                .OrderByDescending(body=>body.mass).FirstOrDefault();
            if(!primary)return;
            var old=supportContacts;
            supportDeck=primary;
            supportContacts=WatchDeck(primary);
            if(old){supportContacts.ContinueFrom(old);old.enabled=false;}
        }

        bool StrikeConcretePatch(ConcreteWallRuntime target,RaycastHit hit,Vector3 direction)
        {
            var inward=Mathf.Abs(hit.normal.y)>.8f?-hit.normal:Vector3.ProjectOnPlane(direction,Vector3.up).normalized;
            const float depthLimit=.44f,radius=.29f;
            int directPiece=target.Targets[hit.collider].Id;
            var tip=hit.point+inward*depthLimit;
            var patch=Physics.OverlapCapsule(hit.point,tip,radius,~(1<<2),QueryTriggerInteraction.Ignore)
                .Where(collider=>target.Targets.TryGetValue(collider,out var piece)&&piece.Id!=directPiece)
                .Select(collider=>{
                    float depth=Mathf.Clamp(Vector3.Dot(collider.bounds.center-hit.point,inward),0,depthLimit);
                    var toolPoint=hit.point+inward*depth;
                    float distance=Vector3.Distance(toolPoint,collider.ClosestPoint(toolPoint));
                    var contact=collider.ClosestPoint(toolPoint);
                    return (collider,contact,distance,id:target.Targets[collider].Id);
                }).OrderBy(near=>near.distance).ThenBy(near=>near.id)
                .GroupBy(near=>near.id).Select(group=>group.First()).Take(17).ToArray();
            if(!target.ApplyImpact(hit.collider,hit.point,inward,SupportShotPower,surfaceContact:true,impulseScale:.44f))return false;
            foreach(var near in patch){
                float falloff=1-Mathf.Clamp01(near.distance/radius);
                target.ApplyImpact(near.collider,near.contact,inward,Mathf.RoundToInt(6+12*falloff),surfaceContact:false);
            }
            return true;
        }

        void StepSupportTrial()
        {
            if(supportDeck&&!supportDeck.IsSleeping())supportContacts.Step++;
            ConcreteContactPhysics.Step(Time.fixedDeltaTime);
            FollowRemainingSupportDeck();
        }

        Bounds SupportBounds(int index)
        {
            var hulls=supportMembers[index].Wall.Pieces.Select(piece=>piece.Hull).ToArray();
            var bounds=hulls[0].bounds;
            foreach(var hull in hulls)bounds.Encapsulate(hull.bounds);
            return bounds;
        }

        IEnumerator VerifyDeckLandings()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(supportProof);
            var runs=new List<LandingRun>();
            for(int index=0;index<2;index++){
                foreach(bool flat in new[]{false,true}){
                    ResetSupportTrial(index);
                    var member=supportLayout.members[2];
                    var marker=supportMembers[2].Wall.ConcreteAtRest(member.Centre).T;
                    var corners=new Vector3[8];
                    for(int i=0;i<corners.Length;i++){
                        var sign=new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1);
                        corners[i]=marker.InverseTransformPoint(member.Centre+Vector3.Scale(member.Size*.5f,sign));
                    }
                    var centre=marker.InverseTransformPoint(member.Centre);
                    var initialRotation=marker.rotation;
                    for(int step=0;step<45;step++)StepSupportTrial();
                    var run=new LandingRun{layout=index==0?"base":"wide",release=flat?"flat":"1-then-2",
                        layoutSha256=supportLayoutSha,releaseStep=flat?0:20,frames=new LandingFrame[426]};
                    WithdrawSupport(0);
                    if(flat)WithdrawSupport(1);
                    for(int step=0;step<run.frames.Length;step++){
                        if(!flat&&step==run.releaseStep)WithdrawSupport(1);
                        var position=marker.TransformPoint(centre);
                        run.frames[step]=new LandingFrame{step=step,floorSamples=supportContacts.FloorBearings,
                            lowestM=corners.Min(corner=>marker.TransformPoint(corner).y),
                            centreY=position.y,tiltDeg=Quaternion.Angle(initialRotation,marker.rotation),
                            verticalMps=supportDeck.GetPointVelocity(position).y,angularRps=supportDeck.angularVelocity.magnitude};
                        if(step+1<run.frames.Length)StepSupportTrial();
                    }
                    runs.Add(run);
                    yield return CaptureSupportFrame(run.layout+"-"+run.release);
                }
            }
            var report=new LandingReport{stepSeconds=Time.fixedDeltaTime,runs=runs.ToArray()};
            File.WriteAllText(Path.Combine(supportProof,"landing-frames.json"),JsonUtility.ToJson(report));
            Application.Quit(0);
        }

        IEnumerator VerifyImpactCollapse(int index,ImpactCollapseResult result,string variant)
        {
            ResetSupportTrial(index);
            for(int step=0;step<45;step++)StepSupportTrial();
            float originalY=supportDeck.position.y;
            var initialRotation=supportDeck.rotation;
            var deck=supportMembers[2].Wall;
            float deckStart=deck.TrialConcreteIntegrity();
            var waitForStep=new WaitForFixedUpdate();
            int floorBeforeSecond=0,rubbleBeforeSecond=0,stumpBeforeSecond=0;
            for(int side=0;side<2;side++){
                var wall=supportMembers[side].Wall;
                float before=wall.TrialConcreteIntegrity();
                var member=supportLayout.members[side];
                int hits=0;
                for(int shot=0;shot<45;shot++){
                    int slot=shot%(3*SupportAimHeights.Length);
                    var aim=new Vector3(member.cx+(slot%3-1)*member.width*.27f,
                        member.cy*SupportAimHeights[slot/3], member.cz-member.depth*.5f);
                    var ray=new Ray(eye.transform.position,(aim-eye.transform.position).normalized);
                    if(PickSupportTrialMember(ray,out var hit)==side){
                        StrikeSupportTrial(hit,ray.direction,side);
                        hits++;
                    }
                    for(int step=0;step<6;step++){yield return waitForStep;StepSupportTrial();}
                    if(side==0&&originalY-supportDeck.position.y>.06f&&Quaternion.Angle(initialRotation,supportDeck.rotation)>3&&
                        supportContacts.Step-supportContacts.LastLeftBearingStep>=10&&
                        supportContacts.Step-supportContacts.LastRightBearingStep<10)break;
                    if(side==1&&result.heldClearanceM-supportDeck.position.y>.26f&&
                        supportContacts.Step-supportContacts.LastRightBearingStep>=10)break;
                }
                if(side==0){
                    result.firstHits=hits;
                    result.firstBondLoss=before-wall.TrialConcreteIntegrity();
                    result.firstReleased=wall.Free;
                    int remaining=supportContacts.RightBearings;
                    int lost=supportContacts.LeftBearings;
                    for(int step=0;step<65;step++){yield return waitForStep;StepSupportTrial();}
                    result.firstTiltDeg=Quaternion.Angle(initialRotation,supportDeck.rotation);
                    result.heldClearanceM=supportDeck.position.y;
                    result.remainingBearingSamples=supportContacts.RightBearings-remaining;
                    result.lostBearingSamples=supportContacts.LeftBearings-lost;
                    floorBeforeSecond=supportContacts.FloorBearings;
                    rubbleBeforeSecond=supportContacts.RubbleBearings;
                    stumpBeforeSecond=supportContacts.StumpBearings;
                    Debug.Log($"TESTGROUND_TWO_FIRST_IMPACT {variant} {JsonUtility.ToJson(result)}");
                    yield return CaptureSupportFrame(variant+"-struck-one");
                }else{
                    result.secondHits=hits;
                    result.secondBondLoss=before-wall.TrialConcreteIntegrity();
                    result.secondReleased=wall.Free;
                    for(int step=0;step<90;step++){yield return waitForStep;StepSupportTrial();}
                    result.floorBearingSamples=supportContacts.FloorBearings-floorBeforeSecond;
                    result.rubbleBearingSamples=supportContacts.RubbleBearings-rubbleBeforeSecond;
                    result.stumpBearingSamples=supportContacts.StumpBearings-stumpBeforeSecond;
                    result.finalDropM=originalY-supportDeck.position.y;
                    int final=supportContacts.RightBearings+supportContacts.LeftBearings;
                    for(int step=0;step<25;step++)StepSupportTrial();
                    result.finalBearingSamples=supportContacts.RightBearings+supportContacts.LeftBearings-final;
                    yield return CaptureSupportFrame(variant+"-struck-both");
                }
            }
            result.bothSupportsRemainActive=supportMembers[0].gameObject.activeInHierarchy&&supportMembers[1].gameObject.activeInHierarchy;
            result.deckUndamaged=deck.TrialConcreteIntegrity()==deckStart;
            result.passed=result.bothSupportsRemainActive&&result.firstHits>0&&result.secondHits>0&&
                result.firstBondLoss>0&&result.secondBondLoss>0&&result.firstReleased>0&&result.secondReleased>0&&
                result.deckUndamaged&&result.firstTiltDeg>3&&result.lostBearingSamples==0&&result.remainingBearingSamples>0&&result.heldClearanceM>.35f&&
                result.finalDropM>originalY-result.heldClearanceM+.2f&&result.finalBearingSamples==0&&
                result.floorBearingSamples+result.rubbleBearingSamples+result.stumpBearingSamples>0;
            Debug.Log($"TESTGROUND_TWO_IMPACTS {variant} {JsonUtility.ToJson(result)}");
        }

        IEnumerator VerifySupportTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(supportProof);
            var results=new SupportResult[2];
            for(int index=0;index<results.Length;index++){
                ResetSupportTrial(index);
                var result=results[index]=new SupportResult{name=index==0?"base":"wide",layoutSha256=supportLayoutSha,
                    cadSpanM=supportLayout.spanM,actualSpanM=SupportBounds(1).center.x-SupportBounds(0).center.x,
                    originalDeckPieces=supportMembers[2].Wall.Pieces.Count};
                for(int i=0;i<3;i++){
                    var bounds=SupportBounds(i);
                    var member=supportLayout.members[i];
                    result.maxBoundsErrorM=Mathf.Max(result.maxBoundsErrorM,
                        Vector3.Distance(bounds.center,member.Centre),Vector3.Distance(bounds.size,member.Size));
                }
                float originalY=supportDeck.position.y;
                for(int step=0;step<45;step++)StepSupportTrial();
                result.initialDriftM=Mathf.Abs(supportDeck.position.y-originalY);
                result.leftBearingSamples=supportContacts.LeftBearings;
                result.rightBearingSamples=supportContacts.RightBearings;
                yield return CaptureSupportFrame(result.name+"-intact");
                var settled=supportDeck.rotation;
                WithdrawSupport(0);
                for(int step=0;step<20;step++){
                    StepSupportTrial();
                    result.firstTiltDeg=Mathf.Max(result.firstTiltDeg,Quaternion.Angle(settled,supportDeck.rotation));
                }
                result.remainingBearingSamples=supportContacts.RightBearings-result.rightBearingSamples;
                yield return CaptureSupportFrame(result.name+"-one-bearing");
                WithdrawSupport(1);
                for(int step=0;step<425&&!supportDeck.IsSleeping();step++)StepSupportTrial();
                result.floorBearingSamples=supportContacts.FloorBearings;
                result.finalDropM=originalY-supportDeck.position.y;
                yield return CaptureSupportFrame(result.name+"-floor");

                ResetSupportTrial(index);
                var specimen=supportMembers[2].Wall;
                float before=specimen.TrialConcreteIntegrity();
                var aim=supportLayout.members[2].Centre+new Vector3(.24f,2,.09f);
                result.deckHit=Physics.Raycast(aim,Vector3.down,out var hit,3,~(1<<2),QueryTriggerInteraction.Ignore)&&
                    supportMembers[2].TryImpact(hit,Vector3.down,34);
                result.deckHitConcreteLoss=before-specimen.TrialConcreteIntegrity();
                result.deckHitChipM3=specimen.Pieces.Sum(piece=>piece.ChipVolume);
                result.impact=new ImpactCollapseResult();
                yield return VerifyImpactCollapse(index,result.impact,result.name);
                result.passed=result.maxBoundsErrorM<.006f&&Mathf.Abs(result.cadSpanM-result.actualSpanM)<.006f&&
                    result.initialDriftM<.02f&&result.leftBearingSamples>0&&result.rightBearingSamples>0&&
                    result.remainingBearingSamples>0&&result.firstTiltDeg>3&&result.floorBearingSamples>0&&result.finalDropM>.5f&&
                    result.deckHit&&(result.deckHitConcreteLoss>.001f||result.deckHitChipM3>1e-6f)&&result.impact.passed;
                Debug.Log($"TESTGROUND_TWO {result.name} passed={result.passed} span={result.actualSpanM:F3} " +
                    $"bearings={result.leftBearingSamples}/{result.rightBearingSamples}/{result.remainingBearingSamples} " +
                    $"tilt={result.firstTiltDeg:F1} floor={result.floorBearingSamples} drop={result.finalDropM:F3}");
                yield return null;
            }
            var report=new SupportReport{layouts=results,passed=results.All(result=>result.passed)&&
                Mathf.Abs(results[0].actualSpanM-results[1].actualSpanM)>.1f};
            File.WriteAllText(Path.Combine(supportProof,"support.json"),JsonUtility.ToJson(report,true));
            Application.Quit(report.passed?0:1);
        }

        IEnumerator CaptureSupportFrame(string name)
        {
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(supportProof,name+".png"),image.EncodeToPNG());
            Destroy(image);
        }

        void DrawSupportTrial()
        {
            if(supportLayout==null)return;
            GUI.skin.font=font;
            GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(12,12,660,120),"");
            GUI.Label(new Rect(25,20,625,26),$"Testground 2 · 混凝土楼板与支撑    两支撑中心距 {supportLayout.spanM:F2} m");
            GUI.Label(new Rect(25,48,625,26),"1 撤左支撑    2 撤右支撑    H 水平落板    R 复位    Tab 换间距");
            GUI.Label(new Rect(25,75,625,24),"左键击打，按住连续敲击。建议先从一侧柱脚敲起。");
            bool left=supportContacts.Left.isActiveAndEnabled&&supportContacts.Step-supportContacts.LastLeftBearingStep<10;
            bool right=supportContacts.Right.isActiveAndEnabled&&supportContacts.Step-supportContacts.LastRightBearingStep<10;
            string low=supportContacts.Step-supportContacts.LastLowBearingStep<10?"    接触残骸":"";
            GUI.Label(new Rect(25,101,625,24),$"楼板接触    左支撑 {(left?"承托":"—")}    右支撑 {(right?"承托":"—")}{low}");
        }
    }
}
