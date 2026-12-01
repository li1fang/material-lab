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
        const string SPackage="material-lab-s-rubble-v0-1";
        const string SArchiveSha="1cd302fa9ac0dfbc8258b34839e43d5c47e8f9d4f28056059871c38a94b35dd7";
        const string SGeometrySha="91dbb76ab7c0a244080339bda73c1e5447da8072492b70c3673f8271a9c15e9e";
        static readonly Vector3 RubbleStart=new(-12,0,-8.2f);
        const float BrickZ=-5.74f, FinishZ=-3.1f, Throttle=.28f;
        const float ContactAllowance=.025f;
        static readonly string[] CourseNames={"空道","左侧整砖","左侧 24 号半砖","右侧整砖","右侧 24 号半砖"};
        static readonly string[] CaseIds={"floor","left-whole","left-half","right-whole","right-half"};

        [Serializable] sealed class Intake
        {
            public string schema,material;
            public int wallBrick;
            public Fragment[] fragments;
            public Pose[] states;
        }
        [Serializable] sealed class Fragment
        {
            public int partId;
            public Vector3[] vertices,normals;
            public Vector2[] uv;
            public Surface[] surfaces;
            public Hull[] colliders;
        }
        [Serializable] sealed class Surface { public int[] triangles; public Color rgba; }
        [Serializable] sealed class Hull
        {
            public Vector3[] vertices;
            public int[] triangles;
            public bool convex;
            public int cookingOptions;
            public float contactOffset,staticFriction,dynamicFriction,bounciness;
            public string frictionCombine,bounceCombine;
        }
        [Serializable] sealed class Pose
        {
            public string phase;
            public int beat;
            public Body[] bodies;
            public FragmentTransform[] fragments;
        }
        [Serializable] sealed class Body
        {
            public int[] members;
            public Vector3 position,centreOfMass;
            public Quaternion rotation;
            public float massKg,linearDamping,angularDamping;
        }
        [Serializable] sealed class FragmentTransform
        {
            public int partId;
            public Vector3 position,scale;
            public Quaternion rotation;
        }

        [Serializable] sealed class CrossingContact
        {
            public int tick,piece_id;
            public double t_s,dt_s;
            public string vehicle_id,side,patch_id,contact_part,rubble_instance_id,shape_id;
            public Vector3 point_world_m,normal_world;
            public float gap_m,mesh_vertical_gap_m;
        }
        [Serializable] sealed class CrossingSample
        {
            public int tick;
            public Vector3 vehicle,brick;
            public float signedRoll,pitch,brickPushM,speed,physicalGapM;
            public bool gapMeasured;
            public CrossingContact[] supports;
        }
        [Serializable] sealed class CrossingCase
        {
            public string id,side,source,blockingCollider,contactImage;
            public int sourceBeat,fromSupportTick,lastSupportTick,supportTicks;
            public float speedMps,endZ,peakRoll,rollAtContact,peakPitch,peakBrickPushM,endBrickPushM;
            public float minGapM,maxTightGapM,flatGapM;
            public int exactGeometrySamples;
            public bool crossed,passed,bandIntact,returnedToFloor;
            public List<CrossingSample> samples=new();
        }
        [Serializable] sealed class CrossingReport
        {
            public string rubblePackage=SPackage,rubbleArchiveSha=SArchiveSha,geometrySha=SGeometrySha;
            public string vehiclePackage,vehicleSha,unity,forceMode="geometry-only";
            public int vehicleRenderers,leftShoes,rightShoes;
            public float targetZ=BrickZ,pathStartZ=RubbleStart.z,pathEndZ=FinishZ,throttle=Throttle,stepSeconds=GroundWalker.Step;
            public bool passed;
            public CrossingCase[] cases;
        }
        struct BrickShape
        {
            public int part;
            public string shape;
        }

        Intake rubbleIntake;
        GameObject crossingBrick;
        Rigidbody crossingBody;
        readonly Dictionary<Collider,BrickShape> crossingShapes=new();
        readonly List<UnityEngine.Object> crossingResources=new();
        readonly CrossingCase[] crossingCases=new CrossingCase[CaseIds.Length];
        bool rubbleCrossingMode,crossingAutomatic,crossingPaused,crossingFinished,crossingSaveContact;
        float crossingExitAt;
        string crossingProof;
        int crossingIndex,crossingStartBeat,crossingLastBeat;
        Vector3 crossingBrickStart;
        CrossingCase crossingCase;

        void EnterVehicleRubble(string path,bool crush=false)
        {
            var data=Resources.Load<TextAsset>("RubbleV01Geometry");
            using var hash=System.Security.Cryptography.SHA256.Create();
            var sha=data?BitConverter.ToString(hash.ComputeHash(data.bytes)).Replace("-","").ToLowerInvariant():"";
            if(sha!=SGeometrySha)throw new InvalidDataException("S rubble geometry differs from the verified Toy Yard member");
            rubbleIntake=JsonUtility.FromJson<Intake>(data.text);
            if(rubbleIntake.schema!="ai-rts.building.rubble.geometry.v0.1"||rubbleIntake.wallBrick!=12||
                rubbleIntake.fragments.Length!=2||rubbleIntake.material!="S")
                throw new InvalidDataException("S/12 rubble source does not match the trial");
            crossingProof=path;
            if(path!=null)Directory.CreateDirectory(path);
            vehicle.IsRubbleSurface=crossingShapes.ContainsKey;
            rubbleCrossingMode=crossingAutomatic=true;
            if(crush)StartCrush(0);
            else StartCrossing(0);
        }

        void StartCrossing(int index)
        {
            crossingIndex=index;
            if(crossingBrick)
            {
                crossingBrick.SetActive(false);
                Destroy(crossingBrick);
            }
            crossingShapes.Clear();
            foreach(var resource in crossingResources)Destroy(resource);
            crossingResources.Clear();
            crossingBody=null;
            crossingSaveContact=crossingPaused=crossingFinished=false;
            crossingCase=new CrossingCase{
                id=CaseIds[index],side=index==0?"none":index<=2?"left":"right",
                minGapM=1,maxTightGapM=-1
            };
            crossingCases[index]=crossingCase;
            vehicle.Driving=true;
            vehicle.ResetAt(RubbleStart,0);
            crossingStartBeat=crossingLastBeat=vehicle.SupportBeat;
            if(index!=0)MountCrossingBrick(index%2==0,index<=2);
            vehicle.Input(0,0,RubbleStart+Vector3.forward*20,false,false);
            PositionCrossingCamera();
            Physics.SyncTransforms();
        }

        void MountCrossingBrick(bool half,bool left)
        {
            var selected=rubbleIntake.states.Single(state=>state.phase==(half?"half-support":"rested"));
            var body=selected.bodies.Single(item=>item.members.Contains(24));
            var targetSide=vehicle.TrackSideIndex(left);
            float fragmentX=half?selected.fragments.Single(piece=>piece.partId==24).position.x:body.position.x;
            float fragmentZ=half?selected.fragments.Single(piece=>piece.partId==24).position.z:body.position.z;
            var translation=new Vector3(RubbleStart.x+vehicle.TrackCentre(targetSide)-fragmentX,0,BrickZ-fragmentZ);
            crossingCase.source=selected.phase;
            crossingCase.sourceBeat=selected.beat;
            crossingBrick=new GameObject("S 墙原砖 12 · "+(half?"半砖 24":"整砖"));
            crossingBrick.transform.SetPositionAndRotation(body.position+translation,body.rotation);
            crossingBody=crossingBrick.AddComponent<Rigidbody>();
            crossingBody.mass=body.massKg;
            crossingBody.linearDamping=body.linearDamping;
            crossingBody.angularDamping=body.angularDamping;
            foreach(var placement in selected.fragments.Where(item=>body.members.Contains(item.partId)))
            {
                var part=rubbleIntake.fragments.Single(item=>item.partId==placement.partId);
                var holder=new GameObject("S/12/"+part.partId);
                holder.transform.SetParent(crossingBrick.transform,false);
                holder.transform.SetPositionAndRotation(placement.position+translation,placement.rotation);
                holder.transform.localScale=placement.scale;
                var visible=new Mesh{name=holder.name,vertices=part.vertices,normals=part.normals,uv=part.uv,subMeshCount=part.surfaces.Length};
                crossingResources.Add(visible);
                for(int i=0;i<part.surfaces.Length;i++)visible.SetTriangles(part.surfaces[i].triangles,i);
                holder.AddComponent<MeshFilter>().sharedMesh=visible;
                var paint=Resources.Load<Shader>("CampusModelPaint");
                if(!paint)throw new InvalidDataException("Missing S wall's locked surface shader");
                holder.AddComponent<MeshRenderer>().sharedMaterials=part.surfaces.Select(surface=>
                {
                    var material=new Material(paint);
                    material.SetColor("_BaseColor",surface.rgba);
                    crossingResources.Add(material);
                    return material;
                }).ToArray();
                for(int i=0;i<part.colliders.Length;i++)
                {
                    var source=part.colliders[i];
                    var mesh=new Mesh{name=holder.name+"/"+i,vertices=source.vertices,triangles=source.triangles};
                    crossingResources.Add(mesh);
                    var collider=holder.AddComponent<MeshCollider>();
                    collider.cookingOptions=(MeshColliderCookingOptions)source.cookingOptions;
                    collider.convex=source.convex;
                    collider.sharedMesh=mesh;
                    collider.contactOffset=source.contactOffset;
                    collider.sharedMaterial=new PhysicsMaterial{
                        staticFriction=source.staticFriction,dynamicFriction=source.dynamicFriction,bounciness=source.bounciness,
                        frictionCombine=Enum.Parse<PhysicsMaterialCombine>(source.frictionCombine),
                        bounceCombine=Enum.Parse<PhysicsMaterialCombine>(source.bounceCombine)
                    };
                    crossingResources.Add(collider.sharedMaterial);
                    crossingShapes.Add(collider,new BrickShape{part=part.partId,shape=mesh.name});
                }
            }
            crossingBody.centerOfMass=crossingBrick.transform.InverseTransformPoint(body.centreOfMass+translation);
            crossingBrickStart=crossingBrick.transform.position;
            crossingBody.Sleep();
        }

        void PositionCrossingCamera()
        {
            float side=crossingIndex<=2?-1:1;
            var focus=new Vector3(RubbleStart.x,0,Mathf.Lerp(BrickZ,vehicle.Position.z,.42f));
            var offset=new Vector3(side*3.25f,1.98f,-1.82f);
            eye.fieldOfView=44;
            eye.transform.SetPositionAndRotation(focus+offset,Quaternion.LookRotation(focus+Vector3.up*.34f-(focus+offset)));
        }

        void UpdateVehicleRubble()
        {
            if(trackComparison){UpdateTrackComparison();return;}
            if(rubbleCrushMode){UpdateCrush();return;}
            PositionCrossingCamera();
            if(Input.GetKeyDown(KeyCode.Space)&&!crossingFinished)crossingPaused=!crossingPaused;
            if(Input.GetKeyDown(KeyCode.R)){crossingAutomatic=false;StartCrossing(crossingIndex);}
            for(int i=0;i<CaseIds.Length;i++)
                if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i))){crossingAutomatic=false;StartCrossing(i);}
            if(Input.GetKeyDown(KeyCode.Return)){crossingAutomatic=true;StartCrossing(0);}
        }

        void AdvanceVehicleRubble()
        {
            if(trackComparison){if(trackProof==null)AdvanceTrackComparison();return;}
            if(rubbleCrushMode){AdvanceCrush();return;}
            if(crossingPaused)return;
            if(crossingFinished)
            {
                if(!crossingAutomatic||Time.time<crossingExitAt)return;
                if(crossingIndex+1<CaseIds.Length){StartCrossing(crossingIndex+1);return;}
                crossingAutomatic=false;
                if(crossingProof!=null)FinishRubbleReport();
                return;
            }
            vehicle.Input(vehicle.Position.z<FinishZ?Throttle:0,0,RubbleStart+Vector3.forward*20,false,false);
            vehicle.Fixed(Time.fixedDeltaTime,_=>false);
            if(vehicle.SupportBeat==crossingLastBeat)return;
            crossingLastBeat=vehicle.SupportBeat;
            int sampleTick=crossingLastBeat-crossingStartBeat;
            var sample=ReadCrossingSample(sampleTick);
            crossingCase.samples.Add(sample);
            if(sample.supports.Length>0)
            {
                crossingCase.supportTicks++;
                crossingCase.lastSupportTick=sampleTick;
                if(crossingCase.fromSupportTick==0)
                {
                    crossingCase.fromSupportTick=sampleTick;
                    if(crossingProof!=null&&!crossingSaveContact)
                    {
                        crossingSaveContact=true;
                        StartCoroutine(SaveRubbleContact(crossingCase));
                    }
                }
                crossingCase.rollAtContact=Mathf.Max(crossingCase.rollAtContact,Mathf.Abs(sample.signedRoll));
            }
            if(sample.gapMeasured)
            {
                crossingCase.exactGeometrySamples++;
                crossingCase.minGapM=Mathf.Min(crossingCase.minGapM,sample.physicalGapM);
                if(sample.supports.Length>0)crossingCase.maxTightGapM=Mathf.Max(crossingCase.maxTightGapM,sample.physicalGapM);
            }
            crossingCase.peakRoll=Mathf.Max(crossingCase.peakRoll,Mathf.Abs(sample.signedRoll));
            crossingCase.peakPitch=Mathf.Max(crossingCase.peakPitch,Mathf.Abs(sample.pitch));
            crossingCase.peakBrickPushM=Mathf.Max(crossingCase.peakBrickPushM,sample.brickPushM);
            crossingCase.endBrickPushM=sample.brickPushM;
            if((vehicle.Position.z>=FinishZ&&vehicle.Speed<.01f)||sampleTick>=185)
            {
                crossingFinished=true;
                crossingExitAt=Time.time+(crossingProof==null?1.2f:.3f);
                crossingCase.endZ=vehicle.Position.z;
                crossingCase.crossed=vehicle.Position.z>=FinishZ;
                crossingCase.blockingCollider=vehicle.LastBlock;
                crossingCase.bandIntact=vehicle.DetachedSide<0;
                crossingCase.flatGapM=vehicle.MeasureFlatGearGap();
                crossingCase.returnedToFloor=sample.supports.Length==0&&Mathf.Abs(crossingCase.flatGapM-.003f)<.008f;
                bool contactOk=crossingIndex==0
                    ? crossingCase.supportTicks==0&&crossingCase.peakRoll<.15f
                    : crossingCase.supportTicks>=3&&crossingCase.rollAtContact>.75f&&
                      crossingCase.exactGeometrySamples>=3&&crossingCase.minGapM>=-ContactAllowance;
                crossingCase.passed=crossingCase.crossed&&crossingCase.bandIntact&&crossingCase.returnedToFloor&&contactOk;
                Debug.Log($"RUBBLE_VEHICLE case={crossingCase.id} passed={crossingCase.passed} support={crossingCase.supportTicks} roll={crossingCase.peakRoll:F2} gap={crossingCase.minGapM:F4} drift={crossingCase.peakBrickPushM:F4}");
            }
        }

        CrossingSample ReadCrossingSample(int sampleTick)
        {
            int side=vehicle.TrackSideIndex(crossingCase.side=="left");
            var measured=new List<CrossingContact>();
            float minimum=float.PositiveInfinity;
            foreach(var obstacle in crossingShapes)
                minimum=Mathf.Min(minimum,vehicle.ActualRubbleGap(obstacle.Key,side,out _));
            for(int patch=0;patch<4;patch++)
            {
                var hit=vehicle.SupportProbe(patch);
                if(!hit.collider||patch/2!=side||!crossingShapes.TryGetValue(hit.collider,out var shape))continue;
                float meshGap=vehicle.ActualRubbleGap(hit.collider,side,out var visibleContact);
                float normalGap=meshGap*visibleContact.normal.y;
                if(!float.IsFinite(meshGap)||Mathf.Abs(normalGap)>ContactAllowance||
                    !vehicle.IsActiveSupport(patch,ContactAllowance))continue;
                measured.Add(new CrossingContact{
                    tick=sampleTick,piece_id=shape.part,t_s=sampleTick*(double)GroundWalker.Step,dt_s=GroundWalker.Step,
                    vehicle_id="testground-t34",side=crossingCase.side,patch_id=patch%2==0?"front":"rear",
                    contact_part="tread",rubble_instance_id=crossingCase.id+"/S",shape_id=shape.shape,
                    point_world_m=visibleContact.point,normal_world=visibleContact.normal,gap_m=normalGap,mesh_vertical_gap_m=meshGap
                });
            }
            var up=vehicle.GroundUp;
            var current=crossingBody?crossingBody.position:Vector3.zero;
            return new CrossingSample{
                tick=sampleTick,vehicle=vehicle.Position,brick=current,speed=vehicle.Speed,
                signedRoll=Mathf.Atan2(-up.x,up.y)*Mathf.Rad2Deg,pitch=Mathf.Atan2(up.z,up.y)*Mathf.Rad2Deg,
                brickPushM=crossingBody?Vector2.Distance(new Vector2(current.x,current.z),new Vector2(crossingBrickStart.x,crossingBrickStart.z)):0,
                gapMeasured=float.IsFinite(minimum),physicalGapM=float.IsFinite(minimum)?minimum:0,supports=measured.ToArray()
            };
        }

        IEnumerator SaveRubbleContact(CrossingCase current)
        {
            yield return new WaitForEndOfFrame();
            current.contactImage=current.id+".png";
            var screenshot=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(crossingProof,current.contactImage),screenshot.EncodeToPNG());
            Destroy(screenshot);
        }

        void FinishRubbleReport()
        {
            bool opposite=crossingCases[1].samples.Where(s=>s.supports.Length>0).Select(s=>s.signedRoll).DefaultIfEmpty().Average()*
                crossingCases[3].samples.Where(s=>s.supports.Length>0).Select(s=>s.signedRoll).DefaultIfEmpty().Average()<0 &&
                crossingCases[2].samples.Where(s=>s.supports.Length>0).Select(s=>s.signedRoll).DefaultIfEmpty().Average()*
                crossingCases[4].samples.Where(s=>s.supports.Length>0).Select(s=>s.signedRoll).DefaultIfEmpty().Average()<0;
            var report=new CrossingReport{
                cases=crossingCases,vehiclePackage=vehicle.Version,vehicleSha=vehicle.Digest,unity=Application.unityVersion,
                vehicleRenderers=vehicle.Renderers,leftShoes=vehicle.RetainedShoes(0),rightShoes=vehicle.RetainedShoes(1),
                passed=opposite&&vehicle.Renderers==203&&vehicle.Version=="t34-game-candidate-v2-8"&&
                    vehicle.RetainedShoes(0)==67&&vehicle.RetainedShoes(1)==67&&crossingCases.All(item=>item.passed)
            };
            File.WriteAllText(Path.Combine(crossingProof,"vehicle-rubble.json"),JsonUtility.ToJson(report,true));
            Debug.Log("TESTGROUND_RUBBLE_VEHICLE "+report.passed);
            Application.Quit(report.passed?0:1);
        }

        void DrawVehicleRubble()
        {
            if(trackComparison){DrawTrackComparison();return;}
            if(rubbleCrushMode){DrawCrush();return;}
            GUI.skin.font=font;
            GUI.Box(new Rect(14,12,548,126),"");
            GUI.Label(new Rect(28,24,500,28),"T-34 · S 墙真实落砖联验");
            GUI.Label(new Rect(28,53,500,26),$"{crossingIndex+1}/5  {CourseNames[crossingIndex]}   {(crossingPaused?"暂停":crossingFinished?"完成":"驶过中")}");
            GUI.Label(new Rect(28,79,520,24),$"车身横倾 {crossingCase.peakRoll:F1}°    砖水平位移 {crossingCase.peakBrickPushM*100:F1} cm    实际支撑 {crossingCase.supportTicks} 拍");
            GUI.Label(new Rect(28,103,520,26),"1–5 切换    Enter 连播    空格 暂停    R 重跑");
        }
    }

    internal sealed partial class GroundVehicle
    {
        internal Func<Collider,bool> IsRubbleSurface;
        internal int SupportBeat=>beat;
        internal int TrackSideIndex(bool left)
        {
            int leftIndex=TrackCentre(0)<TrackCentre(1)?0:1;
            return left?leftIndex:1-leftIndex;
        }
        internal RaycastHit SupportProbe(int patch)=>contacts[patch];
        internal bool IsActiveSupport(int patch,float allowance)
            => !Airborne&&float.IsFinite(patchSupportY[patch])&&Mathf.Abs(patchSupportY[patch]-Position.y)<=allowance;

        internal float ActualRubbleGap(Collider surface,int side,out RaycastHit closest,bool prune=false,int patch=-1)
        {
            closest=default;
            var bounds=surface.bounds;
            float best=float.PositiveInfinity;
            foreach(var shoe in model.TrackShoes(side))
            {
                if(!shoe.enabled)continue;
                var box=shoe.bounds;
                if(box.min.y>bounds.max.y+.16f||box.max.x<bounds.min.x||box.min.x>bounds.max.x||
                    box.max.z<bounds.min.z||box.min.z>bounds.max.z)continue;
                var mesh=shoe.GetComponent<MeshFilter>().sharedMesh;
                if(!fleetGearVertices.TryGetValue(mesh,out var vertices))
                    fleetGearVertices.Add(mesh,vertices=mesh.vertices);
                var matrix=shoe.localToWorldMatrix;
                foreach(var vertex in vertices)
                {
                    var point=matrix.MultiplyPoint3x4(vertex);
                    if(point.y>bounds.max.y+.16f||point.x<bounds.min.x||point.x>bounds.max.x||
                        point.z<bounds.min.z||point.z>bounds.max.z)continue;
                    if(patch>=0 && (model.Root.InverseTransformPoint(point).z>=centre.z)!=(patch%2==0))continue;
                    if(prune&&point.y-bounds.max.y>best)continue;
                    var start=new Vector3(point.x,bounds.max.y+.04f,point.z);
                    if(!surface.Raycast(new Ray(start,Vector3.down),out var hit,bounds.size.y+.07f)||hit.normal.y<.34f)continue;
                    float gap=point.y-hit.point.y;
                    if(gap<best){best=gap;closest=hit;}
                }
            }
            return best;
        }
    }
}
