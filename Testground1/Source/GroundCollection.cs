using System;
using System.Collections.Generic;
using System.Linq;
using MaterialDestruction;
using MaterialDestruction.Campus;
using MaterialDestruction.Sample;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DormPlay
{
    internal sealed class GroundCollection : IDisposable
    {
        internal sealed class Entry
        {
            internal string Id, Zone, Source;
            internal Transform Root;
            internal float LabelHeight;
            internal Action<Vector3,Vector3,float,float> Impact;
            internal Action<float> Pose;
            internal ConcreteWallRuntime Structure;
            internal int Renderers, Hulls;
        }
        readonly CampusKit kit=new();
        readonly List<Action> cleanup=new();
        readonly Dictionary<Collider,Entry> targets=new();
        readonly List<Entry> entries=new();
        readonly Transform root;
        internal IReadOnlyList<Entry> Entries=>entries;
        internal Specimen Fence { get; }
        internal bool TryGet(Collider collider,out Entry entry)=>targets.TryGetValue(collider,out entry);

        internal GroundCollection(Transform parent,Shader shader,bool selectedFixtures=false)
        {
            root=CampusKit.Node("Blind collection",parent,Vector3.zero);
            const float width=3.52f;
            for(int i=0;i<(selectedFixtures?0:4);i++){
                string id=((char)('A'+i)).ToString();
                var centre=new Vector3((i-1.5f)*5,0,13);
                var host=CampusKit.Node(id,root,centre);
                if(i==0)AddOriginal(id,"brick",host,width,false,true);
                else if(i==2)AddOriginal(id,"brick",host,width,false,false);
                else{
                    var recipe=new BrickWallSpec{width=width,height=1.959f,profile=i==1?"D":"B"};
                    var a=Vector3.left*width*.5f;var b=-a;
                    var sample=new StyledBrickSpan(kit,host,a,b,27,recipe);
                    cleanup.Add(sample.Dispose);
                    Register(id,"brick","styled-brick-"+recipe.profile,sample.root,2.16f,
                        (point,dir,force,now)=>sample.Hit(point,force,now),sample.Pose);
                }
            }
            var fence=CampusKit.Node("E",root,new Vector3(13f,0,4.65f));
            var metal=fence.gameObject.AddComponent<ConcreteWallRuntime>();
            metal.Mount(fence.position,Quaternion.identity,0,shader,Specimen.Fill.Steel,fence:true);
            Fence=metal.Wall;
            Register("E","rail","shared-steel-network",Fence.Root,2.17f,null,null,metal);

            if(!selectedFixtures){
                var misc=CampusKit.Node("Misc",root,new Vector3(-13f,0,4.65f));
                AddBranch(CampusKit.Node("F",misc,Vector3.left*1.1f));
                AddCeramic(CampusKit.Node("G",misc,Vector3.right*1.1f));
                AddMasonry(Specimen.MasonryForm.HardWall,new Vector3(12.5f,0,13),"shared-support-masonry");
            }
            AddMasonry(Specimen.MasonryForm.SoftWall,new Vector3(7.5f,0,8.8f),"shared-support-masonry-s");
            if(!selectedFixtures)
                AddMasonry(Specimen.MasonryForm.Column,new Vector3(-7.5f,0,7.5f),"shared-support-masonry-column");

            void AddMasonry(Specimen.MasonryForm form,Vector3 position,string source)
            {
                string id=Specimen.MasonryName(form);
                var host=CampusKit.Node(id+" mounting",root,position);
                var runtime=host.gameObject.AddComponent<ConcreteWallRuntime>();
                runtime.Mount(position,Quaternion.identity,0,shader,Specimen.Fill.Masonry,kit,form);
                Register(id,"brick",source,runtime.RenderRoot,2.16f,null,null,runtime);
            }
        }

        internal bool TryPiece(Collider collider,out Specimen.Piece piece)
        {
            foreach(var entry in entries)
                if(entry.Structure&&entry.Structure.Targets.TryGetValue(collider,out piece))return true;
            piece=null;
            return false;
        }

        void AddOriginal(string id,string zone,Transform host,float width,bool metal,bool flex)
        {
            float half=(width+.38f)*.5f;
            var a=Vector3.left*half;var b=-a;
            var span=new BoundarySpan(kit,host,a,b,metal,27);
            cleanup.Add(span.Dispose);
            if(!flex){
                Register(id,zone,metal?"campus-041-iron":"campus-041-brick",span.root,2.17f,
                    (point,dir,force,now)=>span.Hit(point,force,now),span.Pose);
                return;
            }
            var study=new WallStudySpan(span,2,width);
            float at=-20,peak=0,held=0,position=0;
            bool retained=true;
            Register(id,zone,"wall-study-validated",span.root,2.17f,
                (point,dir,force,now)=>{
                    if(!retained)study.Retain(position,Mathf.Max(held,study.Amount*study.Retention));
                    at=now;position=point.x;
                    peak=Mathf.Clamp01(Mathf.Max(held,study.Amount)+force*.65f);
                    retained=false;
                    if(force>=.68f||peak>=.98f)span.Hit(point,force,now);
                },
                now=>{
                    if(!retained){
                        float age=now-at;
                        float phase=age<.15f ? Mathf.SmoothStep(held,peak,age/.15f) :
                            Mathf.SmoothStep(peak,Mathf.Max(held,peak*study.Retention),(age-.15f)/.38f);
                        study.ContactX=position;study.Amount=phase;
                        if(age>=.53f){
                            held=Mathf.Max(held,peak*study.Retention);
                            study.Retain(position,held);retained=true;
                        }
                    }
                    study.Pose(now);
                });
        }

        void AddBranch(Transform host)
        {
            kit.Solid(host,"Bench",new Vector3(0,.39f,0),new Vector3(1.37f,.78f,.80f),"64766C",true);
            var root=CampusKit.Node("Branch workbench",host,new Vector3(-.42f,.92f,0));
            var shader=Resources.Load<Shader>("WoodWorkbench");
            var wood=new Material(shader);
            cleanup.Add(()=>Object.Destroy(wood));
            var branch=new BranchModel(new BranchProfile());
            var skin=new BranchSkin();
            root.gameObject.AddComponent<MeshFilter>().sharedMesh=skin.Mesh;
            root.gameObject.AddComponent<MeshRenderer>().sharedMaterial=wood;
            cleanup.Add(()=>Object.Destroy(skin.Mesh));
            var hulls=new List<CapsuleCollider>();
            for(int i=0;i<BranchModel.Links;i+=2)
                hulls.Add(CampusKit.Node("Branch link",root,Vector3.zero).gameObject.AddComponent<CapsuleCollider>());
            void Hulls()
            {
                int stop=branch.Detached?branch.CrackJoint:BranchModel.Links;
                for(int i=0;i<hulls.Count;i++){
                    int a=i*2;
                    var hull=hulls[i]; hull.enabled=a<stop;
                    if(a>=stop)continue;
                    var delta=branch.Centers[Mathf.Min(a+2,stop)]-branch.Centers[a];
                    hull.transform.SetLocalPositionAndRotation(branch.Centers[a]+delta*.5f,
                        Quaternion.FromToRotation(Vector3.up,delta.normalized));
                    hull.radius=branch.Radius((float)a/BranchModel.Links);
                    hull.height=delta.magnitude+2*hull.radius;
                }
            }
            skin.Update(branch,0,BranchModel.Links);
            Hulls();
            float drive=0,contact=.7f,until=-1,next=0;
            float refreshUntil=-1;
            var previous=new Vector3[branch.Centers.Length];
            Register("F","misc","material-lab-branch",root,.52f,
                (point,dir,force,now)=>{
                    if(branch.Detached)return;
                    contact=Mathf.Clamp(point.x/branch.Profile.length,.12f,1);
                    drive=(dir.y>0?1:-1)*Mathf.Lerp(.27f,1.6f,force);
                    until=now+.19f;refreshUntil=now+.75f;next=now;
                },
                now=>{
                    if(branch.Detached||now>refreshUntil||now<next)return;
                    Array.Copy(branch.Centers,previous,previous.Length);
                    branch.Step(now<until?drive:0,contact);
                    next+=BranchModel.StepSeconds;
                    skin.Update(branch,0,branch.Detached?branch.CrackJoint:BranchModel.Links);
                    Hulls();
                    if(!branch.Detached)return;
                    var fragment=CampusKit.Node("Released branch",root,Vector3.zero).gameObject;
                    var tip=new BranchSkin();tip.Update(branch,branch.CrackJoint,BranchModel.Links);
                    fragment.AddComponent<MeshFilter>().sharedMesh=tip.Mesh;
                    fragment.AddComponent<MeshRenderer>().sharedMaterial=wood;
                    BranchFragment.Attach(fragment,branch,previous,.08f);
                    cleanup.Add(()=>Object.Destroy(tip.Mesh));
                });
        }

        void AddCeramic(Transform host)
        {
            kit.Solid(host,"Bench",new Vector3(0,.40f,0),new Vector3(1.15f,.80f,.8f),"64766C",true);
            var root=CampusKit.Node("Ceramic workbench",host,Vector3.up*.80f);
            var glaze=new Material(Resources.Load<Shader>("CeramicFinish"));
            glaze.SetColor("_Tint",new Color(.67f,.51f,.33f));
            cleanup.Add(()=>Object.Destroy(glaze));
            var dish=root.gameObject.AddComponent<CeramicSpecimen>();dish.Initialize(glaze);
            Register("G","misc","material-lab-ceramic",root,.64f,(point,dir,force,now)=>{
                var ball=new GameObject("Ceramic striker"){layer=2};
                ball.transform.SetParent(host,false);
                ball.transform.position=root.TransformPoint(point)-dir*.043f;
                ball.AddComponent<SphereCollider>().radius=.018f;
                var body=ball.AddComponent<Rigidbody>();
                body.useGravity=false;
                body.mass=.19f;body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
                dish.ListenTo(body,null);
                body.linearVelocity=dir*Mathf.Lerp(.7f,4.15f,force);
                Object.Destroy(ball,.35f);
            },null);
        }

        void Register(string id,string zone,string source,Transform root,float labelHeight,
            Action<Vector3,Vector3,float,float> impact,Action<float> pose,ConcreteWallRuntime structure=null)
        {
            var entry=new Entry{Id=id,Zone=zone,Source=source,Root=root,LabelHeight=labelHeight,Impact=impact,Pose=pose,Structure=structure};
            entries.Add(entry);
            foreach(var collider in root.GetComponentsInChildren<Collider>()){
                if(!collider.enabled)continue;
                if(structure==null)targets.Add(collider,entry);
                entry.Hulls++;
            }
            var renderers=root.GetComponentsInChildren<Renderer>();
            entry.Renderers=renderers.Count(r=>r.sharedMaterials.All(m=>m&&m.shader&&m.shader.isSupported));
            if(entry.Renderers==0||entry.Renderers!=renderers.Length||entry.Hulls==0)
                throw new InvalidOperationException("Missing display or collision for sample "+id);
        }

        internal void Hit(Entry entry,Vector3 point,Vector3 direction,int strength,float now)
        {
            float force=Mathf.Clamp01(strength/34f);
            entry.Impact(entry.Root.InverseTransformPoint(point),direction.normalized,force,now);
        }
        internal void Pose(float now,bool pushing)
        {
            foreach(var entry in entries){
                entry.Pose?.Invoke(now);
                if(entry.Structure)entry.Structure.Wall.SettleMasonry(Time.fixedDeltaTime,now,pushing);
            }
        }
        public void Dispose()
        {
            foreach(var release in cleanup)release();
            kit.Dispose();
        }
    }
}
