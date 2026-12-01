using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class BridgeCannonReport
        {
            public string inputSha256;
            public int nearPieces,farPieces,launched,materialHits,nearHits,farHits,spanHits;
            public float nearVolumeM3,farVolumeM3,maxApproachDepthM,maxApproachDiameterM,maxReleasedApproachDiameterM;
            public BridgeCannonShot[] shots;
            public BridgeBankCrossing[] acrossAfterShots;
            public BridgeBankCrossing rubbleControl;
            public int rubbleControlPiece=-1;
            public bool geometryPassed,passed;
        }

        [Serializable] sealed class BridgeCannonShot
        {
            public int number,piece=-1;
            public string target;
            public Vector3 muzzle,baselineHit,actualHit;
            public bool launched,hit,detached;
            public float releasedDiameterM;
        }

        [Serializable] sealed class BridgeBankCrossing
        {
            public float z,travelM,firstStopSpeedMps;
            public int firstStopTick,blockerPiece=-1;
            public string blocker;
            public bool crossed,stoppedOnDetachedConcrete;
        }

        static float FractureDiameter(PowerWall.Cell cell)
        {
            float square=0;
            for(int a=0;a<cell.Points.Length;a++)
            for(int b=0;b<a;b++)square=Mathf.Max(square,(cell.Points[a]-cell.Points[b]).sqrMagnitude);
            return Mathf.Sqrt(square);
        }

        IEnumerator VerifyBridgeCannon(BridgeCannonReport result)
        {
            ResetBridge();
            for(int i=0;i<52;i++)StepBridgeTrial();
            var near=nearApproach.Wall.Pieces;
            var far=farApproach.Wall.Pieces;
            result.nearPieces=near.Count;result.farPieces=far.Count;
            result.nearVolumeM3=near.Sum(piece=>piece.Cell.Volume);
            result.farVolumeM3=far.Sum(piece=>piece.Cell.Volume);
            result.maxApproachDepthM=near.Concat(far).Max(piece=>piece.Cell.Points.Max(point=>point.z)-piece.Cell.Points.Min(point=>point.z));
            result.maxApproachDiameterM=near.Concat(far).Max(piece=>FractureDiameter(piece.Cell));
            float expectedVolume=4.5f*BridgeTop*5.80f;
            result.geometryPassed=result.maxApproachDepthM<1f&&result.maxApproachDiameterM<1.30f&&
                Mathf.Abs(result.nearVolumeM3-expectedVolume)<expectedVolume*.001f&&
                Mathf.Abs(result.farVolumeM3-expectedVolume)<expectedVolume*.001f;

            var input=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"Testground2","bridge-cannon-shots.csv");
            using(var sha=SHA256.Create())
                result.inputSha256=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(input))).Replace("-","").ToLowerInvariant();
            var rows=File.ReadAllLines(input);
            if(rows.Length!=18)throw new InvalidDataException("Bridge cannon proof requires all 18 logged shots.");
            result.shots=new BridgeCannonShot[rows.Length];
            BridgeCannonShot current=null;
            Specimen.Piece struck=null;
            // Reconstruct the original launch axes from the logged muzzle and hit
            // points. The registered shell still flies, raycasts and dispatches damage.
            var shot=new GroundVehicleEffects(shader,(hit,direction)=>{
                current.actualHit=hit.point;
                if(TryPiece(hit.collider,out struck)){
                    current.hit=true;current.target=struck.Owner.Root.parent.name;current.piece=struck.Id;
                }
                ApplyVehicleShellImpact(hit,direction);
            });
            bridgeBrake=true;
            for(int i=0;i<rows.Length;i++){
                var values=Array.ConvertAll(rows[i].Split(','),value=>float.Parse(value,CultureInfo.InvariantCulture));
                if(values.Length!=7||values[0]!=i+1)throw new InvalidDataException("Invalid bridge cannon shot row.");
                var muzzle=new Vector3(values[1],values[2],values[3]);
                var target=new Vector3(values[4],values[5],values[6]);
                var displacement=target-muzzle;
                float flight=displacement.magnitude/RegisteredTankShot.Speed;
                for(int j=0;j<12;j++)
                    flight=(displacement+Vector3.up*(.5f*RegisteredTankShot.Drop*flight*flight)).magnitude/RegisteredTankShot.Speed;
                var direction=(displacement+Vector3.up*(.5f*RegisteredTankShot.Drop*flight*flight)).normalized;
                current=new BridgeCannonShot{number=i+1,muzzle=muzzle,baselineHit=target};
                result.shots[i]=current;struck=null;
                current.launched=shot.Fire(muzzle-direction*.01f,muzzle,muzzle,direction);
                for(int step=0;step<90;step++){
                    shot.Advance(Time.fixedDeltaTime);
                    StepBridgeTrial();
                    if((step&15)==0)yield return null;
                }
                if(struck!=null&&struck.Group){
                    current.detached=true;current.releasedDiameterM=FractureDiameter(struck.Cell);
                }
            }
            result.launched=result.shots.Count(row=>row.launched);
            result.materialHits=result.shots.Count(row=>row.hit);
            result.nearHits=result.shots.Count(row=>row.target=="near-approach");
            result.farHits=result.shots.Count(row=>row.target=="far-approach");
            result.spanHits=result.shots.Count(row=>row.target=="near-span"||row.target=="far-span");
            var released=near.Concat(far).Where(piece=>piece.Group).ToArray();
            result.maxReleasedApproachDiameterM=released.Select(piece=>FractureDiameter(piece.Cell)).DefaultIfEmpty().Max();
            BridgeCamera();
            yield return CaptureBridge("05-after-18-shells");

            var paths=new[]{-7.2f,-5.85f,-4.5f,-3.95f};
            result.acrossAfterShots=new BridgeBankCrossing[paths.Length];
            for(int i=0;i<paths.Length;i++){
                var crossing=new BridgeBankCrossing{z=paths[i]};
                result.acrossAfterShots[i]=crossing;
                yield return CrossBridgeBank(crossing);
            }

            // Move a real detached hull from this replay to a clear bank, then let
            // it settle as a dynamic body before asking the tank to drive into it.
            var rubble=released.Where(piece=>piece.Group&&piece.Owner.Pieces.Count(peer=>peer.Group==piece.Group)==1)
                .OrderByDescending(piece=>piece.Cell.Points.Max(p=>p.y)-piece.Cell.Points.Min(p=>p.y)).FirstOrDefault();
            result.rubbleControl=new BridgeBankCrossing{z=5.85f};
            if(rubble!=null){
                result.rubbleControlPiece=rubble.Id;
                var body=rubble.Group;
                body.rotation=Quaternion.identity;
                body.position=new Vector3(-.58f,BridgeTop+.55f,result.rubbleControl.z);
                body.linearVelocity=body.angularVelocity=Vector3.zero;
                body.WakeUp();
                Physics.SyncTransforms();
                for(int i=0;i<75;i++)StepBridgeTrial();
                yield return CrossBridgeBank(result.rubbleControl,rubble);
                BridgeCamera(true);
                yield return CaptureBridge("06-detached-concrete-contact");
            }
            result.passed=result.geometryPassed&&result.launched==rows.Length&&result.materialHits==rows.Length&&
                result.nearHits>0&&result.spanHits>0&&result.maxReleasedApproachDiameterM>0&&
                result.maxReleasedApproachDiameterM<=result.maxApproachDiameterM&&
                result.acrossAfterShots.All(crossing=>crossing.crossed)&&result.rubbleControl.stoppedOnDetachedConcrete;
            Debug.Log("BRIDGE_CANNON "+JsonUtility.ToJson(result));
        }

        IEnumerator CrossBridgeBank(BridgeBankCrossing result,Specimen.Piece expected=null)
        {
            vehicle.ResetAt(new Vector3(1.20f,BridgeTop+.003f,result.z),270);
            bridgeAim=new Vector3(-5,BridgeTop,result.z);
            bridgeThrottle=0;bridgeBrake=true;
            for(int i=0;i<10;i++)StepBridgeTrial();
            float startX=vehicle.Position.x;
            bridgeBrake=false;bridgeThrottle=1;
            for(int i=0;i<140;i++){
                StepBridgeTrial();
                result.travelM=Mathf.Max(result.travelM,startX-vehicle.Position.x);
                if(vehicle.CurrentBodyBlock&&TryPiece(vehicle.CurrentBodyBlock,out var piece)){
                    if(!result.stoppedOnDetachedConcrete){
                        result.blocker=piece.Owner.Root.parent.name;result.blockerPiece=piece.Id;
                    }
                    if(piece.Group&&(expected==null||piece==expected)&&result.firstStopTick==0&&
                        result.travelM>.1f&&Mathf.Abs(vehicle.RoadSpeed)<.05f){
                        result.firstStopTick=bridgeStep;result.firstStopSpeedMps=vehicle.RoadSpeed;
                        result.stoppedOnDetachedConcrete=true;
                        if(expected!=null)break;
                    }
                }
                if(vehicle.Position.x<-.98f){result.crossed=true;break;}
                if((i&15)==0)yield return null;
            }
            bridgeThrottle=0;bridgeBrake=true;
        }
    }
}
