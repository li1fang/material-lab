using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

// The presentation adapters differ only by the camera's world-to-view transform.
internal sealed class RegisteredTankShot
{
    [Serializable] sealed class Round { public string asset; public float suggested_display_length_h; public Paint[] materials; public Part[] parts; public Collar[] collars; public CollarKey[] collar_keys; }
    [Serializable] sealed class Paint { public string id; public float[] rgba; }
    [Serializable] sealed class Part { public string id; public float[] vertices; public int[] triangles,triangle_materials; public bool double_sided; }
    [Serializable] sealed class Collar { public string part; public float[] outward; }
    [Serializable] sealed class CollarKey { public float seconds,radial,forward,tilt_degrees,alpha; }
    [Serializable] sealed class Catalog { public Profile[] profiles; public string[] clouds_png_base64; }
    [Serializable] sealed class Profile { public string configuration,projectile; public int[] flame_edge; public Trail trail; }
    [Serializable] sealed class Trail { public float lifetime_seconds,spacing_in_lengths; public TrailKey[] keys; }
    [Serializable] sealed class TrailKey { public float age,width_in_lengths; public int[] rgba_srgb; }
    sealed class Puff { public SpriteRenderer Sprite; public Vector3 Point; public float Born; }

    internal const float Speed = 15, Drop = 4f;
    const float MaxFlight = 8f, DustDuration = 1.08f;
    readonly Round art;
    readonly Profile profile;
    readonly Transform core, collarRoot;
    readonly Transform[] collars;
    readonly SpriteRenderer[] smoke, dust;
    readonly SpriteRenderer flame;
    readonly Sprite[] cloudSprites;
    readonly Queue<Puff> free = new();
    readonly List<Puff> trail = new();
    readonly List<(Transform node,Vector3 point,Quaternion rotation)> residues = new();
    readonly float length;
    readonly int hitMask;
    readonly Func<Vector3,Vector3> toView;
    readonly Func<Quaternion> viewRotation, cameraRotation;
    readonly Action<RaycastHit,Vector3> impact;
    Vector3 origin, direction, barrelDirection, velocity, position, ground;
    float clock, fired = -100, distance, nextPuff;
    bool active, collarsLogged, dustLogged, refereeFlight;
    public int Shots { get; private set; }
    public Collider LastHit { get; private set; }
    public bool Ready => !active && clock-fired >= DustDuration;
    public const string Revision = "t34-shared-shot-r1";

    public RegisteredTankShot(Shader meshShader, int hitMask, Func<Vector3,Vector3> toView,
        Func<Quaternion> viewRotation, Func<Quaternion> cameraRotation, Action<RaycastHit,Vector3> impact)
    {
        this.hitMask=hitMask; this.toView=toView; this.viewRotation=viewRotation;
        this.cameraRotation=cameraRotation; this.impact=impact;
        art=JsonUtility.FromJson<Round>(Resources.Load<TextAsset>("RangeTankProjectile").text);
        var catalog=JsonUtility.FromJson<Catalog>(Resources.Load<TextAsset>("RangeTankFiring").text);
        profile=Array.Find(catalog.profiles,p=>p.configuration=="t34");
        if(art.asset!="ai-rts.effect.t34-paper-projectile" || art.parts.Length!=5 || art.collars.Length!=3 ||
           art.collar_keys.Length<2 || profile?.projectile!="t34-paper-projectile-unity-v1/projectile.json" ||
           profile.trail?.keys.Length<2 || catalog.clouds_png_base64?.Length!=4)
            throw new InvalidDataException("Incomplete registered T-34 shot");
        length=art.suggested_display_length_h*1.12f;
        var materials=Array.ConvertAll(art.materials,m=>new Material(meshShader){name=m.id,
            color=new Color(m.rgba[0],m.rgba[1],m.rgba[2],m.rgba[3])});
        core=new GameObject("Registered T-34 dart and fins").transform;
        collarRoot=new GameObject("Registered T-34 three sabot petals").transform;
        core.localScale=collarRoot.localScale=Vector3.one*length;
        collars=new Transform[art.collars.Length];
        foreach(var part in art.parts)
        {
            int slot=Array.FindIndex(art.collars,c=>c.part==part.id);
            var node=new GameObject(part.id);
            node.transform.SetParent(slot>=0?collarRoot:core,false);
            node.transform.localPosition=Vector3.back;
            var vertices=new Vector3[part.vertices.Length/3];
            for(int i=0;i<vertices.Length;i++)vertices[i]=new Vector3(part.vertices[3*i],part.vertices[3*i+1],part.vertices[3*i+2]);
            var mesh=new Mesh{vertices=vertices,subMeshCount=materials.Length};
            for(int zone=0;zone<materials.Length;zone++)
            {
                var triangles=new List<int>();
                for(int i=0;i<part.triangle_materials.Length;i++)
                {
                    if(part.triangle_materials[i]!=zone)continue;
                    int a=part.triangles[i*3],b=part.triangles[i*3+1],c=part.triangles[i*3+2];
                    triangles.Add(a);triangles.Add(b);triangles.Add(c);
                    if(part.double_sided){triangles.Add(a);triangles.Add(c);triangles.Add(b);}
                }
                mesh.SetTriangles(triangles,zone);
            }
            mesh.RecalculateNormals();
            node.AddComponent<MeshFilter>().sharedMesh=mesh;
            node.AddComponent<MeshRenderer>().sharedMaterials=materials;
            if(slot>=0)collars[slot]=node.transform;
        }
        cloudSprites=Array.ConvertAll(catalog.clouds_png_base64, BaseCloud);
        smoke=Clouds("T-34 dark muzzle smoke",12);
        dust=Clouds("T-34 single ground dust ring",32);
        flame=Card("T-34 muzzle flame",Flame(profile.flame_edge));
        Reset();
        Debug.Log($"T34_SHARED_FX {Revision} profile={profile.configuration} collars={collars.Length} muzzleSmoke={smoke.Length} dust={dust.Length}");
    }

    static Sprite BaseCloud(string data)
    {
        var src=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
        if(!src.LoadImage(Convert.FromBase64String(data)))throw new InvalidDataException("Registered smoke texture failed");
        var texture=new Texture2D(src.width,src.height,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp};
        var pixels=src.GetPixels32();
        for(int i=0;i<pixels.Length;i++)
        {
            float u=i%src.width,v=i/src.width;
            byte tone=(byte)Mathf.RoundToInt(203+38*Mathf.PerlinNoise(.047f*u+10,.039f*v+6)+14*Mathf.PerlinNoise(.71f*u+3,.58f*v+17));
            pixels[i]=new Color32(tone,tone,tone,pixels[i].a);
        }
        texture.SetPixels32(pixels); texture.Apply(true,true);
        UnityEngine.Object.Destroy(src);
        return Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,texture.width);
    }

    static Sprite Flame(int[] tint)
    {
        const int n=96;
        var texture=new Texture2D(n,n,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp};
        var colors=new Color32[n*n];
        var edge=new Color32((byte)tint[0],(byte)tint[1],(byte)tint[2],255);
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            var u=(x+.5f)/n;
            float taper=.14f+.32f*Mathf.Sin(u*Mathf.PI);
            float field=1-Mathf.Abs((y+.5f)/n-.5f)/taper;
            field+=(Mathf.PerlinNoise(u*7,y*.21f)-.5f)*.5f;
            var rgb=Color.Lerp(edge,new Color32(255,244,205,255),Mathf.SmoothStep(0,1,field));
            rgb.a=Mathf.SmoothStep(0,1,field)*Mathf.SmoothStep(0,1,Mathf.Min(u,1-u)*11);
            colors[y*n+x]=rgb;
        }
        texture.SetPixels32(colors);texture.Apply(true,true);
        return Sprite.Create(texture,new Rect(0,0,n,n),Vector2.one*.5f,n);
    }

    static SpriteRenderer Card(string name,Sprite sprite)
    {
        var card=new GameObject(name).AddComponent<SpriteRenderer>();
        card.sprite=sprite;card.shadowCastingMode=ShadowCastingMode.Off;card.enabled=false;
        return card;
    }

    SpriteRenderer[] Clouds(string name,int count)
    {
        var cards=new SpriteRenderer[count];
        for(int i=0;i<count;i++)cards[i]=Card(name, cloudSprites[i%cloudSprites.Length]);
        return cards;
    }

    public void Reset()
    {
        clock=0;fired=-100;Shots=0;LastHit=null;active=false;
        core.gameObject.SetActive(false);collarRoot.gameObject.SetActive(false);flame.enabled=false;
        foreach(var card in smoke)card.enabled=false;
        foreach(var card in dust)card.enabled=false;
        foreach(var p in trail){p.Sprite.enabled=false;free.Enqueue(p);}
        trail.Clear();
        foreach(var item in residues)UnityEngine.Object.Destroy(item.node.gameObject);
        residues.Clear();
    }

    public bool Fire(Vector3 pivot,Vector3 muzzle,Vector3 turret,Vector3 fallback)
    {
        if(!Ready)return false;
        var bore=muzzle-pivot;
        direction=bore.sqrMagnitude>.0001f?bore.normalized:fallback.normalized;
        if(Physics.SphereCast(pivot,.045f,direction,out _,bore.magnitude,hitMask,QueryTriggerInteraction.Ignore))
        {
            Debug.Log("T34_SHARED_BARREL_BLOCKED");
            return false;
        }
        refereeFlight=false;
        StartShot(muzzle,turret);
        return true;
    }

    public void ShowRefereeLaunch(Vector3 muzzle,Vector3 turret,Vector3 forward)
    {
        refereeFlight=true;
        direction=forward.normalized;
        StartShot(muzzle,turret);
    }

    public void ShowRefereeContact()
    {
        if(refereeFlight)active=false;
    }

    void StartShot(Vector3 muzzle,Vector3 turret)
    {
        origin=position=muzzle;barrelDirection=direction;velocity=direction*Speed;
        ground=new Vector3(turret.x,0,turret.z);
        if(Physics.Raycast(ground+Vector3.up*(turret.y+.08f),Vector3.down,out var support,Mathf.Max(.18f,turret.y+.25f),hitMask,QueryTriggerInteraction.Ignore))
            ground=support.point;
        ground+=Vector3.up*.026f;
        distance=0;nextPuff=length;fired=clock;active=true;Shots++;LastHit=null;
        collarsLogged=dustLogged=false;
        Debug.Log(FormattableString.Invariant($"T34_SHARED_LAUNCH shot={Shots} from={origin:F5}"));
    }

    public void Advance(float dt)
    {
        clock+=dt;
        if(!active)return;
        var delta=refereeFlight?direction*(.75f*25*dt):(velocity-Vector3.up*(.5f*Drop*dt))*dt;
        if(!refereeFlight)velocity-=Vector3.up*(Drop*dt);
        direction=delta.normalized;
        float span=delta.magnitude;
        RaycastHit contact=default;
        bool hit=!refereeFlight && Physics.Raycast(position,direction,out contact,span,hitMask,QueryTriggerInteraction.Ignore);
        float lengthHere=hit?contact.distance:span;
        for(;nextPuff<=distance+lengthHere;nextPuff+=length*profile.trail.spacing_in_lengths)
        {
            if(!free.TryDequeue(out var puff))
                puff=new Puff{Sprite=Card("T-34 officially tinted trail",cloudSprites[(trail.Count+Shots)%cloudSprites.Length])};
            puff.Born=clock;
            puff.Point=position+direction*(nextPuff-distance-length);
            trail.Add(puff);
        }
        if(hit)
        {
            active=false;LastHit=contact.collider;
            bool grounded=contact.normal.y>.7f;
            if(grounded)
            {
                var node=UnityEngine.Object.Instantiate(core);
                node.name="Grounded registered dart "+Shots;
                node.gameObject.SetActive(true);
                var flat=Vector3.ProjectOnPlane(direction,contact.normal).normalized;
                residues.Add((node,contact.point-contact.normal*.006f,
                    Quaternion.LookRotation((flat*.6f-contact.normal*.8f).normalized)));
            }
            Debug.Log(FormattableString.Invariant($"T34_SHARED_CONTACT shot={Shots} target={contact.collider.name} ground={(grounded?1:0)} x={contact.point.x:F5} y={contact.point.y:F5} z={contact.point.z:F5}"));
            impact(contact,direction);
        }
        else {position+=delta;distance+=span;active=clock-fired<MaxFlight;}
    }

    void Pose(Transform node,Vector3 point,Quaternion rotation)
        =>node.SetPositionAndRotation(toView(point),viewRotation()*rotation);

    public void Present()
    {
        float age=clock-fired;
        core.gameObject.SetActive(active);
        if(active)Pose(core,position,Quaternion.LookRotation(direction));
        var keys=art.collar_keys;
        bool separating=Shots>0&&age<keys[^1].seconds;
        collarRoot.gameObject.SetActive(separating);
        if(separating)
        {
            Pose(collarRoot,origin,Quaternion.LookRotation(barrelDirection));
            int next=1;while(keys[next].seconds<age)next++;
            var a=keys[next-1];var b=keys[next];
            float u=Mathf.InverseLerp(a.seconds,b.seconds,age);
            for(int i=0;i<collars.Length;i++)
            {
                var v=art.collars[i].outward;var radial=new Vector3(v[0],v[1],v[2]);
                collars[i].SetLocalPositionAndRotation(radial*Mathf.Lerp(a.radial,b.radial,u)+Vector3.forward*(Mathf.Lerp(a.forward,b.forward,u)-1),
                    Quaternion.AngleAxis(Mathf.Lerp(a.tilt_degrees,b.tilt_degrees,u),Vector3.Cross(Vector3.forward,radial)));
                collars[i].localScale=Vector3.one*Mathf.Lerp(a.alpha,b.alpha,u);
            }
            if(!collarsLogged && age>=.04f)
            {Debug.Log($"T34_SHARED_SABOT shot={Shots} petals={collars.Length}");collarsLogged=true;}
        }
        PresentBlast(age);
        var spec=profile.trail;
        for(int i=trail.Count-1;i>=0;i--)
        {
            var p=trail[i];float u=(clock-p.Born)/spec.lifetime_seconds;
            if(u>=1){p.Sprite.enabled=false;free.Enqueue(p);trail.RemoveAt(i);continue;}
            int next=1;while(next<spec.keys.Length-1&&spec.keys[next].age<u)next++;
            var a=spec.keys[next-1];var b=spec.keys[next];float mix=Mathf.InverseLerp(a.age,b.age,u);
            Color Tint(TrailKey k)=>new Color32((byte)k.rgba_srgb[0],(byte)k.rgba_srgb[1],(byte)k.rgba_srgb[2],(byte)k.rgba_srgb[3]);
            p.Sprite.enabled=true;p.Sprite.color=Color.Lerp(Tint(a),Tint(b),mix);
            p.Sprite.transform.SetPositionAndRotation(toView(p.Point+Vector3.up*.19f*u),cameraRotation());
            p.Sprite.transform.localScale=Vector3.one*(length*Mathf.Lerp(a.width_in_lengths,b.width_in_lengths,mix));
        }
        foreach(var item in residues)Pose(item.node,item.point,item.rotation);
    }

    void PresentBlast(float time)
    {
        var camera=cameraRotation();
        var flat=Vector3.ProjectOnPlane(barrelDirection,Vector3.up).normalized;
        var right=Vector3.Cross(Vector3.up,flat);
        flame.enabled=time>=0&&time<.16f;
        if(flame.enabled)
        {
            var projected=Quaternion.Inverse(camera)*viewRotation()*barrelDirection;
            float angle=Mathf.Atan2(projected.y,projected.x)*Mathf.Rad2Deg;
            float reach=length*Mathf.Lerp(3.65f,5.35f,time/.08f);
            flame.transform.SetPositionAndRotation(toView(origin+barrelDirection*(.46f*reach))-(camera*Vector3.forward)*.025f,
                camera*Quaternion.Euler(0,0,angle));
            flame.transform.localScale=new Vector3(reach,length*Mathf.Lerp(2.12f,2.8f,time/.16f),1);
            flame.color=new Color(1,1,1,1-Mathf.InverseLerp(.065f,.16f,time));
        }
        for(int i=0;i<smoke.Length;i++)
        {
            var card=smoke[i];float age=(time-.010f*(i%5))/.84f;
            card.enabled=age>=0&&age<1;if(!card.enabled)continue;
            float phase=i*2.39996f+age*(i%2==0?1.55f:-1.4f);
            var radial=right*Mathf.Cos(phase)+Vector3.up*Mathf.Sin(phase);
            float spread=length*(.28f+age*(1.74f+.19f*(i%4)));
            card.transform.SetPositionAndRotation(toView(origin+radial*spread+Vector3.up*(length*age*2.2f)
                +barrelDirection*(length*(-.32f+.24f*(i%5)+.83f*age))),camera*Quaternion.Euler(0,0,i*39+age*75));
            card.transform.localScale=Vector3.one*(length*(1.17f+.23f*(i%4)+2.85f*age));
            var soot=i%4<2?new Color32(34,44,58,255):new Color32(100,118,134,255);
            Color tint=Color.Lerp(soot,new Color32(151,164,174,255),age);
            tint.a=Mathf.SmoothStep(0,.86f,Mathf.InverseLerp(0,.16f,age))*Mathf.Pow(1-age,.84f);
            card.color=tint;
        }
        float dustAge=(time-.04f)/1.04f;
        for(int i=0;i<dust.Length;i++)
        {
            var card=dust[i];
            card.enabled=dustAge>=0&&dustAge<1;if(!card.enabled)continue;
            float phase=i*(2*Mathf.PI/dust.Length);
            var radial=flat*Mathf.Cos(phase)+right*Mathf.Sin(phase);
            float irregularity=Mathf.Sin(i*2.39996f);
            float radius=length*Mathf.Lerp(4.9f,20f,dustAge);
            float loft=length*(.15f+.73f*Mathf.Sin(dustAge*Mathf.PI));
            Pose(card.transform,ground+radial*(radius+length*irregularity*.55f)+Vector3.up*loft,Quaternion.LookRotation(Vector3.down,radial));
            float size=length*(3.6f+.45f*irregularity+1.45f*dustAge);
            card.transform.localScale=new Vector3(size,size*.59f,1);
            card.color=new Color(221/255f,226/255f,218/255f,.62f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.13f,dustAge))*Mathf.Pow(1-dustAge,.83f));
        }
        if(dustAge>=.15f && dustAge<1 && !dustLogged)
        { Debug.Log(FormattableString.Invariant($"T34_SHARED_DUST shot={Shots} ring=1 cards={dust.Length} center={ground:F5}"));dustLogged=true; }
    }
}
