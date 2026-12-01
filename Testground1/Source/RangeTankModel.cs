using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

sealed class RangeTankModel
{
    internal readonly Transform Root, Turret, Barrel, Muzzle, Hatch;
    internal readonly Vector3 FootprintCentre, FootprintHalf, Seat, HatchAxis;
    internal readonly float HatchHeight, HatchAngle;
    internal readonly string Version, Digest;
    internal readonly int Renderers;
    readonly Band[] bands;
    internal MeshRenderer[] TrackShoes(int side)=>bands[side].Shoes;
    internal MeshRenderer[] TrackWheels(int side)=>bands[side].Wheels;
    internal void SetTrackDetached(int side,bool detached)=>bands[side].SetDetached(detached);
    internal void ShapeTrack(int side,Func<float,float> height)=>bands[side].Shape(height);
    internal void RestoreTrack(int side)=>bands[side].Roll(0,0);
    internal void ResetTrackRoll(){foreach(var band in bands)band.ResetRoll();}

    internal RangeTankModel(TextAsset source)
    {
        using var input=new BinaryReader(new MemoryStream(source.bytes,false));
        if(input.ReadString()!="AI-RTS-tank-1")throw new InvalidDataException("Unsupported T-34 runtime export");
        Version=input.ReadString(); Digest=input.ReadString();
        FootprintCentre=Read3(input); FootprintHalf=Read3(input);
        Root=Node("Registered T-34",null,Vector3.zero);
        Turret=Node("Turret",Root,Read3(input));
        Barrel=Node("Barrel",Turret,Read3(input));
        Muzzle=Node("Muzzle",Barrel,Read3(input));
        Hatch=Node("Hatch",Turret,Read3(input));
        HatchAxis=Read3(input); HatchAngle=input.ReadSingle(); Seat=Read3(input); HatchHeight=input.ReadSingle();
        var textures=new Texture2D[input.ReadInt32()];
        for(int i=0;i<textures.Length;i++)
        {
            bool linear=input.ReadBoolean();
            var wrap=(TextureWrapMode)input.ReadInt32(); var filter=(FilterMode)input.ReadInt32();
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,false,linear){wrapMode=wrap,filterMode=filter};
            if(!tex.LoadImage(input.ReadBytes(input.ReadInt32()),true))throw new InvalidDataException("T-34 artwork texture could not load");
            textures[i]=tex;
        }
        var materials=new Material[input.ReadInt32()];
        for(int i=0;i<materials.Length;i++) materials[i]=ReadMaterial(input,textures);
        var meshes=new Mesh[input.ReadInt32()];
        for(int i=0;i<meshes.Length;i++) meshes[i]=ReadMesh(input);
        var groups=new[]{Root,Turret,Barrel,Hatch};
        var nodes=new Transform[input.ReadInt32()];
        Renderers=nodes.Length;
        for(int i=0;i<nodes.Length;i++)
        {
            var name=input.ReadString(); var group=groups[input.ReadInt32()];
            var node=nodes[i]=Node(name,group,Read3(input));
            var q=Read4(input); node.localRotation=new Quaternion(q.x,q.y,q.z,q.w);
            node.localScale=Read3(input);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=meshes[input.ReadInt32()];
            var paint=new Material[input.ReadInt32()];
            for(int j=0;j<paint.Length;j++)paint[j]=materials[input.ReadInt32()];
            node.gameObject.AddComponent<MeshRenderer>().sharedMaterials=paint;
        }
        bands=new Band[input.ReadInt32()];
        for(int i=0;i<bands.Length;i++)bands[i]=new Band(input,nodes);
        if(input.BaseStream.Position!=input.BaseStream.Length || bands.Length!=2 || Renderers!=203)
            throw new InvalidDataException("T-34 runtime assembly does not match the verified take");
    }

    internal void Pose(Vector3 position,float hull,float turret,float lidDegrees)
    {
        Root.SetPositionAndRotation(position,Quaternion.Euler(0,hull,0));
        Turret.localRotation=Quaternion.Euler(0,turret-hull,0);
        Hatch.localRotation=Quaternion.AngleAxis(lidDegrees,HatchAxis);
    }

    internal void Roll(float metres,float degrees)
    {
        foreach(var band in bands)band.Roll(metres,degrees);
    }

    internal static Transform Node(string name,Transform parent,Vector3 position)
    {
        var node=new GameObject(name).transform;
        node.SetParent(parent,false); node.localPosition=position;
        return node;
    }

    static Vector3 Read3(BinaryReader input)=>new(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
    static Vector4 Read4(BinaryReader input)=>new(input.ReadSingle(),input.ReadSingle(),input.ReadSingle(),input.ReadSingle());

    static Material ReadMaterial(BinaryReader input,Texture2D[] textures)
    {
        var name=input.ReadString(); var original=input.ReadString();
        var shader=original=="AI RTS/Trial/Paper Vehicle"?Resources.Load<Shader>("TankPaperWeb"):Shader.Find(original);
        if(!shader || shader.name=="Hidden/InternalErrorShader")shader=Resources.Load<Shader>("CombatConcrete");
        var material=new Material(shader){name=name};
        int count=input.ReadInt32();
        for(int i=0;i<count;i++)
        {
            var key=input.ReadString();
            switch(input.ReadByte())
            {
                case 0: var scalar=input.ReadSingle(); if(material.HasProperty(key))material.SetFloat(key,scalar); break;
                case 1:
                    var color=Read4(input);
                    if(material.HasProperty(key))material.SetColor(key,color);
                    else if(key=="_BaseColor" && material.HasProperty("_Color"))material.SetColor("_Color",color);
                    break;
                case 2: int texture=input.ReadInt32(); if(texture>=0 && material.HasProperty(key))material.SetTexture(key,textures[texture]); break;
                case 3: var vector=Read4(input); if(material.HasProperty(key))material.SetVector(key,vector); break;
                default: throw new InvalidDataException("Invalid T-34 material property");
            }
        }
        return material;
    }

    static Mesh ReadMesh(BinaryReader input)
    {
        var mesh=new Mesh{name=input.ReadString()};
        var points=new Vector3[input.ReadInt32()];
        for(int i=0;i<points.Length;i++)points[i]=Read3(input);
        if(points.Length>65535)mesh.indexFormat=IndexFormat.UInt32;
        mesh.vertices=points;
        var normals=new Vector3[input.ReadInt32()];
        for(int i=0;i<normals.Length;i++)normals[i]=Read3(input);
        if(normals.Length>0)mesh.normals=normals;
        var colors=new Color32[input.ReadInt32()];
        for(int i=0;i<colors.Length;i++)colors[i]=new Color32(input.ReadByte(),input.ReadByte(),input.ReadByte(),input.ReadByte());
        if(colors.Length>0)mesh.colors32=colors;
        for(int channel=0;channel<5;channel++)
        {
            int size=input.ReadInt32(); var uv=new List<Vector4>(size);
            for(int i=0;i<size;i++)uv.Add(Read4(input));
            if(size>0)mesh.SetUVs(channel,uv);
        }
        mesh.subMeshCount=input.ReadInt32();
        for(int i=0;i<mesh.subMeshCount;i++)
        {
            var indices=new int[input.ReadInt32()];
            for(int j=0;j<indices.Length;j++)indices[j]=input.ReadInt32();
            mesh.SetTriangles(indices,i,false);
        }
        if(normals.Length==0)mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    sealed class Band
    {
        readonly Vector2[] path;
        readonly float[] distance;
        readonly Gear[] shoes,wheels;
        internal MeshRenderer[] Shoes {get;private set;}
        internal MeshRenderer[] Wheels {get;private set;}
        bool detached;
        Vector2[] shapedPath;
        float[] shapedDistance;
        float lowestPathY, pathOriginZ;
        internal void SetDetached(bool value)
        {
            detached=value;
            foreach(var shoe in Shoes)shoe.enabled=!value;
        }
        readonly float scale,lateral;
        float travel;
        struct Gear { public Transform Node; public Vector3 RestPosition; public Quaternion Rest; public float Value; }

        internal Band(BinaryReader input,Transform[] nodes)
        {
            scale=input.ReadSingle(); lateral=input.ReadSingle();
            path=new Vector2[input.ReadInt32()]; distance=new float[path.Length];
            for(int i=0;i<path.Length;i++)
            {
                path[i]=new Vector2(input.ReadSingle(),input.ReadSingle());
                if(i>0)distance[i]=distance[i-1]+Vector2.Distance(path[i-1],path[i]);
            }
            Gear[] ReadGear()
            {
                var result=new Gear[input.ReadInt32()];
                for(int i=0;i<result.Length;i++)
                {
                    var node=nodes[input.ReadInt32()];
                    result[i]=new Gear{Node=node,RestPosition=node.localPosition,Rest=node.localRotation,Value=input.ReadSingle()};
                }
                return result;
            }
            shoes=ReadGear(); wheels=ReadGear();
            Shoes=Array.ConvertAll(shoes,gear=>gear.Node.GetComponent<MeshRenderer>());
            Wheels=Array.ConvertAll(wheels,gear=>gear.Node.GetComponent<MeshRenderer>());
            lowestPathY=float.PositiveInfinity;
            foreach(var point in path)lowestPathY=Mathf.Min(lowestPathY,point.y);
            pathOriginZ=shoes[0].RestPosition.z-At(shoes[0].Value).x*scale;
            if(shoes.Length!=67 || wheels.Length!=14)throw new InvalidDataException("Incomplete T-34 track");
        }

        internal void Shape(Func<float,float> height)
        {
            if(detached)return;
            shapedPath ??= new Vector2[path.Length];
            shapedDistance ??= new float[path.Length];
            for(int i=0;i<path.Length;i++)
            {
                var point=path[i];
                float weight=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.018f,.16f,(point.y-lowestPathY)*scale));
                shapedPath[i]=point+Vector2.up*(weight*height(pathOriginZ+point.x*scale)/scale);
                if(i>0)shapedDistance[i]=shapedDistance[i-1]+Vector2.Distance(shapedPath[i-1],shapedPath[i]);
            }
            float ratio=shapedDistance[shapedDistance.Length-1]/distance[distance.Length-1];
            foreach(var gear in detached?Array.Empty<Gear>():shoes)
            {
                float station=(gear.Value-travel)*ratio;
                var delta=(Sample(station,shapedPath,shapedDistance)-At(gear.Value))*scale;
                gear.Node.localPosition=gear.RestPosition+new Vector3(0,delta.y,delta.x);
                var tangent=Sample(station+.012f,shapedPath,shapedDistance)-Sample(station-.012f,shapedPath,shapedDistance);
                float angle=Mathf.Atan2(tangent.y,tangent.x)*Mathf.Rad2Deg;
                gear.Node.localRotation=Quaternion.AngleAxis(angle-Angle(gear.Value),Vector3.left)*gear.Rest;
            }
            foreach(var gear in wheels)
            {
                if(gear.RestPosition.y>=.20f)continue;
                gear.Node.localPosition=gear.RestPosition+Vector3.up*height(gear.RestPosition.z);
            }
        }

        internal void ResetRoll(){travel=0;Roll(0,0);}

        Vector2 At(float station)=>Sample(station,path,distance);
        static Vector2 Sample(float station,Vector2[] path,float[] distance)
        {
            var point=Mathf.Repeat(station,distance[distance.Length-1]);
            int index=Array.BinarySearch(distance,point);
            index=Mathf.Min(index<0?~index-1:index,path.Length-2);
            return Vector2.Lerp(path[index],path[index+1],Mathf.InverseLerp(distance[index],distance[index+1],point));
        }

        float Angle(float station)
        {
            var delta=At(station+.012f)-At(station-.012f);
            return Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg;
        }

        internal void Roll(float metres,float degrees)
        {
            travel+=(metres/scale-lateral*degrees*Mathf.Deg2Rad)*(detached?.4f:1);
            foreach(var gear in detached?Array.Empty<Gear>():shoes)
            {
                float target=gear.Value-travel;
                var delta=(At(target)-At(gear.Value))*scale;
                gear.Node.localPosition=gear.RestPosition+new Vector3(0,delta.y,delta.x);
                gear.Node.localRotation=Quaternion.AngleAxis(Angle(target)-Angle(gear.Value),Vector3.left)*gear.Rest;
            }
            foreach(var gear in wheels)
            {
                gear.Node.localPosition=gear.RestPosition;
                gear.Node.localRotation=Quaternion.AngleAxis(-travel/gear.Value*Mathf.Rad2Deg,Vector3.left)*gear.Rest;
            }
        }
    }
}

