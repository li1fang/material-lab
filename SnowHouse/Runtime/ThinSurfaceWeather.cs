using System;
using Unity.Collections;
using UnityEngine;

public sealed partial class ThinSurface
{
    const int WeatherSize=96;
    int weatherCols, weatherRows, Count;
    const float BaseMm=30f, CeilingMm=116f, WeatherCell=Span/WeatherSize;
    internal const float MaxSnowMetres=CeilingMm*.001f;
    const float SnowMmPerSecond=1.25f;
    internal BuildingSnow BuildingCover {get;private set;}
    float coverSeconds;
    internal void MountSnow(MeshCollider[] shapes,bool bareStart=false,Transform projection=null)
    {
        BuildingCover=new BuildingSnow(shapes,assets,projection);
        if(bareStart){Array.Clear(layer[0],0,Count);weatherDirty=true;RefreshSky();return;}
        SeedBuildingSnow();
    }
    internal void SeedBuildingSnow()
    {
        RefreshSky(true);
        BuildingCover.Deposit(BaseMm*.001f,0);
    }
    float[][] layer;
    float[] transfer,shelter,wet,entrainment,nearBedAir;
    bool[] blocked,barrier,overhead;
    int[] deposition;
    Color32[] pixels;
    readonly RaycastHit[] surfaces=new RaycastHit[160];
    Texture2D weatherMap;
    MeshCollider hardMesh;
    Mesh terrain;
    Vector3[] bedVertices;
    int edge,gridRows;
    bool weatherDirty;
    internal bool Hills {get;private set;}
    internal int Wind {get;private set;}
    // Loose snow above a sheltered drift can travel farther once the low wind path opens.
    bool windSculptedSnow;
    public bool WindSculptedSnow {
        get=>windSculptedSnow;
        set {
            windSculptedSnow=value;
            if(materials[0])materials[0].SetFloat("_DriftSky",value?1:0);
        }
    }
    internal bool Rain {get;set;}
    internal int WeatherUploads {get;private set;}
    internal long WeatherCellsChanged {get;private set;}
    internal const float DryLine=-5;
    internal float Waterline {get;private set;}=DryLine;
    internal double AddedSnowLitres {get;private set;}
    internal double SnowTransportLitres {get;private set;}
    internal double SandTransportLitres {get;private set;}
    float weatherTime,windTime,skyAge=1;
    float MidX(int index)=>area.xMin+(index+.5f)*WeatherCell;
    float MidZ(int index)=>area.yMin+(index+.5f)*WeatherCell;
    int WeatherIndex(Vector3 p)=>Mathf.Clamp((int)((p.z-area.yMin)/WeatherCell),0,weatherRows-1)*weatherCols+
        Mathf.Clamp((int)((p.x-area.xMin)/WeatherCell),0,weatherCols-1);
    internal float LooseAt(Vector3 p,Kind k)=>layer[(int)k][WeatherIndex(p)];
    internal Vector3 CellCentreWorld(Vector3 world){
        int i=WeatherIndex(world-transform.position);
        var p=new Vector3(MidX(i%weatherCols),0,MidZ(i/weatherCols));p.y=BaseAt(p);
        return p+transform.position;
    }
    internal int SkyUpdates{get;private set;}
    internal float MoistureAt(Vector3 p)=>wet[WeatherIndex(p)];
    internal float ShelterAt(Vector3 p)=>shelter[WeatherIndex(p)];
    internal double Litres(Kind k){
        double sum=0;foreach(var mm in layer[(int)k])sum+=mm;
        return sum*WeatherCell*WeatherCell;
    }
    void SetupWeather(){
        terrain=surface.GetComponent<MeshFilter>().sharedMesh;
        bedVertices=terrain.vertices;
        weatherCols=Mathf.RoundToInt(area.width/WeatherCell);weatherRows=Mathf.RoundToInt(area.height/WeatherCell);
        Count=weatherCols*weatherRows;
        layer=new[]{new float[Count],new float[Count]};
        transfer=new float[Count];shelter=new float[Count];wet=new float[Count];entrainment=new float[Count];nearBedAir=new float[Count];
        blocked=new bool[Count];barrier=new bool[Count];overhead=new bool[Count];deposition=new int[Count];pixels=new Color32[Count];
        weatherMap=new Texture2D(weatherCols,weatherRows,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
        for(int k=0;k<2;k++)materials[k].SetTexture("_Weather",weatherMap);
        ResetWeather();FlushWeather();
    }
    internal void ResetWeather(){
        for(int k=0;k<2;k++)Array.Fill(layer[k],BaseMm);
        Array.Clear(wet,0,Count);Array.Clear(shelter,0,Count);Array.Clear(blocked,0,Count);
        Rain=false;drying=false;Wind=0;weatherTime=windTime=0;skyAge=1;SetWaterline(DryLine);weatherDirty=true;
        AddedSnowLitres=SnowTransportLitres=SandTransportLitres=0;
        coverSeconds=0;
        if(BuildingCover!=null){BuildingCover.Clear();SeedBuildingSnow();}
    }
    internal void Landscape(bool hills,Action<GameObject> bindContact){
        if(Hills==hills)return;
        Hills=hills;
        for(int i=0;i<bedVertices.Length;i++){
            var p=bedVertices[i];
            // The wall footing remains level. Two broad ridges enclose a lower saddle in the foreground.
            float fade=Mathf.SmoothStep(0,1,Mathf.Clamp01((-p.z-.25f)/.85f));
            float ridge=.205f*Mathf.Exp(-Mathf.Pow((p.x+.95f+.18f*p.z)/.94f,2))+
                       .13f*Mathf.Exp(-Mathf.Pow((p.x-2.08f-.10f*p.z)/.85f,2));
            p.y=hills?fade*ridge:0;bedVertices[i]=p;
        }
        terrain.vertices=bedVertices;terrain.RecalculateBounds();terrain.RecalculateNormals();
        if(!hardMesh){
            var bed=new GameObject("Hard substrate, relief");bed.transform.SetParent(transform,false);
            hardMesh=bed.AddComponent<MeshCollider>();bindContact?.Invoke(bed);
        }
        hardMesh.sharedMesh=null;hardMesh.sharedMesh=terrain;hardMesh.enabled=hills;
        Physics.SyncTransforms();
        RefreshSky(true);
    }
    internal float BaseAt(Vector3 p){
        if(!Hills)return 0;
        float gx=Mathf.Clamp((p.x-area.xMin)/area.width*(edge-1),0,edge-1.0001f);
        float gz=Mathf.Clamp((p.z-area.yMin)/area.height*(gridRows-1),0,gridRows-1.0001f);
        int x=(int)gx,z=(int)gz,index=z*edge+x;
        float u=gx-x,v=gz-z,a=bedVertices[index].y,b=bedVertices[index+1].y,c=bedVertices[index+edge].y,d=bedVertices[index+edge+1].y;
        return u+v<=1?a+(b-a)*u+(c-a)*v:d+(c-d)*(1-u)+(b-d)*(1-v);
    }
    internal Collider BedCollider=>hardMesh;
    internal void SetWind(int sign){
        Wind=Math.Sign(sign);windTime=0;
        if(Wind!=0)MeasureShelter();
    }
    internal void MeasureShelter(){
        Array.Clear(blocked,0,Count);Array.Clear(shelter,0,Count);Array.Clear(barrier,0,Count);
        int dir=Wind==0?1:Wind;
        // Horizontal scan at ankle height measures the actual wall and loose bricks, including holes.
        for(int x=0;x<weatherCols;x++){
            for(int h=0;h<3;h++){
                var from=new Vector3(MidX(x),.155f+h*.195f,(dir>0?area.yMin-.01f:area.yMax+.01f));
                int count=Physics.RaycastNonAlloc(from+transform.position,Vector3.forward*dir,surfaces,area.height+.02f,BuildingCover?.Mask??(1<<8),QueryTriggerInteraction.Ignore);
                if(count==surfaces.Length)throw new InvalidOperationException("Ground wind scan buffer exhausted");
                for(int n=0;n<count;n++){
                    int z=Mathf.Clamp((int)((surfaces[n].point.z-transform.position.z-area.yMin)/WeatherCell),0,weatherRows-1);
                    int idx=z*weatherCols+x;
                    shelter[idx]=1;
                    barrier[idx]=true;
                    if(h==0)blocked[idx]=true;
                }
            }
            float wake=0;
            int cellsSinceToe=weatherRows;
            for(int step=0;step<weatherRows;step++){
                int z=dir>0?step:weatherRows-1-step,i=z*weatherCols+x;
                if(shelter[i]>0)wake=1;
                shelter[i]=wake;wake*=.921f;
                if(WindSculptedSnow){
                    cellsSinceToe=blocked[i]?0:cellsSinceToe+1;
                    nearBedAir[i]=Mathf.SmoothStep(0,1,Mathf.InverseLerp(6,15,cellsSinceToe));
                }
            }
        }
        Array.Fill(deposition,-1);
        // Near a standing obstruction, wind scours its toe and carries loose material over it.
        for(int x=0;x<weatherCols;x++){
            int obstacle=-1000,outer=-1000;
            for(int step=weatherRows-1;step>=0;step--){
                int z=dir>0?step:weatherRows-1-step,i=z*weatherCols+x;
                if(barrier[i]){
                    if(Math.Abs(z-obstacle)>2)outer=z;
                    obstacle=z;continue;
                }
                int distance=Math.Abs(z-obstacle);
                if(distance>13)continue;
                int landing=outer+dir*(2+distance/2);
                if(landing<=1 || landing>=weatherRows-2 || barrier[landing*weatherCols+x])continue;
                deposition[i]=landing*weatherCols+x;
                entrainment[i]=Mathf.SmoothStep(1,0,(distance-1)/13f);
            }
        }
        // A mortar-width slit does not cast a full cell-width jet. Average neighbouring air columns.
        for(int pass=0;pass<2;pass++){
            Array.Copy(shelter,transfer,Count);
            for(int z=0;z<weatherRows;z++)for(int x=1;x<weatherCols-1;x++){
                int i=z*weatherCols+x;shelter[i]=(transfer[i-1]+2*transfer[i]+transfer[i+1])*.25f;
            }
        }
    }
    internal void WeatherStep(float dt){
        if(Wind==0 && !Rain && !Snowing && !drying)return;
        weatherTime+=dt;
        if(weatherTime+1e-6f<.1f)return;
        float seconds=weatherTime;weatherTime=0;
        if(Snowing || Rain){
            skyAge+=seconds;
            if(skyAge>=.5f){RefreshSky();skyAge=0;}
        }else skyAge=1;
        if(Wind!=0){
            windTime+=seconds;if(windTime>=.5f){MeasureShelter();windTime=0;}
            Transport(0,seconds);Transport(1,seconds);
        }
        if(Snowing){
            // Deposit new loose snow separately from the visible recovery of a compressed print.
            for(int i=0;i<Count;i++){
                if(overhead[i])continue;
                float add=Mathf.Min(CeilingMm-layer[0][i],seconds*SnowMmPerSecond);
                if(add<=0)continue;
                layer[0][i]+=add;AddedSnowLitres+=add*WeatherCell*WeatherCell;
            }
            weatherDirty=true;
            coverSeconds+=seconds;
            if(coverSeconds>=.5f){
                BuildingCover?.Deposit(coverSeconds*SnowMmPerSecond*.001f,Wind);
                coverSeconds=0;
            }
        }
        if(Rain||drying){
            drying=false;
            for(int i=0;i<Count;i++){
                float before=wet[i];
                wet[i]=Rain && !overhead[i]?Mathf.Min(1,before+seconds*.37f):Mathf.Max(0,before-seconds*.045f);
                if(wet[i]>0)drying=true;if(wet[i]!=before)weatherDirty=true;
            }
        }
    }
    bool drying;
    NativeArray<RaycastCommand> skyCommands;
    NativeArray<RaycastHit> skyHits;
    int[] skyIndices;
    void ReleaseSky(){
        if(skyCommands.IsCreated)skyCommands.Dispose();
        if(skyHits.IsCreated)skyHits.Dispose();
    }
    void RefreshSky(bool force=false){
        SkyUpdates++;
        var start=System.Diagnostics.Stopwatch.GetTimestamp();
        const int tile=8;
        float sky=BuildingCover!=null?BuildingCover.SkyHeight-transform.position.y:3f;
        var offset=transform.position;
        int mask=BuildingCover?.Mask??(1<<8);
        BuildingCover?.BeginScan(force);
        if(skyIndices==null || skyIndices.Length!=Count){
            ReleaseSky();
            skyIndices=new int[Count];
            skyCommands=new NativeArray<RaycastCommand>(Count,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            skyHits=new NativeArray<RaycastHit>(Count,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
        }
        int queued=0;
        var scene=Physics.defaultPhysicsScene;
        var query=new QueryParameters(mask,false,QueryTriggerInteraction.Ignore,Physics.queriesHitBackfaces);
        // Keep the original tile traversal for receiver registration. A newly discovered
        // replacement can dirty later cells; those use the synchronous fallback below.
        for(int z0=0;z0<weatherRows;z0+=tile)for(int x0=0;x0<weatherCols;x0+=tile){
            float half=WeatherCell*tile*.5f;
            var centre=new Vector3(MidX(x0)-WeatherCell*.5f+half,sky*.5f,MidZ(z0)-WeatherCell*.5f+half);
            bool checkedTile=false,hasBrick=false;
            for(int z=z0;z<Mathf.Min(z0+tile,weatherRows);z++)for(int x=x0;x<Mathf.Min(x0+tile,weatherCols);x++){
                int index=z*weatherCols+x;
                var origin=new Vector3(MidX(x),sky,MidZ(z));
                skyIndices[index]=-2;
                if(BuildingCover!=null && !BuildingCover.SkyDirty(origin+offset))continue;
                if(!checkedTile){
                    hasBrick=Physics.CheckBox(centre+offset,new Vector3(half,sky*.5f,half),Quaternion.identity,mask,QueryTriggerInteraction.Ignore);
                    checkedTile=true;
                }
                if(!hasBrick){skyIndices[index]=-1;continue;}
                skyIndices[index]=queued;
                skyCommands[queued++]=new RaycastCommand(scene,origin+offset,Vector3.down,query,sky-BaseAt(origin)-.0005f);
            }
        }
        if(queued>0)RaycastCommand.ScheduleBatch(skyCommands.GetSubArray(0,queued),skyHits.GetSubArray(0,queued),64,1,default).Complete();
        for(int z0=0;z0<weatherRows;z0+=tile)for(int x0=0;x0<weatherCols;x0+=tile)
            for(int z=z0;z<Mathf.Min(z0+tile,weatherRows);z++)for(int x=x0;x<Mathf.Min(x0+tile,weatherCols);x++){
                var origin=new Vector3(MidX(x),sky,MidZ(z));
                if(BuildingCover!=null && !BuildingCover.NeedsSky(origin+offset))continue;
                int index=z*weatherCols+x, slot=skyIndices[index];
                RaycastHit hit=slot>=0?skyHits[slot]:default;
                bool covered=slot>=0 && hit.collider;
                if(slot==-2)covered=Physics.Raycast(origin+offset,Vector3.down,out hit,sky-BaseAt(origin)-.0005f,mask,QueryTriggerInteraction.Ignore);
                overhead[index]=covered;
                if(covered && BuildingCover!=null && BuildingCover.Enabled && hit.normal.y>=.64f)BuildingCover.See(hit.collider);
            }
        if(BuildingCover!=null)BuildingCover.groundMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
        BuildingCover?.EndScan();
        if(BuildingCover!=null)BuildingCover.ScanMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
    }
    void Transport(int k,float dt){
        Array.Clear(transfer,0,Count);
        var mass=layer[k];double transported=0;
        for(int z=2;z<weatherRows-2;z++)for(int x=1;x<weatherCols-1;x++){
            int i=z*weatherCols+x;
            if(blocked[i])continue;
            int toZ=z+Wind;
            if(toZ<1 || toZ>=weatherRows-1)continue;
            int dest=toZ*weatherCols+x;
            // Loose grains can clear the narrow wall edge and settle in its wake.
            for(int hop=0;hop<5 && blocked[dest] && toZ>1 && toZ<weatherRows-2;hop++){
                toZ+=Wind;dest=toZ*weatherCols+x;
            }
            if(blocked[dest])continue;
            // Capacity and pickup use the old grid; account for pending arrivals before depositing.
            float compact=marks[k][PixelZ(MidZ(z))*columns+PixelX(MidX(x))]/255f;
            float border=Mathf.Clamp01((Mathf.Min(z,weatherRows-1-z)-2)/16f);
            float local=(1-.90f*shelter[i])*(1-.35f*compact)*Mathf.SmoothStep(0,1,border);
            if(k==1)local*=.46f*(1-.95f*wet[i]);
            float available=Mathf.Min(mass[i],mass[i]*local*dt*.78f);
            float room=CeilingMm-mass[dest]-Mathf.Max(0,transfer[dest]);
            float move=Mathf.Min(available,Mathf.Max(0,room));
            transfer[i]-=move;transfer[dest]+=move;transported+=move;
            int lee=deposition[i];
            if(lee<0)continue;
            float mobility=(1-.75f*compact)*(k==0?1:.46f*(1-.95f*wet[i]));
            float picked=Mathf.Min(mass[i]-available,mass[i]*mobility*entrainment[i]*dt*.62f);
            float capacity=CeilingMm-mass[lee]-Mathf.Max(0,transfer[lee]);
            float deposited=Mathf.Min(picked,Mathf.Max(0,capacity));
            transfer[i]-=deposited;transfer[lee]+=deposited;transported+=deposited;
        }
        for(int i=0;i<Count;i++)mass[i]+=transfer[i];
        if(k==0 && WindSculptedSnow)transported+=MoveDriftCrests(mass,dt);
        // Conservative lateral spreading rounds the wake and prevents grid-aligned ridges.
        Array.Clear(transfer,0,Count);
        for(int z=1;z<weatherRows-1;z++)for(int x=1;x<weatherCols-1;x++){
            int i=z*weatherCols+x;if(blocked[i])continue;
            if(!blocked[i+1])Spread(mass,i,i+1,dt);
            if(!blocked[i+weatherCols])Spread(mass,i,i+weatherCols,dt);
        }
        for(int i=0;i<Count;i++)mass[i]+=transfer[i];
        transported*=WeatherCell*WeatherCell;
        if(k==0)SnowTransportLitres+=transported;else SandTransportLitres+=transported;
        weatherDirty|=transported>0;
    }
    double MoveDriftCrests(float[] mass,float dt){
        Array.Clear(transfer,0,Count);
        double moved=0;
        for(int z=4;z<weatherRows-4;z++)for(int x=1;x<weatherCols-1;x++){
            int i=z*weatherCols+x;
            float excess=mass[i]-BaseMm;
            if(excess<=0 || blocked[i])continue;
            float exposure=Mathf.Clamp01((.78f-shelter[i])/.70f);
            if(exposure<=0)continue;
            int target=i;
            for(int step=0;step<3;step++){
                int next=target+Wind*weatherCols;
                if(barrier[next])break;
                target=next;
            }
            if(target==i)continue;
            float pressed=marks[0][PixelZ(MidZ(z))*columns+PixelX(MidX(x))]/255f;
            float pickup=excess*Mathf.Min(1,dt*2.8f)*exposure*exposure*(1-pressed)*nearBedAir[i];
            float movedMm=Mathf.Min(pickup,Mathf.Max(0,CeilingMm-mass[target]-Mathf.Max(0,transfer[target])));
            transfer[i]-=movedMm;transfer[target]+=movedMm;moved+=movedMm;
        }
        for(int i=0;i<Count;i++)mass[i]+=transfer[i];
        return moved;
    }
    void Spread(float[] mass,int a,int b,float dt){
        float q=(mass[a]-mass[b])*Mathf.Min(.13f,dt*.95f);transfer[a]-=q;transfer[b]+=q;
    }
    internal static float Shore(Vector3 p)=>p.z+.095f*Mathf.Sin(p.x*2.15f)+.042f*Mathf.Sin(p.x*5.1f)+p.y*1.1f;
    internal void SetWaterline(float at){
        Waterline=at;
        if(materials[1])materials[1].SetFloat("_Waterline",at);
        if(at<=DryLine)return;
        for(int z=0;z<rows;z++)for(int x=0;x<columns;x++){
            int i=z*columns+x;if(marks[1][i]==0)continue;
            var p=new Vector3((x+.5f)*Cell+area.xMin,0,(z+.5f)*Cell+area.yMin);p.y=BaseAt(p);
            if(Shore(p)>at)continue;
            SandVolume-=marks[1][i];marks[1][i]=0;SandCells--;
            touched[(z/16)*tileColumns+x/16]=true;dirty=true;
        }
        for(int z=0;z<weatherRows;z++)for(int x=0;x<weatherCols;x++){
            var p=new Vector3(MidX(x),0,MidZ(z));p.y=BaseAt(p);
            float cover=Mathf.Clamp01(.5f+(at-Shore(p))/WeatherCell);
            int i=z*weatherCols+x;
            if(cover>wet[i]){wet[i]=cover;drying=true;weatherDirty=true;}
        }
    }
    void FlushWeather(){
        if(!weatherDirty)return;
        bool changed=false;
        for(int i=0;i<Count;i++){
            var value=new Color32((byte)Mathf.RoundToInt(layer[0][i]*2),(byte)Mathf.RoundToInt(layer[1][i]*2),(byte)Mathf.RoundToInt(wet[i]*255),255);
            var old=pixels[i];
            if(value.r==old.r && value.g==old.g && value.b==old.b && value.a==old.a)continue;
            pixels[i]=value;WeatherCellsChanged++;changed=true;
        }
        if(changed){weatherMap.SetPixels32(pixels);weatherMap.Apply(false);WeatherUploads++;}
        weatherDirty=false;
    }
}
