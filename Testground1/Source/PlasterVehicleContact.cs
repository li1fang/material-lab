using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        internal Action<Vector3,Quaternion,Vector3,Quaternion,float> ObserveFinishTravel {get;set;}
        float pendingFinishLoss;

        internal float QueueFinishLoss(float removedVolume,float resistance)
        {
            float speed=Mathf.Abs(Speed);
            if(speed<=.001f||resistance<=0)return 0;
            // The game uses work per volume, with a per-step cap that keeps this a drag.
            float loss=Mathf.Min(.15f*speed,40f*resistance*removedVolume/Mathf.Max(speed,.45f));
            pendingFinishLoss+=loss;
            return loss;
        }

        void ApplyFinishLoss()
        {
            Speed=Mathf.MoveTowards(Speed,0,pendingFinishLoss);
            pendingFinishLoss=0;
        }
    }

    public sealed partial class GroundLab
    {
        readonly Dictionary<Collider,(PlasterVolume volume,PlasterVolume.Cell cell,PowerWall.Cell solid)> vehiclePlaster=new();
        readonly HashSet<Mesh> vehiclePlasterMeshes=new();
        readonly Dictionary<PlasterVolume.Cell,float> plasterTravelSinceCut=new();
        Action<PlasterVolume.Cell,float,int> observeFinishVehicleContact;
        float plasterDrag,plasterLossApplied;

        void EnableVehiclePlasterContacts()
        {
            string value=GetHouseArg(Environment.GetCommandLineArgs(),"--plaster-drag");
            if(value!=null&&(!float.TryParse(value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,
                out plasterDrag)||!float.IsFinite(plasterDrag)||plasterDrag<0||plasterDrag>1))
                throw new ArgumentException("Plaster drag must be between zero and one.");
            foreach(var sculpture in sculptures)sculpture.RegisterVehicleHulls(vehiclePlaster,vehiclePlasterMeshes);
            vehicle.ObserveFinishTravel=SweepVehiclePlaster;
            Physics.SyncTransforms();
        }

        void DisposeVehiclePlasterContacts()
        {
            foreach(var mesh in vehiclePlasterMeshes)if(mesh)Destroy(mesh);
            vehiclePlasterMeshes.Clear();
            vehiclePlaster.Clear();
        }

        void SweepVehiclePlaster(Vector3 start,Quaternion startRotation,Vector3 end,Quaternion endRotation,float seconds)
        {
            var hull=vehicle.ChassisCollider;
            var half=hull.size*.5f;
            float angle=Quaternion.Angle(startRotation,endRotation);
            float travel=Vector3.Distance(start,end);
            float edgeTravel=travel+angle*Mathf.Deg2Rad*half.magnitude;
            if(edgeTravel<.0002f||vehiclePlaster.Count==0)return;
            const int finishLayer=1<<2;
            const QueryTriggerInteraction includeTriggers=QueryTriggerInteraction.Collide;
            var hits=new Dictionary<PlasterVolume.Cell,(PlasterVolume volume,PowerWall.Cell solid,Vector3 point,Vector3 direction)>();
            void Note(Collider collider,Vector3 point,Vector3 direction){
                if(!vehiclePlaster.TryGetValue(collider,out var finish)||finish.cell.free||hits.ContainsKey(finish.cell))return;
                hits.Add(finish.cell,(finish.volume,finish.solid,point,direction));
            }
            int slices=Mathf.Max(1,Mathf.CeilToInt(angle/2f));
            var oldCentre=start+startRotation*hull.center;
            for(int slice=1;slice<=slices;slice++){
                float t=(float)slice/slices;
                var orientation=Quaternion.Slerp(startRotation,endRotation,t);
                var centre=Vector3.Lerp(start,end,t)+orientation*hull.center;
                var delta=centre-oldCentre;
                var direction=delta.sqrMagnitude>.00000001f?delta.normalized:orientation*Vector3.forward;
                if(delta.sqrMagnitude>.00000001f){
                    var middle=Quaternion.Slerp(startRotation,endRotation,(slice-.5f)/slices);
                    foreach(var hit in Physics.BoxCastAll(oldCentre,half,direction,middle,delta.magnitude,finishLayer,includeTriggers)){
                        if(hit.distance<=.000001f)continue;
                        Note(hit.collider,hit.point,direction);
                    }
                }
                foreach(var shape in Physics.OverlapBox(centre,half,orientation,finishLayer,includeTriggers)){
                    Note(shape,shape.ClosestPoint(oldCentre),direction);
                }
                oldCentre=centre;
            }
            foreach(var ended in plasterTravelSinceCut.Keys.Where(cell=>!hits.ContainsKey(cell)).ToArray())
                plasterTravelSinceCut.Remove(ended);
            float speed=edgeTravel/seconds;
            int force=Mathf.Clamp(Mathf.RoundToInt(3+speed*2.4f),1,34);
            float removed=0;
            // Collect the whole sweep before changing any mesh or query hull.
            foreach(var (cell,hit) in hits.OrderBy(hit=>hit.Key.root.name,StringComparer.Ordinal)){
                if(plasterTravelSinceCut.TryGetValue(cell,out float prior)&&prior+edgeTravel<.12f){
                    plasterTravelSinceCut[cell]=prior+edgeTravel;
                    continue;
                }
                plasterTravelSinceCut[cell]=0;
                int before=hit.volume.Cuts.Count;
                hit.volume.FractureVehicleContact(cell,hit.solid,hit.point,hit.direction,force,(cut,p,n)=>{
                    removed+=cut.removedM3;
                    PostMaterialCue("石膏","崩角",cut.piece,p,n,force,cut.removedM3);
                    PostMaterialCue("石膏","脱离",cut.piece,p,n,force,cut.removedM3);
                });
                observeFinishVehicleContact?.Invoke(cell,speed,hit.volume.Cuts.Count-before);
            }
            if(removed>0)plasterLossApplied+=vehicle.QueueFinishLoss(removed,plasterDrag);
        }

        sealed partial class PlasterVolume
        {
            Dictionary<Collider,(PlasterVolume volume,Cell cell,PowerWall.Cell solid)> vehicleRegistry;
            HashSet<Mesh> vehicleMeshes;
            readonly Dictionary<Cell,Dictionary<PowerWall.Cell,MeshCollider>> vehicleHulls=new();
            internal int VehicleHullCount=>vehicleHulls.Values.Sum(hulls=>hulls.Count);

            public void RegisterVehicleHulls(Dictionary<Collider,(PlasterVolume volume,Cell cell,PowerWall.Cell solid)> registry,HashSet<Mesh> meshes)
            {
                vehicleRegistry=registry;
                vehicleMeshes=meshes;
                foreach(var cell in cells)UpdateVehicleHulls(cell);
            }

            void UpdateVehicleHulls(Cell cell)
            {
                if(vehicleRegistry==null||cell.solids==null)return;
                if(!vehicleHulls.TryGetValue(cell,out var hulls))vehicleHulls.Add(cell,hulls=new());
                foreach(var solid in hulls.Keys.Where(s=>cell.free||!cell.solids.Contains(s)).ToArray()){
                    var hull=hulls[solid];
                    hull.enabled=false;
                    vehicleRegistry.Remove(hull);
                    hulls.Remove(solid);
                    vehicleMeshes.Remove(hull.sharedMesh);
                    UnityEngine.Object.Destroy(hull.sharedMesh);
                    UnityEngine.Object.Destroy(hull.gameObject);
                }
                if(cell.free)return;
                foreach(var solid in cell.solids){
                    if(hulls.ContainsKey(solid))continue;
                    var mesh=new Mesh{name="石膏车体查询实体"};
                    var vertices=new List<Vector3>();var triangles=new List<int>();
                    foreach(var face in solid.Faces){
                        int start=vertices.Count;
                        vertices.AddRange(face.Loop);
                        for(int i=1;i<face.Loop.Length-1;i++){
                            triangles.Add(start);triangles.Add(start+i);triangles.Add(start+i+1);
                        }
                    }
                    mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);
                    var node=new GameObject(cell.root.name+"/车体查询"){layer=2};
                    node.transform.SetParent(cell.root,false);
                    var hull=node.AddComponent<MeshCollider>();
                    hull.convex=true;
                    hull.isTrigger=true;
                    hull.sharedMesh=mesh;
                    vehicleMeshes.Add(mesh);
                    vehicleRegistry.Add(hull,(this,cell,solid));
                    hulls.Add(solid,hull);
                }
            }

            public void FractureVehicleContact(Cell cell,PowerWall.Cell solid,Vector3 at,Vector3 direction,int power,Action<CutReading,Vector3,Vector3> emit)
            {
                if(cell.free||!cell.solids.Contains(solid))return;
                var local=cell.root.InverseTransformPoint(at);
                var forward=cell.root.InverseTransformDirection(direction);
                var face=solid.Faces.Where(f=>Vector3.Dot(f.Normal,forward)<-.10f)
                    .OrderBy(f=>Mathf.Abs(Vector3.Dot(f.Normal,local-f.Loop[0]))).FirstOrDefault();
                var localNormal=face?.Normal??-forward;
                var normal=cell.root.TransformDirection(localNormal);
                if(face!=null)at-=normal*Vector3.Dot(localNormal,local-face.Loop[0]);
                if(cell.paintEnvelope==null)Cut(cell,new SurfaceHit{normal=normal},at,power,17+primaryCuts,++strikes,false,emit);
                else CutPanel(cell,cell.root.InverseTransformPoint(at),localNormal,forward,power,++strikes,false,emit);
            }
        }
    }
}
