using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly float[] DropHeights={.04f,.09f,.18f,.5f,1.1f,2.2f,4.4f,8.8f,13.2f,17.6f,26.4f,35.2f};
        enum DropPlacement { Midspan, Edge, OffsetSeat }
        static readonly Vector3 LowerSize=new(1.70f,1.70f,.26f),UpperSize=new(1.50f,1.72f,.26f);
        const float LowerSeat=1.16f;
        bool cascadeTrial;
        string cascadeProof;
        int cascadeIndex,cascadeStep;
        DropPlacement cascadePlacement;
        Rigidbody cascadeUpper;
        ConcreteWallRuntime cascadeLower;
        DropResult drop;
        float[] originalLowerHeights;

        [Serializable] sealed class TimedConcreteContact
        {
            public int tick;
            public ConcreteContactReading contact;
        }

        [Serializable] sealed class DropResult
        {
            public string placement;
            public float heightM,measuredGapM,upperMassKg,lowerMassKg,lowerChipM3,fallenLowerFraction,lowestLowerCentreM,
                preReleaseDriftM,leftSeatX,rightSeatX;
            public int firstImpactTick,firstDamageTick,firstLowerFallTick,firstLowerGroundTick,openedBonds;
            public string outcome;
            public List<TimedConcreteContact> incoming=new();
            public bool passed;
        }

        [Serializable] sealed class CascadeReport
        {
            public string material="Testground 1 plain concrete",vehicle;
            public float stepSeconds;
            public DropResult[] drops;
            public ConcreteContactReading vehicleContact;
            public bool passed;
        }

        void EnterCascadeTrial(string proofPath)
        {
            cascadeProof=proofPath;
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            var camera=new Vector3(5.5f,4.4f,-7.6f);
            eye.fieldOfView=48;
            eye.transform.SetPositionAndRotation(camera,Quaternion.LookRotation(new Vector3(0,1.5f,0)-camera));
            if(proofPath==null)ResetCascade(DropHeights[cascadeIndex],cascadePlacement);
            else StartCoroutine(VerifyCascadeTrial());
            Debug.Log("TESTGROUND_CASCADE_READY original plain concrete");
        }

        void ClearCascadeField()
        {
            ClearPush();
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            field=new GameObject("Testground 2 / Two slabs").transform;
            fixtures.Clear();
            cascadeStep=0;
        }

        ConcreteWallRuntime MountConcreteBox(string id,Vector3 centre,Vector3 localSize,Quaternion orientation)
        {
            var root=new GameObject(id);
            root.transform.SetParent(field,false);
            var runtime=root.AddComponent<ConcreteWallRuntime>();
            runtime.Mount(centre-(orientation*Vector3.up)*localSize.y*.5f,orientation,0,shader,Specimen.Fill.Concrete,
                concreteDimensions:localSize);
            fixtures.Add(runtime);
            return runtime;
        }

        void ResetCascade(float height,DropPlacement placement)
        {
            ClearCascadeField();
            vehicle.Driving=false;
            vehicle.Root.gameObject.SetActive(false);
            vehicle.ChassisCollider.enabled=false;
            AssembleFallingSlabs(height,placement,Vector3.zero);
        }

        void AssembleFallingSlabs(float height,DropPlacement placement,Vector3 origin){
            var supportSize=new Vector3(.24f,LowerSeat,.88f);
            float left=placement==DropPlacement.OffsetSeat?-.06f:-.50f;
            float right=placement==DropPlacement.OffsetSeat?.53f:.50f;
            MountConcreteBox("left-support",origin+new Vector3(left,LowerSeat*.5f,0),supportSize,Quaternion.identity);
            MountConcreteBox("right-support",origin+new Vector3(right,LowerSeat*.5f,0),supportSize,Quaternion.identity);
            var horizontal=Quaternion.Euler(90,0,0);
            float lowerTop=LowerSeat+LowerSize.z;
            cascadeLower=MountConcreteBox("lower-slab",origin+new Vector3(0,LowerSeat+LowerSize.z*.5f,0),
                LowerSize,horizontal);
            var lowerBody=cascadeLower.Wall.ReleaseWholeConcretePanel();
            bool edge=placement==DropPlacement.Edge;
            var tilt=Quaternion.Euler(0,0,edge?10:-10);
            float halfRise=Mathf.Abs((tilt*Vector3.right).y)*UpperSize.x*.5f+
                Mathf.Abs((tilt*Vector3.up).y)*UpperSize.z*.5f;
            var upper=MountConcreteBox("upper-slab",origin+new Vector3(edge?-.08f:-.56f,lowerTop+height+halfRise,0),
                UpperSize,tilt*horizontal);
            cascadeUpper=upper.Wall.ReleaseWholeConcretePanel();
            cascadeUpper.isKinematic=true;
            drop=new DropResult{placement=placement switch{DropPlacement.Edge=>"edge",DropPlacement.OffsetSeat=>"offset-seat",_=>"midspan"},
                heightM=height,upperMassKg=cascadeUpper.mass,lowerMassKg=lowerBody.mass,leftSeatX=left,rightSeatX=right,
                lowestLowerCentreM=lowerBody.worldCenterOfMass.y};
            Physics.SyncTransforms();
            drop.measuredGapM=upper.Wall.Pieces.Min(piece=>piece.Hull.bounds.min.y)-
                cascadeLower.Wall.Pieces.Max(piece=>piece.Hull.bounds.max.y);
            originalLowerHeights=cascadeLower.Wall.Pieces.Select(piece=>piece.T.position.y).ToArray();
            cascadeLower.Wall.ObserveConcreteContact=contact=>{
                if(contact.source=="地面"&&drop.firstLowerGroundTick==0)drop.firstLowerGroundTick=cascadeStep;
                if(contact.source!="upper-slab")return;
                drop.incoming.Add(new TimedConcreteContact{tick=cascadeStep,contact=contact});
                if(drop.firstImpactTick==0)drop.firstImpactTick=cascadeStep;
                if(drop.firstDamageTick==0&&contact.damagedPieces>0)drop.firstDamageTick=cascadeStep;
            };
            Physics.SyncTransforms();
        }

        void StepCascadeTrial()
        {
            cascadeStep++;
            ConcreteContactPhysics.Step(Time.fixedDeltaTime);
            if(drop==null)return;
            float fallen=0;
            foreach(var piece in cascadeLower.Wall.Pieces){
                if(piece.T.position.y<originalLowerHeights[piece.Id]-.45f)fallen+=piece.Cell.Volume;
                drop.lowestLowerCentreM=Mathf.Min(drop.lowestLowerCentreM,piece.T.position.y);
            }
            drop.fallenLowerFraction=Mathf.Max(drop.fallenLowerFraction,fallen/(LowerSize.x*LowerSize.y*LowerSize.z));
            if(drop.firstLowerFallTick==0&&drop.fallenLowerFraction>=.15f)drop.firstLowerFallTick=cascadeStep;
        }

        void FinishDrop(int initialBonds)
        {
            drop.openedBonds=initialBonds-cascadeLower.Wall.IntactConcreteBonds;
            drop.lowerChipM3=cascadeLower.Wall.Pieces.Sum(piece=>piece.ChipVolume);
            bool fall=drop.fallenLowerFraction>=.15f;
            bool fracture=drop.openedBonds>0||drop.lowerChipM3>1e-6f;
            if(fall){
                drop.outcome=fracture&&drop.firstDamageTick>0&&drop.firstDamageTick<drop.firstLowerFallTick?"cascade":"displaced";
            }else drop.outcome=fracture?"local-damage":"held";
            drop.passed=drop.firstImpactTick>45&&drop.incoming.Count>0&&Mathf.Abs(drop.measuredGapM-drop.heightM)<.001f&&
                drop.preReleaseDriftM<.005f;
        }

        void UpdateCascadeTrial()
        {
            if(cascadeProof!=null)return;
            if(Input.GetKeyDown(KeyCode.R))ResetCascade(DropHeights[cascadeIndex],cascadePlacement);
            if(Input.GetKeyDown(KeyCode.E)){
                cascadePlacement=(DropPlacement)(((int)cascadePlacement+1)%3);
                ResetCascade(DropHeights[cascadeIndex],cascadePlacement);
            }
            if(Input.GetKeyDown(KeyCode.Tab)){
                cascadeIndex=(cascadeIndex+1)%DropHeights.Length;
                ResetCascade(DropHeights[cascadeIndex],cascadePlacement);
            }
            if(Input.GetKeyDown(KeyCode.Space)&&cascadeUpper)cascadeUpper.isKinematic=false;
        }

        IEnumerator VerifyCascadeTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(cascadeProof);
            var results=new List<DropResult>();
            foreach(var placement in new[]{DropPlacement.Midspan,DropPlacement.Edge,DropPlacement.OffsetSeat})
            for(int index=0;index<(placement==DropPlacement.OffsetSeat?8:DropHeights.Length);index++){
                ResetCascade(DropHeights[index],placement);
                int bonds=cascadeLower.Wall.IntactConcreteBonds;
                for(int i=0;i<45;i++)StepCascadeTrial();
                drop.preReleaseDriftM=cascadeLower.Wall.Pieces.Max(piece=>Mathf.Abs(piece.T.position.y-originalLowerHeights[piece.Id]));
                cascadeUpper.isKinematic=false;
                for(int i=0;i<245;i++){
                    StepCascadeTrial();
                    if((i&15)==0)yield return null;
                }
                FinishDrop(bonds);
                results.Add(drop);
                Debug.Log($"CASCADE_DROP {drop.placement} {drop.heightM:F3} {drop.outcome} contact={drop.firstImpactTick} "+
                    $"chip={drop.lowerChipM3:F6} bonds={drop.openedBonds} fallen={drop.fallenLowerFraction:F3}");
                yield return CaptureCascade($"{drop.placement}-{index+1}-{drop.outcome}");
            }
            ConcreteContactReading vehicleContact=null;
            ClearCascadeField();
            drop=null;
            vehicle.Root.gameObject.SetActive(true);
            vehicle.ChassisCollider.enabled=true;
            var coupon=MountConcreteBox("vehicle-concrete-control",new Vector3(0,.825f,2),new Vector3(3.52f,1.65f,.22f),
                Quaternion.identity);
            coupon.Wall.ObserveConcreteContact=contact=>{if(vehicleContact==null&&contact.source==vehicle.Version)vehicleContact=contact;};
            vehicle.EnableMomentum();
            vehicle.WallContactGeometry=IsDriveTarget;
            vehicle.Driving=true;
            vehicle.DriveCap=GroundVehicle.FastCap;
            vehicle.ResetAt(new Vector3(0,0,-7.5f),0);
            for(int i=0;i<280&&vehicleContact==null;i++){
                tick++;
                vehicle.Input(1,0,new Vector3(0,.5f,2),false,false);
                vehicle.Fixed(Time.fixedDeltaTime,vehicle.IsSteelSurface);
                SimulateMasonryPhysics(Time.fixedDeltaTime);
                if((i&15)==0)yield return null;
            }
            yield return CaptureCascade("vehicle-concrete-control");
            var report=new CascadeReport{stepSeconds=Time.fixedDeltaTime,vehicle=vehicle.Version,drops=results.ToArray(),
                vehicleContact=vehicleContact};
            report.passed=results.All(result=>result.passed)&&results[0].outcome=="held"&&
                results.Any(result=>result.outcome=="local-damage"&&result.lowerChipM3>1e-6f)&&
                results.Any(result=>result.placement=="offset-seat"&&result.outcome=="cascade"&&result.firstLowerGroundTick>0)&&
                vehicleContact!=null&&vehicleContact.normalImpulseNs>0&&
                vehicleContact.sourceMassKg==GroundVehicle.ContactMassKg&&vehicle.Digest==
                "2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509";
            File.WriteAllText(Path.Combine(cascadeProof,"cascade.json"),JsonUtility.ToJson(report,true));
            Debug.Log("CASCADE_VERIFIED "+report.passed);
            Application.Quit(report.passed?0:1);
        }

        IEnumerator CaptureCascade(string name)
        {
            yield return new WaitForEndOfFrame();
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(cascadeProof,name+".png"),frame.EncodeToPNG());
            Destroy(frame);
        }

        void DrawCascadeTrial()
        {
            if(drop==null)return;
            GUI.skin.font=font;
            GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(12,12,650,86),"");
            string placement=drop.placement switch{"edge"=>"靠边落点","offset-seat"=>"偏置支座",_=>"跨中落点"};
            GUI.Label(new Rect(24,20,620,25),$"Testground 2 · 上下楼板    落高 {drop.heightM:F2} m    {placement}");
            GUI.Label(new Rect(24,46,620,24),"空格释放上板    Tab 换落高    E 换布置    R 复位");
            GUI.Label(new Rect(24,70,620,24),$"下板掉落比例 {drop.fallenLowerFraction:P0}    上板有效接触 {drop.incoming.Count} 批");
        }
    }
}
