using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

// Cover follows the mesh that received it. The wall factory keeps ownership of every collider.
internal sealed class BuildingSnow
{
    readonly Dictionary<Transform, Receiver> receivers = new();
    readonly HashSet<Transform> visible = new();
    readonly Dictionary<Transform, Skin> skins = new();
    readonly HashSet<Skin> exposed = new();
    // Dense indices cover the original building; pieces which travel outside use the sparse map.
    readonly Dictionary<Vector2Int,float> dirtyColumns = new();
    readonly int x0,z0,nx,nz;
    readonly float[] dirtyTop;
    readonly int[] scanStamp;
    int generation;
    bool hasDirty;
    int Index(Vector2Int c){
        int x=c.x-x0,z=c.y-z0;
        return (uint)x<(uint)nx && (uint)z<(uint)nz ? z*nx+x : -1;
    }
    readonly List<Transform> replacements = new();
    bool fullScan = true;
    readonly Material snow;
    bool drawn = true;
    internal float SkyHeight { get; }
    internal bool Enabled = true;
    internal int Mask {get;}
    readonly Dictionary<Collider,Transform> owners=new();
    readonly Dictionary<EntityId,Transform> ownersById=new();
    readonly List<Skin> rescanned=new();
    readonly List<(Transform owner,Vector3 point)> discover=new();

    readonly List<Patch> checks=new();
    internal int MeshWrites { get; private set; }
    internal int ExposureRays {get;private set;}
    internal int SkyCells {get;private set;}
    internal double ScanMs, MeshMs;

    internal double queueMs, commandMs, jobMs, resultMs, groundMs;
    internal static double Clock()=>System.Diagnostics.Stopwatch.GetTimestamp()*1000.0/System.Diagnostics.Stopwatch.Frequency;
    readonly Transform projection;
    internal BuildingSnow(MeshCollider[] shapes, GroundSurfaceAssets assets,Transform projection=null)
    {
        this.projection=projection;
        float top = 3f;
        foreach (var shape in shapes)
        {
            var filter=shape.GetComponentInParent<MeshFilter>();
            if(!filter)throw new System.InvalidOperationException("Missing receiving mesh: "+shape.name);
            var t=filter.transform;
            owners.Add(shape,t);
            ownersById[shape.GetEntityId()]=t;
            Mask |= 1 << shape.gameObject.layer;
            if(!receivers.ContainsKey(t))
                receivers.Add(t,new Receiver(t));
            top = Mathf.Max(top, shape.bounds.max.y + 1f);
        }
        if(shapes.Length>0){
            var bounds=shapes[0].bounds;
            foreach(var shape in shapes)bounds.Encapsulate(shape.bounds);
            var footprint=Footprint(bounds);
            x0=footprint.xMin;z0=footprint.yMin;
            nx=Mathf.Min(256,footprint.width);nz=Mathf.Min(256,footprint.height);
        }
        dirtyTop=new float[nx*nz];scanStamp=new int[nx*nz];
        SkyHeight = top;
        snow = new Material(assets.Load<Shader>("BuildingSnow"));
        snow.mainTexture = assets.Load<Texture2D>("snow_02_diff_1k");
    }

    // Cache vertical columns in world space. A moving piece uncovers its old footprint
    // and may shelter another receiver under its new footprint.
    const float ColumnWidth=.30f;
    static Vector2Int Column(Vector3 p)=>new(Mathf.FloorToInt(p.x/ColumnWidth),Mathf.FloorToInt(p.z/ColumnWidth));
    static RectInt Footprint(Bounds bounds){
        var a=Column(bounds.min-Vector3.one*.008f);var b=Column(bounds.max+Vector3.one*.008f);
        return new RectInt(a,b-a+Vector2Int.one);
    }
    bool Dirty(RectInt area,float minY){
        foreach(var p in area.allPositionsWithin)if(Dirty(p,minY))return true;
        return false;
    }
    bool Dirty(Vector2Int column,float y){
        int i=Index(column);
        if(i>=0)return scanStamp[i]==generation && dirtyTop[i]>=y-.008f;
        return dirtyColumns.TryGetValue(column,out float top) && top>=y-.008f;
    }
    void Mark(RectInt area,float top){
        foreach(var p in area.allPositionsWithin){
            hasDirty=true;
            int i=Index(p);
            if(i>=0){
                if(scanStamp[i]!=generation || top>dirtyTop[i])dirtyTop[i]=top;
                scanStamp[i]=generation;
                continue;
            }
            if(!dirtyColumns.TryGetValue(p,out float previous)||top>previous)dirtyColumns[p]=top;
        }
    }
    internal bool SkyDirty(Vector3 point)=>fullScan || Dirty(Column(point),float.NegativeInfinity);
    internal bool NeedsSky(Vector3 point){
        if(!fullScan && !Dirty(Column(point),float.NegativeInfinity))return false;
        SkyCells++;return true;
    }
    internal void BeginScan(bool force){
        fullScan|=force;
        generation++;hasDirty=false;dirtyColumns.Clear();visible.Clear();replacements.Clear();
        foreach(var kv in receivers){
            var r=kv.Value;
            float previousTop=r.top;
            if(!r.UpdateFootprint(kv.Key,out var previous,out bool changedShapes))continue;
            Mark(previous,previousTop);Mark(r.area,r.top);
            if(!fullScan && changedShapes && kv.Key)replacements.Add(kv.Key);
        }
        foreach(var t in replacements)
            foreach(var collider in t.GetComponentsInChildren<MeshCollider>())
                if(collider.enabled && !owners.ContainsKey(collider))RegisterReplacement(collider);
    }
    internal void See(Collider hit)
    {
        if(owners.TryGetValue(hit,out var t)){visible.Add(t);return;}
        var mesh=hit as MeshCollider;
        if(mesh && RegisterReplacement(mesh))visible.Add(owners[mesh]);
    }
    bool RegisterReplacement(MeshCollider hit){
        var mesh=hit;
        var filter=mesh.GetComponentInParent<MeshFilter>();
        if(!filter)return false;
        // A material may replace a damaged hull with a new child under the original piece.
        var parent=filter.transform;
        while(parent && !receivers.ContainsKey(parent))parent=parent.parent;
        if(!parent)return false;
        var t=filter.transform;
        owners[hit]=t;
        ownersById[hit.GetEntityId()]=t;
        if(!receivers.ContainsKey(t)){
            var r=new Receiver(t);
            r.UpdateFootprint(t,out _,out _);
            receivers[t]=r;
            Mark(r.area,r.top);
        }
        return true;
    }

    struct FaceProbe { internal Vector3 centre, normal; }
    sealed class Receiver
    {
        internal FaceProbe[] faces;
        readonly MeshCollider[] shapes;
        internal readonly MeshRenderer renderer;
        internal RectInt area;
        internal float bottom,top;
        internal Receiver(Transform t){
            renderer=t.GetComponent<MeshRenderer>();
            faces=Probes(t.GetComponent<MeshFilter>().sharedMesh);
            shapes=t.GetComponentsInChildren<MeshCollider>();
        }
        Matrix4x4 previousPose;
        int previousState;
        internal bool UpdateFootprint(Transform t,out RectInt previous,out bool changedShapes){
            previous=area;
            var pose=t?t.localToWorldMatrix:default;
            int state=renderer && renderer.enabled && renderer.gameObject.activeInHierarchy?1:0;
            bool alive=state==1;
            foreach(var shape in shapes) state=unchecked(state*31+(shape && shape.enabled?1:0));
            changedShapes=state!=previousState;
            if(pose==previousPose && !changedShapes)return false;
            previousPose=pose;previousState=state;
            var bounds=alive?renderer.bounds:default;
            area=alive?Footprint(bounds):default;bottom=bounds.min.y;top=bounds.max.y;
            return true;
        }
    }
    static FaceProbe[] Probes(Mesh source)
    {
        var points=source.vertices;
        var indices=source.triangles;
        var probes=new FaceProbe[indices.Length/3];
        for(int i=0;i<indices.Length;i+=3){
            var a=points[indices[i]]; var b=points[indices[i+1]]; var c=points[indices[i+2]];
            probes[i/3]=new FaceProbe{centre=(a+b+c)/3f,normal=Vector3.Cross(b-a,c-a).normalized};
        }
        return probes;
    }

    internal void Deposit(float metres, int wind)
    {
        if (!Enabled || metres <= 0f) return;
        var start=System.Diagnostics.Stopwatch.GetTimestamp();
        foreach(var skin in exposed)
            if(skin.Active && skin.Deposit(metres,wind)) MeshWrites++;
        MeshMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
    }

    internal void EndScan()
    {
        if(!Enabled || (!fullScan && !hasDirty))return;
        double start=Clock();
        checks.Clear();rescanned.Clear();discover.Clear();
        // A face narrower than one ground cell can fall between every sky ray.
        // Include it through a sample on its actual mesh, independent of the ground grid.
        foreach (var entry in receivers)
        {
            var owner=entry.Key;
            if(!owner || !entry.Value.renderer || !entry.Value.renderer.enabled || !owner.gameObject.activeInHierarchy){
                if(skins.TryGetValue(owner,out var old))exposed.Remove(old);
                continue;
            }
            if(!fullScan && !Dirty(entry.Value.area,entry.Value.bottom))continue;
            if(skins.TryGetValue(owner,out var existing)){
                existing.QueueExposure();rescanned.Add(existing);
                continue;
            }
            if(visible.Contains(owner)) continue;
            var matrix=owner.localToWorldMatrix;
            foreach(var face in entry.Value.faces){
                if(matrix.MultiplyVector(face.normal).normalized.y<.64f)continue;
                discover.Add((owner,matrix.MultiplyPoint3x4(face.centre)));
            }
        }
        DiscoverVisible();
        foreach (var owner in visible)
        {
            if (!owner || !owner.gameObject.activeInHierarchy || !owner.GetComponent<MeshRenderer>().enabled) continue;
            if (!skins.ContainsKey(owner))
            {
                var skin = new Skin(owner, snow,this);
                skins.Add(owner, skin);
                skin.SetVisible(drawn);
                skin.QueueExposure();rescanned.Add(skin);
            }
        }
        queueMs+=Clock()-start;
        CheckPatches();
        foreach(var skin in rescanned){
            if(skin.CollectExposed())exposed.Add(skin);else exposed.Remove(skin);
        }
        fullScan=false;
    }

    // Two independent buffers let the workers cast a block while the main thread
    // prepares the next one. All jobs finish before any material or physics step.
    const int FacesPerBlock=4096;
    sealed class RayBlock {
        internal NativeArray<RaycastCommand> rays;
        internal NativeArray<RaycastHit> hits;
        internal Unity.Jobs.JobHandle handle;
        internal int first,count;
        internal void Allocate(){
            if(rays.IsCreated)return;
            rays=new NativeArray<RaycastCommand>(4*FacesPerBlock,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            hits=new NativeArray<RaycastHit>(4*FacesPerBlock,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
        }
        internal void Dispose(){
            if(count>0)handle.Complete();
            if(rays.IsCreated)rays.Dispose();
            if(hits.IsCreated)hits.Dispose();
        }
    }
    readonly RayBlock[] blocks={new RayBlock(),new RayBlock()};

    void CheckPatches(){
        var scene=Physics.defaultPhysicsScene;
        var query=new QueryParameters(Mask,false,QueryTriggerInteraction.Ignore,Physics.queriesHitBackfaces);
        void Ray(NativeArray<RaycastCommand> dst,int n,Vector3 p){
            float sky=Mathf.Max(SkyHeight,p.y+.5f);
            dst[n]=new RaycastCommand(scene,new Vector3(p.x,sky,p.z),Vector3.down,query,sky-p.y+.008f);
        }
        bool Received(RaycastHit h,Transform owner,float y)=>
            ownersById.TryGetValue(h.colliderEntityId,out var actual) && actual==owner && Mathf.Abs(h.point.y-y)<=.006f;
        void Collect(RayBlock block){
            if(block.count==0)return;
            double start=Clock();
            block.handle.Complete();
            jobMs+=Clock()-start;start=Clock();
            for(int i=0;i<block.count;i++){
                var p=checks[block.first+i];int n=i*4;
                p.exposed=Received(block.hits[n],p.owner,p.worldCentre.y) && Received(block.hits[n+1],p.owner,p.worldA.y)
                    && Received(block.hits[n+2],p.owner,p.worldB.y) && Received(block.hits[n+3],p.owner,p.worldC.y);
            }
            block.count=0;resultMs+=Clock()-start;
        }
        for(int first=0,b=0;first<checks.Count;first+=FacesPerBlock,b^=1){
            var block=blocks[b];Collect(block);
            double start=Clock();
            block.Allocate();block.first=first;
            int count=Mathf.Min(FacesPerBlock,checks.Count-first);
            for(int i=0;i<count;i++){
                var p=checks[first+i];int n=i*4;
                Ray(block.rays,n,p.worldCentre);Ray(block.rays,n+1,p.worldA);Ray(block.rays,n+2,p.worldB);Ray(block.rays,n+3,p.worldC);
            }
            block.handle=RaycastCommand.ScheduleBatch(block.rays.GetSubArray(0,count*4),block.hits.GetSubArray(0,count*4),64,1,default);
            block.count=count;
            Unity.Jobs.JobHandle.ScheduleBatchedJobs();
            commandMs+=Clock()-start;
        }
        Collect(blocks[0]);Collect(blocks[1]);
        ExposureRays+=checks.Count*4;
    }

    void DiscoverVisible(){
        if(discover.Count==0)return;
        var block=blocks[0];block.Allocate();
        var scene=Physics.defaultPhysicsScene;
        var query=new QueryParameters(Mask,false,QueryTriggerInteraction.Ignore,Physics.queriesHitBackfaces);
        for(int start=0;start<discover.Count;start+=block.rays.Length){
            int count=Mathf.Min(discover.Count-start,block.rays.Length);
            for(int i=0;i<count;i++){
                var p=discover[start+i].point;
                float sky=Mathf.Max(SkyHeight,p.y+.5f);
                block.rays[i]=new RaycastCommand(scene,new Vector3(p.x,sky,p.z),Vector3.down,query,sky-p.y+.008f);
            }
            RaycastCommand.ScheduleBatch(block.rays.GetSubArray(0,count),block.hits.GetSubArray(0,count),64,1,default).Complete();
            for(int i=0;i<count;i++){
                var q=discover[start+i];var h=block.hits[i];
                if(!visible.Contains(q.owner) && h.collider && Mathf.Abs(h.point.y-q.point.y)<=.006f &&
                    FacesSky(q.owner,q.point,SkyHeight))visible.Add(q.owner);
            }
            ExposureRays+=count;
        }
    }

    bool FacesSky(Transform owner, Vector3 centre, float sky)
    {
        ExposureRays++;
        sky=Mathf.Max(sky,centre.y+.5f);
        return Physics.Raycast(new Vector3(centre.x,sky,centre.z),Vector3.down,out var hit,
            sky-centre.y+.008f,Mask,QueryTriggerInteraction.Ignore) &&
            owners.TryGetValue(hit.collider,out var actual) && actual==owner && Mathf.Abs(hit.point.y-centre.y)<=.006f;
    }

    internal void AfterMotion()
    {
        if (!Enabled) return;
        foreach (var entry in skins)
            if(entry.Key && entry.Key.gameObject.activeInHierarchy){
                entry.Value.SyncProjectedPose();
                if(!entry.Key.GetComponent<MeshRenderer>().enabled)entry.Value.SetVisible(false);
                else if(entry.Value.ShedOverturned()) MeshWrites++;
            }else entry.Value.SetVisible(false);
    }

    internal void Display(bool on)
    {
        drawn = on;
        foreach (var s in skins.Values) s.SetVisible(on && Enabled);
    }

    internal float DepthAt(RaycastHit hit)
    {
        return owners.TryGetValue(hit.collider,out var t) && skins.TryGetValue(t,out var skin) ? skin.DepthAt(hit.point) : 0f;
    }

    internal void Clear()
    {
        fullScan=true;exposed.Clear();
        visible.Clear();
        foreach (var skin in skins.Values) skin.Clear();
    }

    internal void Dispose()
    {
        foreach(var block in blocks)block.Dispose();
        foreach (var skin in skins.Values) skin.Dispose();
        Object.Destroy(snow);
    }

    sealed class Patch
    {
        internal Transform owner;
        internal int samplePose=-1;
        internal bool up;
        internal Vector3 a, b, c, normal, centre;
        internal float depth;
        internal bool exposed;
        internal Vector2Int ca,cb,cc,cm;
        internal float minY;
        internal Vector3 worldCentre,worldA,worldB,worldC;
    }

    sealed class Skin
    {
        readonly Transform owner;
        readonly Mesh mesh;
        readonly MeshRenderer display;
        readonly Bounds bounds;
        readonly List<Patch> patches = new();
        readonly List<Patch> lit = new();
        readonly List<Vector3> points = new();
        readonly List<Vector3> normals = new();
        readonly List<Vector2> uv = new();
        readonly List<(Vector3 position,Vector3 growth,Vector2 tex,Vector2 texGrowth,Patch face)> vertexShape=new();
        int drawnPatches;
        readonly List<int> indices = new();
        readonly Dictionary<(Vector3 a, Vector3 b), Patch> rim = new();
        readonly Matrix4x4 textureFrame;
        Quaternion checkedRotation;
        Matrix4x4 exposurePose;
        int poseRevision;
        bool upwardCurrent;
        readonly List<Patch> upward=new();

        readonly BuildingSnow cover;
        internal bool Active=>owner && owner.gameObject.activeInHierarchy;
        internal Skin(Transform owner, Material mat, BuildingSnow cover)
        {
            this.cover=cover; this.owner = owner;
            checkedRotation = owner.rotation;
            textureFrame = owner.localToWorldMatrix;
            var source = owner.GetComponent<MeshFilter>().sharedMesh;
            bounds = source.bounds;
            var verts = source.vertices;
            var tris = source.triangles;
            for (int i=0; i<tris.Length; i+=3)
                Divide(verts[tris[i]], verts[tris[i+1]], verts[tris[i+2]]);
            var obj = new GameObject("Settled snow");
            obj.transform.SetParent(cover.projection?cover.projection:owner, false);
            mesh = new Mesh { name = "Attached snow cover" };
            mesh.MarkDynamic();
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            display = obj.AddComponent<MeshRenderer>();
            display.sharedMaterial = mat;
            SyncProjectedPose();
        }

        internal void SyncProjectedPose(){
            if(!cover.projection)return;
            var t=display.transform;
            t.localPosition=owner.position;t.localRotation=owner.rotation;t.localScale=owner.lossyScale;
            display.enabled=cover.drawn && cover.Enabled && owner.GetComponent<MeshRenderer>().enabled;
        }

        // Bisect long faces so a lower course can keep a bare half beneath its neighbour.
        void Divide(Vector3 a, Vector3 b, Vector3 c)
        {
            var cross = Vector3.Cross(b-a,c-a);
            if (cross.sqrMagnitude < 1e-14f) return;
            float ab=(a-b).sqrMagnitude, bc=(b-c).sqrMagnitude, ca=(c-a).sqrMagnitude;
            if (Mathf.Max(ab, Mathf.Max(bc, ca)) > .095f*.095f)
            {
                if (ab >= bc && ab >= ca) { var m=(a+b)*.5f; Divide(a,m,c); Divide(m,b,c); }
                else if (bc >= ca) { var m=(b+c)*.5f; Divide(a,b,m); Divide(a,m,c); }
                else { var m=(c+a)*.5f; Divide(a,b,m); Divide(m,b,c); }
                return;
            }
            patches.Add(new Patch{owner=owner,a=a,b=b,c=c,centre=(a+b+c)/3f,normal=cross.normalized});
        }

        internal void QueueExposure()
        {
            var matrix = owner.localToWorldMatrix;
            bool all=cover.fullScan || matrix!=exposurePose;
            // Unity's == tolerates small pose changes. Use the historic dirty rule for
            // selecting faces, and exact matrix equality for reusing their ray coordinates.
            if(!matrix.Equals(exposurePose)){poseRevision++;upwardCurrent=false;}
            bool rebuildList=all && !upwardCurrent;
            if(rebuildList)upward.Clear();
            exposurePose=matrix;
            foreach(var p in upwardCurrent?upward:patches){
                if(!all && !cover.Dirty(p.cm,p.minY) && !cover.Dirty(p.ca,p.minY) &&
                    !cover.Dirty(p.cb,p.minY) && !cover.Dirty(p.cc,p.minY))continue;
                p.exposed=false;
                if(p.samplePose!=poseRevision){
                    p.samplePose=poseRevision;
                    p.up=matrix.MultiplyVector(p.normal).normalized.y>=.64f;
                    if(!p.up)continue;
                    p.worldCentre=matrix.MultiplyPoint3x4(p.centre);
                    p.worldA=matrix.MultiplyPoint3x4(Vector3.Lerp(p.a,p.centre,.05f));
                    p.worldB=matrix.MultiplyPoint3x4(Vector3.Lerp(p.b,p.centre,.05f));
                    p.worldC=matrix.MultiplyPoint3x4(Vector3.Lerp(p.c,p.centre,.05f));
                    p.cm=Column(p.worldCentre);p.ca=Column(p.worldA);p.cb=Column(p.worldB);p.cc=Column(p.worldC);
                    p.minY=Mathf.Min(Mathf.Min(p.worldA.y,p.worldB.y),Mathf.Min(p.worldC.y,p.worldCentre.y));
                }
                if(p.up){cover.checks.Add(p);if(rebuildList)upward.Add(p);}
            }
            if(rebuildList)upwardCurrent=true;
        }
        internal bool CollectExposed(){
            lit.Clear();
            foreach(var p in patches)if(p.exposed)lit.Add(p);
            return lit.Count>0;
        }

        internal bool Deposit(float metres,int wind)
        {
            bool changed=false;
            bool uniform=drawnPatches!=0 && lit.Count==drawnPatches;
            float firstDelta=-1;
            var matrix=owner.localToWorldMatrix;
            foreach(var p in lit){
                float before=p.depth;
                var normal=matrix.MultiplyVector(p.normal).normalized;
                float catchment = Mathf.Max(0f, normal.y - wind * .6f * normal.z);
                p.depth = Mathf.Min(ThinSurface.MaxSnowMetres, p.depth + metres*catchment);
                float delta=p.depth-before;
                if(firstDelta<0)firstDelta=delta;
                uniform &= before>=.0002f && delta==firstDelta;
                changed |= delta>0;
            }
            if(changed){
                if(uniform)UpdateThickness();else Rebuild();
            }
            return changed;
        }

        // With the same lit faces and equal growth, rim edges and normals stay fixed.
        // Evaluate from the local base so repeated deposits do not accumulate drift.
        void UpdateThickness(){
            for(int i=0;i<vertexShape.Count;i++){
                var v=vertexShape[i];
                points[i]=v.position+v.growth*v.face.depth;
                uv[i]=v.tex+v.texGrowth*v.face.depth;
            }
            mesh.SetVertices(points);mesh.SetUVs(0,uv);mesh.RecalculateBounds();
        }

        internal bool ShedOverturned()
        {
            var rotation = owner.rotation;
            if (Quaternion.Angle(checkedRotation, rotation) < 1f) return false;
            checkedRotation = rotation;
            bool changed = false;
            foreach (var p in patches)
                if (p.depth > 0 && (rotation*p.normal).y < .45f) { p.depth=0; changed=true; }
            if (changed) Rebuild();
            return changed;
        }

        internal float DepthAt(Vector3 world)
        {
            var local = owner.InverseTransformPoint(world);
            float best = float.PositiveInfinity, depth = 0;
            foreach (var p in patches)
            {
                if ((owner.rotation*p.normal).y < .64f) continue;
                var ab=p.b-p.a; var bc=p.c-p.b; var ca=p.a-p.c;
                if(Vector3.Dot(Vector3.Cross(ab,local-p.a),p.normal)<-1e-7f ||
                   Vector3.Dot(Vector3.Cross(bc,local-p.b),p.normal)<-1e-7f ||
                   Vector3.Dot(Vector3.Cross(ca,local-p.c),p.normal)<-1e-7f) continue;
                float d = Mathf.Abs(Vector3.Dot(local-p.a,p.normal));
                if (d < best) { best=d; depth=p.depth; }
            }
            return best<.006f?depth:0f;
        }

        Vector3 Growth(Vector3 v, Patch p, out Vector3 normal)
        {
            float near=v.z-bounds.min.z, far=bounds.max.z-v.z;
            float bevel=1-Mathf.Clamp01(Mathf.Min(near,far)/.045f);
            bevel*=1-Mathf.Abs(p.normal.z);
            float sign=near<far?-1:1;
            var anchor=textureFrame.MultiplyPoint3x4(v);
            float detail=Mathf.PerlinNoise(anchor.x*6.5f,anchor.z*6.5f);
            normal=(p.normal+Vector3.forward*(sign*bevel*.65f)).normalized;
            return p.normal*(1-bevel*bevel*(.25f+.1f*detail))+
                Vector3.forward*(sign*bevel*(.10f+.12f*detail));
        }

        static Vector2 Project(Vector3 at)=>new Vector2(at.x+at.y*.21f,at.z+at.y*.16f)*.58f;
        int Vertex(Vector3 p, Vector3 normal,Vector3 growth,Patch face)
        {
            int i=points.Count;
            var tex=Project(textureFrame.MultiplyPoint3x4(p));
            var texGrowth=Project(textureFrame.MultiplyVector(growth));
            points.Add(p+growth*face.depth);normals.Add(normal);uv.Add(tex+texGrowth*face.depth);
            vertexShape.Add((p,growth,tex,texGrowth,face));
            return i;
        }

        void Edge(Vector3 a, Vector3 b, Patch face)
        {
            if (rim.TryGetValue((b,a), out var other) &&
                Vector3.Dot(face.normal,other.normal)>.999f && Mathf.Abs(face.depth-other.depth)<.0001f)
                rim.Remove((b,a));
            else rim[(a,b)]=face;
        }

        void Skirt(Vector3 a, Vector3 b, Patch p)
        {
            var topA=Growth(a,p,out var nA); var topB=Growth(b,p,out var nB);
            var side=Vector3.Cross(b-a,p.normal).normalized;
            int i=Vertex(a,side,Vector3.zero,p); Vertex(b,side,Vector3.zero,p);
            Vertex(b,(side+nB).normalized,topB,p); Vertex(a,(side+nA).normalized,topA,p);
            indices.Add(i); indices.Add(i+1); indices.Add(i+2);
            indices.Add(i); indices.Add(i+2); indices.Add(i+3);
        }

        void Rebuild()
        {
            points.Clear(); normals.Clear(); uv.Clear(); indices.Clear(); rim.Clear();vertexShape.Clear();drawnPatches=0;
            foreach(var p in patches)
            {
                if (p.depth < .0002f) continue;
                drawnPatches++;
                var a=Growth(p.a,p,out var nA); var b=Growth(p.b,p,out var nB); var c=Growth(p.c,p,out var nC);
                int i=Vertex(p.a,nA,a,p); Vertex(p.b,nB,b,p); Vertex(p.c,nC,c,p);
                indices.Add(i); indices.Add(i+1); indices.Add(i+2);
                Edge(p.a,p.b,p); Edge(p.b,p.c,p); Edge(p.c,p.a,p);
            }
            foreach(var e in rim) Skirt(e.Key.a,e.Key.b,e.Value);
            mesh.Clear();
            if (points.Count==0) return;
            mesh.indexFormat=points.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(points); mesh.SetNormals(normals); mesh.SetUVs(0,uv); mesh.SetTriangles(indices,0);
        }

        internal void SetVisible(bool on) { if (display) display.enabled=on; }
        internal void Clear() { foreach(var p in patches) p.depth=0; drawnPatches=0;mesh.Clear(); }
        internal void Dispose() { Object.Destroy(mesh); if(display)Object.Destroy(display.gameObject); }
    }
}
