using System;
using System.Collections.Generic;
using UnityEngine;

// Both materials consume the same contact sample. The hard base is the sole collider.
public sealed partial class ThinSurface : MonoBehaviour
{
    public enum Kind { Snow, Sand, Hard }
    const int Size = 256;
    const float Span = 8, Cell = Span / Size;
    public const float Depth = .030f;
    Rect area = new Rect(-4,-4,8,8);
    int columns, rows, tileColumns;
    byte[][] marks;
    public Rect LocalArea => area;
    readonly Texture2D[] masks = new Texture2D[2];
    readonly Material[] materials = new Material[3];
    readonly HashSet<int> snowCells = new();
    readonly List<int> filled = new();
    internal struct Print { internal int tick,x,z; internal float proximity, impact; }
    internal List<Print> Recording;
    internal int Tick;
    bool[] touched;
    bool dirty;
    float snowfallRemainder;
    MeshRenderer surface;
    public Kind Selected {get; private set;}
    public int ContactSamples {get; private set;}
    public int AreaCells {get; private set;}
    public int SandCells {get; private set;}
    public int UpdatedTiles {get; private set;}
    public int SnowVolume {get; private set;}
    public int SandVolume {get; private set;}
    public int SnowCells => snowCells.Count;
    public bool FlatDrawing {get; private set;}
    public bool Snowing;

    GroundSurfaceAssets assets;
    public void Setup(GroundSurfaceAssets sourceAssets=null)
    {
        if(surface)throw new InvalidOperationException("Ground already assembled");
        columns=Mathf.RoundToInt(area.width/Cell);rows=Mathf.RoundToInt(area.height/Cell);
        tileColumns=(columns+15)/16;
        touched=new bool[tileColumns*((rows+15)/16)];
        marks=new[]{new byte[columns*rows],new byte[columns*rows]};
        assets=sourceAssets??new GroundSurfaceAssets();
        var part = new GameObject("Thin layer"); part.transform.SetParent(transform, false);
        // The renderer displaces vertices within the thin covering above the hard substrate.
        part.transform.localPosition = Vector3.up * Depth;
        part.AddComponent<MeshFilter>().sharedMesh = Grid();
        surface = part.AddComponent<MeshRenderer>();
        surface.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var graph = assets.Load<Shader>("GroundCover");
        if (!graph || !graph.isSupported) throw new InvalidOperationException("Ground cover shader unavailable");
        for(int i=0;i<2;i++) {
            string source = i==0 ? "snow_02" : "aerial_beach_02";
            var albedo = assets.Load<Texture2D>(source+"_diff_1k");
            var normal = assets.Load<Texture2D>(source+"_nor_gl_1k");
            if(!albedo || !normal) throw new InvalidOperationException("Missing physical surface maps: "+source);
            var mask = new Texture2D(columns,rows,TextureFormat.R8,true,true) {wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            mask.SetPixelData(marks[i],0); mask.Apply();
            masks[i]=mask;
            var mat = new Material(graph);
            mat.SetTexture("_MainTex",albedo); mat.SetTexture("_Normal",normal);
            mat.SetTexture("_SplatMap",mask);
            mat.SetVector("_SurfaceRect",new Vector4(area.xMin,area.yMin,area.width,area.height));
            mat.SetFloat("_Depth",Depth); mat.SetFloat("_Sand",i);
            materials[i]=mat;
        }
        materials[2]=new Material(assets.Load<Material>("HardGround"));
        SetupWeather();
        Select(Kind.Snow);
    }

    Mesh Grid()
    {
        int segmentsX=Mathf.RoundToInt(area.width*24), segmentsZ=Mathf.RoundToInt(area.height*24);
        edge=segmentsX+1;gridRows=segmentsZ+1;
        var vertices=new Vector3[edge*gridRows]; var uv=new Vector2[vertices.Length];
        var indices=new int[segmentsX*segmentsZ*6]; int n=0;
        for(int z=0;z<gridRows;z++) for(int x=0;x<edge;x++){
            int i=z*edge+x;
            uv[i]=new Vector2((float)x/segmentsX,(float)z/segmentsZ);
            vertices[i]=new Vector3(area.xMin+uv[i].x*area.width,0,area.yMin+uv[i].y*area.height);
            if(z==segmentsZ||x==segmentsX)continue;
            indices[n++]=i; indices[n++]=i+edge; indices[n++]=i+1;
            indices[n++]=i+1; indices[n++]=i+edge; indices[n++]=i+edge+1;
        }
        var mesh=new Mesh{name="Thin surface"};
        if(vertices.Length>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices=vertices;mesh.uv=uv;mesh.triangles=indices;
        mesh.RecalculateNormals();mesh.RecalculateTangents();
        mesh.bounds=new Bounds(new Vector3(area.center.x,0,area.center.y),new Vector3(area.width,.3f,area.height));
        return mesh;
    }

    public void Select(Kind kind)
    {
        Selected=kind; surface.sharedMaterial=materials[(int)kind];
          BuildingCover?.Display(kind==Kind.Snow);
        surface.transform.localPosition=Vector3.up*(kind==Kind.Hard?.001f:Depth);
    }
    public void SetFlat(bool flat)
    {
        FlatDrawing=flat;
        for(int i=0;i<2;i++)materials[i].SetFloat("_Depth",flat?0:Depth);
    }
    public void ResetMarks()
    {
        foreach(var map in marks) Array.Clear(map,0,map.Length);
        snowCells.Clear();snowfallRemainder=0;
        SnowVolume=SandVolume=AreaCells=SandCells=ContactSamples=0;dirty=true;
    }
    static int Pixel(float world)=>Mathf.Clamp(Mathf.FloorToInt((world/Span+.5f)*Size),0,Size-1);
    int PixelX(float x)=>Mathf.Clamp(Mathf.FloorToInt((x-area.xMin)/Cell),0,columns-1);
    int PixelZ(float z)=>Mathf.Clamp(Mathf.FloorToInt((z-area.yMin)/Cell),0,rows-1);
    public byte At(Vector3 position,Kind kind)=>kind==Kind.Hard?(byte)0:marks[(int)kind][PixelZ(position.z)*columns+PixelX(position.x)];
    public Vector3 DeepestNear(Vector3 at,float radius)
    {
        int best=0; var result=at;
        for(int z=PixelZ(at.z-radius);z<=PixelZ(at.z+radius);z++)for(int x=PixelX(at.x-radius);x<=PixelX(at.x+radius);x++){
            int v=marks[0][z*columns+x];if(v<=best)continue;
            best=v;result=new Vector3((x+.5f)*Cell+area.xMin,0,(z+.5f)*Cell+area.yMin);
        }return result;
    }
    public bool Stamp(Collider hull,Vector3 contact,float impact,out Vector3 witness)
    {
        var offset=transform.position;
        var b=hull.bounds;b.center-=offset;
        witness=contact; bool measured=false;
        if((!Hills && b.min.y>Depth)||b.min.x>area.xMax||b.max.x<area.xMin||b.min.z>area.yMax||b.max.z<area.yMin)return false;
        // Probe each actual convex half from below. Only material within the soft layer leaves a mark.
        for(int z=PixelZ(b.min.z);z<=PixelZ(b.max.z);z++)for(int x=PixelX(b.min.x);x<=PixelX(b.max.x);x++){
            var origin=new Vector3((x+.5f)*Cell+area.xMin,-.12f,(z+.5f)*Cell+area.yMin);
            float baseY=BaseAt(origin);
            origin.y+=baseY;
            if(!hull.Raycast(new Ray(origin+offset,Vector3.up),out var hit,.12f+Depth))continue;
            float proximity=Mathf.Clamp01(1-Mathf.Max(0,hit.point.y-offset.y-baseY)/Depth);
            Write(x,z,proximity,impact);
            if(!measured || hit.point.y<witness.y)witness=hit.point;
            measured=true;
        }
        // A corner narrower than one cell can still register a real contact.
        var local=contact-offset;
        float gap=local.y-BaseAt(local);
        if(gap>=-.015f && gap<=Depth && local.x>area.xMin && local.x<area.xMax && local.z>area.yMin && local.z<area.yMax){
            Write(PixelX(local.x),PixelZ(local.z),.66f,impact);
            if(!measured)witness=contact;
            measured=true;
        }
        if(measured)ContactSamples++;
        return measured;
    }
    void Write(int x,int z,float proximity,float impact)
    {
        int cell=z*columns+x;
        int snow=Mathf.RoundToInt(255*proximity*Mathf.Lerp(.82f,1,impact));
        int sand=Mathf.RoundToInt(255*proximity*Mathf.Lerp(.46f,.76f,impact));
        bool changed=false;
        if(snow>marks[0][cell]){
            if(marks[0][cell]==0){AreaCells++;snowCells.Add(cell);}
            SnowVolume+=snow-marks[0][cell];marks[0][cell]=(byte)snow;changed=true;
        }
        if(sand>marks[1][cell]){
            if(marks[1][cell]==0)SandCells++;
            SandVolume+=sand-marks[1][cell];marks[1][cell]=(byte)sand;changed=true;
        }
        if(changed){dirty=true;touched[(z/16)*tileColumns+x/16]=true;
            Recording?.Add(new Print{tick=Tick,x=x,z=z,proximity=proximity,impact=impact});
        }
    }
    internal void Replay(Print p)=>Write(p.x,p.z,p.proximity,p.impact);
    public void FillSnow(float dt)
    {
        if(!Snowing || snowCells.Count==0)return;
        snowfallRemainder+=dt*22;int amount=(int)snowfallRemainder;if(amount==0)return;
        snowfallRemainder-=amount;filled.Clear();bool changed=false;
        foreach(int idx in snowCells){
            float x=(idx%columns+.5f)*Cell+area.xMin,z=(idx/columns+.5f)*Cell+area.yMin;
            var local=new Vector3(x,0,z);
            float sky=BuildingCover?.SkyHeight??(transform.position.y+3);
            var top=transform.position+local;top.y=sky;
            if(Physics.Raycast(top,Vector3.down,out _,Mathf.Max(0,sky-transform.position.y-BaseAt(local)-.0005f),BuildingCover?.Mask??(1<<8),QueryTriggerInteraction.Ignore))continue;
            int add=Math.Min(amount,(int)marks[0][idx]);marks[0][idx]-=(byte)add;SnowVolume-=add;
            changed|=add>0;
            if(marks[0][idx]==0)filled.Add(idx);
            touched[(idx/columns/16)*tileColumns+(idx%columns)/16]=true;
        }
        foreach(int idx in filled)snowCells.Remove(idx);
        dirty|=changed;
    }
    public void Flush()
    {
        FlushWeather();
        UpdatedTiles=0;
        if(!dirty)return;
        for(int i=0;i<touched.Length;i++){if(touched[i])UpdatedTiles++;touched[i]=false;}
        for(int i=0;i<2;i++){masks[i].SetPixelData(marks[i],0);masks[i].Apply();}
        dirty=false;
    }
    partial void ReleaseLiveDisplay();
    void OnDestroy()
    {
        ReleaseSky();
        BuildingCover?.Dispose();
        foreach(var m in materials)if(m)Destroy(m);
        foreach(var m in masks)if(m)Destroy(m);
        if(surface)Destroy(surface.GetComponent<MeshFilter>().sharedMesh);
        if(weatherMap)Destroy(weatherMap);
        ReleaseLiveDisplay();
    }
}

