using System;
using UnityEngine;

internal sealed class RegisteredTankBoarding
{
    public const int ContactLayer = 25;
    public const int ContactMask = 1 << ContactLayer;
    public const float JumpHeight = 1.26f;
    public const int DescentTicks = 5;
    const float EdgeClearance = .02f;

    [Serializable] public sealed class Part
    {
        public string name;
        public Vector3[] vertices;
        public int[] triangles;
    }

    [Serializable] public sealed class Geometry
    {
        public string source;
        public float openDegrees, openCoverTop, mouthY, innerFloorY;
        public Vector3 opening, seat;
        public Vector2[] aperture;
        public Part shell;
        public Part[] rim, lid;
        public Vector3 CentreSeat => new(0, seat.y, 0);

        public void MountColliders(Transform turret, Transform hatch)
        {
            Mount(turret, shell, false);
            foreach(var part in rim)Mount(turret,part,true);
            foreach(var part in lid)Mount(hatch,part,true);
        }
    }

    public static Geometry Load(Vector3 seat)
    {
        var source=Resources.Load<TextAsset>("RangeTankContact");
        if(!source)throw new InvalidOperationException("Missing locked T-34 boarding geometry");
        var geometry=JsonUtility.FromJson<Geometry>(source.text);
        if(geometry==null || geometry.openDegrees<110 || geometry.openDegrees>125 ||
            geometry.openCoverTop<=geometry.opening.y || geometry.mouthY<=geometry.innerFloorY ||
            geometry.innerFloorY<=geometry.seat.y ||
            Vector3.Distance(geometry.seat,seat)>.001f || geometry.aperture?.Length!=8 ||
            geometry.shell==null || geometry.rim?.Length!=8 || geometry.lid?.Length<1 || geometry.lid==null)
            throw new InvalidOperationException("T-34 boarding data does not match the installed asset");
        return geometry;
    }

    public static bool TryCross(Geometry geometry,float cover,Vector3 from,Vector3 to,out Vector3 crossing)
    {
        crossing=default;
        if(cover<.99f || from.y<geometry.mouthY || to.y>=geometry.mouthY || from.y<=to.y)return false;
        crossing=Vector3.Lerp(from,to,(from.y-geometry.mouthY)/(from.y-to.y));
        var point=new Vector2(crossing.x,crossing.z);
        var polygon=geometry.aperture;
        // Winding can differ by model axis conversion. Orient each edge toward the centre.
        for(int i=0;i<polygon.Length;i++)
        {
            var a=polygon[i];
            var edge=polygon[(i+1)%polygon.Length]-a;
            var inward=new Vector2(-edge.y,edge.x).normalized;
            if(Vector2.Dot(-a,inward)<0)inward=-inward;
            if(Vector2.Dot(point-a,inward)<EdgeClearance)return false;
        }
        return true;
    }

    public static Vector3 Descend(Vector3 from,Vector3 seat,int tick)
        =>Vector3.Lerp(from,seat,Mathf.SmoothStep(0,1,tick/(float)DescentTicks));

    static void Mount(Transform parent,Part part,bool convex)
    {
        if(part?.vertices==null || part.vertices.Length<3 || part.triangles==null || part.triangles.Length<3)
            throw new InvalidOperationException("Incomplete T-34 collision mesh");
        var node=new GameObject(part.name){layer=ContactLayer};
        node.transform.SetParent(parent,false);
        var mesh=new Mesh{name=part.name,vertices=part.vertices,triangles=part.triangles};
        mesh.RecalculateBounds();
        var collider=node.AddComponent<MeshCollider>();
        collider.convex=convex;
        collider.sharedMesh=mesh;
    }
}
