using System;
using System.Collections;
using System.Collections.Generic;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    [DisallowMultipleComponent]
    public sealed class ConcreteWallRuntime : MonoBehaviour
    {
        internal readonly Dictionary<Collider, Specimen.Piece> Targets = new();
        internal Material Concrete, Fracture, BareSteel;
        internal Specimen Wall { get; private set; }
        internal int CollisionLayer { get; private set; }
        Texture2D aggregate;
        public Transform RenderRoot => Wall?.Root;

        // A wall is mounted once, at its bottom centre and at its original metre scale.
        public void Initialize(Vector3 worldPosition, Quaternion worldRotation, int collisionLayer, Shader shader)
            => Mount(worldPosition, worldRotation, collisionLayer, shader, Specimen.Fill.Reinforced);

        internal void Mount(Vector3 worldPosition, Quaternion worldRotation, int collisionLayer, Shader shader,
            Specimen.Fill fill,CampusKit masonryKit=null,Specimen.MasonryForm masonryForm=Specimen.MasonryForm.HardWall,
            bool fence=false,Specimen.Course? course=null,Vector3? concreteDimensions=null,float concreteStrength=1, float[] stripCentres=null, bool bondSections=true,bool runningBond=false,Specimen.SteelLayout steelLayout=null,float? concreteCellPitch=null)
        {
            if (Wall != null) throw new InvalidOperationException("This wall is already mounted.");
            if (collisionLayer < 0 || collisionLayer > 31 || collisionLayer == 2)
                throw new ArgumentOutOfRangeException(nameof(collisionLayer), "Layer 2 is reserved for small chips and player/shot exclusion.");
            if (!shader) throw new ArgumentNullException(nameof(shader));
            if ((transform.lossyScale - Vector3.one).sqrMagnitude > .000001f)
                throw new InvalidOperationException("The approved wall requires unit scale.");

            transform.SetPositionAndRotation(worldPosition, worldRotation);
            CollisionLayer = collisionLayer;
            aggregate = Aggregate();
            Concrete = Paint(shader, "948C80");
            Fracture = Paint(shader, "736052");
            Concrete.mainTexture = Fracture.mainTexture = aggregate;
            BareSteel = Paint(shader, fence?"307775":"465966");
            BareSteel.SetFloat("_Smoothness", .38f);
            Wall = new Specimen(this, transform, fill,masonryKit,masonryForm,fence,course,concreteDimensions,concreteStrength,stripCentres,bondSections,runningBond,steelLayout,concreteCellPitch);
            if(Wall.IsConcrete)ConcreteCompression.Mount(this);
            if(Wall.IsSoftMasonry){
                softWalls.Add(this);
                try{
                    if(!runningBond&&(stripCentres==null||stripCentres.Length==1))
                        SoftMasonryMaterial.CheckSingleModule(this);
                    else Wall.ValidateSoftMaterial();
                }catch{
                    softWalls.Remove(this);
                    gameObject.SetActive(false);
                    throw;
                }
            }
            Physics.SyncTransforms();
        }

        static readonly HashSet<ConcreteWallRuntime> softWalls=new();
        internal bool ReceivesMaterialSteps=>softWalls.Contains(this);
        internal static void AdvanceMaterials(float seconds){
            foreach(var runtime in softWalls)
                if(runtime.isActiveAndEnabled)runtime.Wall.AdvanceBrickWeight(seconds);
        }
        void FixedUpdate(){
            if(Physics.simulationMode==SimulationMode.FixedUpdate)Wall?.AdvanceBrickWeight(Time.fixedDeltaTime);
        }
        void Update(){
            if(Physics.simulationMode==SimulationMode.Update)Wall?.AdvanceBrickWeight(Time.deltaTime);
        }

        public bool TryImpact(RaycastHit hit, Vector3 worldDirection, int power) =>
            TryImpact(hit.collider, hit.point, worldDirection, power);

        public bool TryImpact(Collider collider, Vector3 worldPoint, Vector3 worldDirection, int power)
            => ApplyImpact(collider, worldPoint, worldDirection, power, true);

        internal bool ApplyImpact(Collider collider, Vector3 worldPoint, Vector3 worldDirection, int power,
            bool surfaceContact,float impulseScale=1)
        {
            if (!isActiveAndEnabled || !collider || !collider.enabled || !collider.gameObject.activeInHierarchy ||
                power <= 0 || worldDirection.sqrMagnitude < 1e-10f || !Targets.TryGetValue(collider, out var piece)) return false;
            Wall.Strike(piece, worldPoint, worldDirection.normalized, power, shotImpulse:surfaceContact,
                surfaceContact:surfaceContact,impulseScale:impulseScale);
            Physics.SyncTransforms();
            return true;
        }

        public bool TryImpactStrand(Vector3 origin, Vector3 direction, float radius, float maxDistance, int power, out int barId)
        {
            barId = -1;
            if (!isActiveAndEnabled || Wall == null || power <= 0 ||
                !Wall.TryPickStrand(origin, direction, radius, maxDistance, out var hit)) return false;
            Wall.StrikeStrand(hit, direction, power);
            barId = hit.BarId;
            Physics.SyncTransforms();
            return true;
        }

        internal static Material Paint(Shader shader, string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var color);
            var material = new Material(shader) { color = color };
            material.SetFloat("_Smoothness", .15f);
            return material;
        }

        static Texture2D Aggregate()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { anisoLevel = 4 };
            var pixels = new Color32[size * size];
            var random = new System.Random(1847);
            for (int i = 0; i < pixels.Length; i++)
            {
                double pore = random.NextDouble();
                int grain = random.Next(-8, 9);
                byte value = (byte)(pore < .016 ? random.Next(131, 180) : 228 + grain);
                pixels[i] = new Color32(value, value, value, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        internal void Chip(Vector3 point, Vector3 direction, int power, int seed)
        {
            for (int i = 0; i < 3; i++)
            {
                float angle = seed * 2.17f + i * 2.09f;
                var chip = GameObject.CreatePrimitive(PrimitiveType.Cube);
                chip.transform.SetParent(transform, false);
                chip.transform.position = point - direction * .025f;
                chip.transform.localScale = Vector3.one * (.018f + i * .008f);
                chip.GetComponent<Renderer>().sharedMaterial = Fracture;
                var collider = chip.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
                var body = chip.AddComponent<Rigidbody>();
                body.linearVelocity = -direction * .38f + new Vector3(Mathf.Cos(angle), 1.05f, Mathf.Sin(angle)) * (.5f + power * .12f);
                body.angularVelocity = new Vector3(i, 1, -i) * 3;
                Destroy(chip, .40f);
            }
        }

        internal Action<Collider> ScheduleChipContact;
        internal void ClearChip(Collider collider){
            if(ScheduleChipContact!=null)ScheduleChipContact(collider);
            else if(LayerChipClock.FactoryClock!=null)LayerChipClock.FactoryClock.Schedule(collider);
            else StartCoroutine(EnableAfterExit(collider));
        }

        static IEnumerator EnableAfterExit(Collider collider)
        {
            collider.enabled = false;
            yield return new WaitForSeconds(.09f);
            if (collider) collider.enabled = true;
        }

        void OnDestroy()
        {
            softWalls.Remove(this);
            Wall?.Dispose();
            Destroy(Concrete);
            Destroy(Fracture);
            Destroy(BareSteel);
            Destroy(aggregate);
        }
    }
}
