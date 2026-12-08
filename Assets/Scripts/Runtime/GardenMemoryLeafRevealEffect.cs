using System;
using System.Linq;
using CapstoneDesign.Plants;
using UnityEngine;
using UnityEngine.Rendering;

namespace CapstoneDesign.Runtime
{
    // Presentation of one already committed record. The shared garden sequence
    // owns the camera, duration and continuation; this effect owns only light.
    public sealed class GardenMemoryLeafRevealEffect : GardenGrowthEffect
    {
        const int MaximumParticles = 48;
        readonly ParticleSystem.Particle[] motes = new ParticleSystem.Particle[MaximumParticles];
        string memoryId;
        ProceduralPlantView plant;
        NaturalMemoryLeafGlow ambient;
        bool ambientWasSuspended, finished = true;
        Vector3 leafCenter;
        float skyHeight, skySpread, moteSize;
        Mesh highlightMesh;
        Material highlightMaterial, particleMaterial;
        GameObject highlightNode, particleNode;
        MeshFilter highlightFilter;
        MeshRenderer highlightRenderer;
        ParticleSystem particles;
        ParticleSystemRenderer particleRenderer;

        public Vector3 WorldTarget { get; private set; }
        public string BoundLeafId { get; private set; }
        public float HighlightStrength { get; private set; }
        public override int ParticleCount => particles == null ? 0 : particles.particleCount;

        public void Configure(string memoryOrganId)
        {
            if (!finished) throw new InvalidOperationException("A memory reveal is already running.");
            if (string.IsNullOrWhiteSpace(memoryOrganId)) throw new ArgumentException("A memory identity is required.", nameof(memoryOrganId));
            memoryId = memoryOrganId;
        }

        public override void Begin(Transform subject)
        {
            if (!finished) Finish();
            if (subject == null || string.IsNullOrEmpty(memoryId))
                throw new InvalidOperationException("Configure a memory identity and a rendered plant before revealing its leaf.");
            plant = subject.GetComponent<ProceduralPlantView>();
            var organ = plant?.Geometry?.Organs.FirstOrDefault(value => value.Selectable
                && (value.MemoryIds.Contains(memoryId) || value.OrganId == memoryId));
            if (organ == null || organ.TriangleCount <= 0)
                throw new InvalidOperationException("The saved memory has no visible natural leaf on this plant.");
            var shader = Resources.Load<Shader>("GardenAtmosphere/NaturalMemoryLeafGlow");
            if (shader == null) throw new InvalidOperationException("The natural memory leaf glow shader is missing.");
            finished = false;
            try
            {
                BoundLeafId = organ.NaturalLeafId;
                leafCenter = Point(organ.Center);
                WorldTarget = subject.TransformPoint(leafCenter);
                var bounds = plant.GetComponent<MeshRenderer>().bounds;
                skyHeight = Mathf.Clamp(bounds.size.y * .65f + .55f, .72f, 1.45f);
                skySpread = Mathf.Clamp(Mathf.Max(bounds.size.x, bounds.size.z) * .55f + .18f, .28f, .70f);
                moteSize = Mathf.Clamp(bounds.size.magnitude * .028f, .014f, .032f);
                ambient = plant.MemoryGlow;
                if (ambient != null)
                {
                    ambientWasSuspended = ambient.IsSuspended;
                    ambient.SetSuspended(true);
                }

                highlightMaterial = new Material(shader)
                    { name = "Memory leaf reveal glow (owned)", hideFlags = HideFlags.DontSave };
                highlightMaterial.SetFloat("_Round", 0);
                highlightMaterial.SetColor("_Tint", new Color(.90f, 1f, .72f, .56f));
                highlightMaterial.SetFloat("_Opacity", 0);
                particleMaterial = new Material(shader)
                    { name = "Memory leaf reveal motes (owned)", hideFlags = HideFlags.DontSave };
                particleMaterial.SetFloat("_Round", 1);
                particleMaterial.SetColor("_Tint", Color.white);
                particleMaterial.SetFloat("_Opacity", 1);

                // Copy exactly the selected natural organ's existing faces. The
                // shader's depth bias reveals a soft overlay on those faces;
                // no extruded shell, new leaf or plant material replacement.
                int count = organ.TriangleCount * 3, start = organ.FirstTriangle * 3;
                var vertices = new Vector3[count]; var uv = new Vector2[count]; var indices = new int[count];
                for (int i = 0; i < count; i++)
                { vertices[i] = Point(plant.Geometry.Vertices[start + i]); indices[i] = i; }
                highlightMesh = new Mesh { name = "Memory leaf reveal highlight (owned)", hideFlags = HideFlags.DontSave };
                highlightMesh.vertices = vertices; highlightMesh.uv = uv; highlightMesh.triangles = indices; highlightMesh.RecalculateBounds();
                highlightNode = new GameObject("Memory leaf reveal highlight") { hideFlags = HideFlags.DontSave, layer = subject.gameObject.layer };
                highlightNode.transform.SetParent(subject, false);
                highlightFilter = highlightNode.AddComponent<MeshFilter>(); highlightFilter.sharedMesh = highlightMesh;
                highlightRenderer = highlightNode.AddComponent<MeshRenderer>(); highlightRenderer.sharedMaterial = highlightMaterial;
                ConfigureRenderer(highlightRenderer);
                CreateParticles(subject.gameObject.layer);
                Sample(0);
            }
            catch { Finish(); throw; }
        }

        void CreateParticles(int layer)
        {
            particleNode = new GameObject("Memory leaf reveal falling light") { hideFlags = HideFlags.DontSave, layer = layer };
            particleNode.SetActive(false); particleNode.transform.SetParent(transform, false);
            particles = particleNode.AddComponent<ParticleSystem>();
            var main = particles.main;
            main.playOnAwake = false; main.loop = false; main.maxParticles = MaximumParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.useUnscaledTime = true;
            main.startLifetime = 1; main.startSpeed = 0; main.startSize = moteSize;
            main.scalingMode = ParticleSystemScalingMode.Shape;
            var emission = particles.emission; emission.enabled = false;
            var shape = particles.shape; shape.enabled = false;
            particles.useAutoRandomSeed = false; particles.randomSeed = 2309;
            particleRenderer = particles.GetComponent<ParticleSystemRenderer>();
            particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            particleRenderer.sharedMaterial = particleMaterial; ConfigureRenderer(particleRenderer);
            particleNode.SetActive(true);
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Simulate(0, false, true, false); particles.Pause(false);
        }
        static void ConfigureRenderer(Renderer renderer)
        {
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        static Vector3 Point(PlantVector value) => new Vector3((float)value.X, (float)value.Y, (float)value.Z);

        public override void Sample(float progress)
        {
            if (finished) return;
            if (plant == null || highlightRenderer == null || particles == null) { Finish(); return; }
            if (float.IsNaN(progress) || float.IsInfinity(progress)) return;
            progress = Mathf.Clamp01(progress);
            WorldTarget = plant.transform.TransformPoint(leafCenter);
            HighlightStrength = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.45f, .62f, progress))
                * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.72f, 1, progress)));
            highlightMaterial.SetFloat("_Opacity", HighlightStrength);
            highlightRenderer.enabled = HighlightStrength > .0001f;
            if (progress >= .64f)
            { particles.Clear(); particleRenderer.enabled = false; return; }
            particleRenderer.enabled = true;
            if (particles.isStopped) { particles.Simulate(0, false, true, false); particles.Pause(false); }
            int visible = 0;
            for (int i = 0; i < MaximumParticles; i++)
            {
                float birth = .01f + (i % 12) * .009f;
                float arrival = Mathf.Lerp(.42f, .55f, i / (float)(MaximumParticles - 1));
                if (progress < birth || progress >= arrival + .075f) continue;
                float travel = Mathf.InverseLerp(birth, arrival, progress);
                float descent = Mathf.SmoothStep(0, 1, travel);
                float distance = skySpread * Mathf.Sqrt((i + .5f) / MaximumParticles) * Mathf.Pow(1 - descent, 1.2f);
                float angle = i * 2.399963f + travel * .8f;
                motes[visible].position = WorldTarget + new Vector3(Mathf.Cos(angle) * distance,
                    (skyHeight + .12f * Mathf.Sin(i * 1.71f)) * (1 - descent), Mathf.Sin(angle) * distance);
                float fade = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(birth, birth + .035f, progress))
                    * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(arrival, arrival + .075f, progress)));
                var color = i % 3 == 0 ? new Color(.74f, .97f, .79f, .66f * fade) : new Color(1, .94f, .73f, .72f * fade);
                motes[visible].startColor = color;
                motes[visible].startSize = moteSize * (.68f + (i % 5) * .12f);
                motes[visible].startLifetime = 1; motes[visible].remainingLifetime = 1;
                visible++;
            }
            particles.SetParticles(motes, visible);
        }

        // The record and leaf are already committed before this effect begins.
        // Growth-sequence hooks must not regenerate geometry or change its target.
        public override void BeforePlantChanges() { }
        public override void Intermediate(Transform subject) { }
        public override void Reveal(Transform subject) { }

        public override void Finish()
        {
            if (finished) return;
            finished = true; HighlightStrength = 0;
            if (highlightNode != null) highlightNode.SetActive(false);
            if (highlightFilter != null) highlightFilter.sharedMesh = null;
            if (highlightRenderer != null) highlightRenderer.sharedMaterial = null;
            if (particles != null) particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (particleRenderer != null) particleRenderer.sharedMaterial = null;
            if (particleNode != null) particleNode.SetActive(false);
            Release(highlightMesh); Release(highlightMaterial); Release(particleMaterial);
            Release(highlightNode); Release(particleNode);
            highlightMesh = null; highlightMaterial = particleMaterial = null;
            highlightNode = particleNode = null; highlightFilter = null; highlightRenderer = null;
            particles = null; particleRenderer = null;
            if (ambient != null) ambient.SetSuspended(ambientWasSuspended);
            ambient = null; plant = null;
        }
        static void Release(UnityEngine.Object resource)
        {
            if (resource == null) return;
            if (Application.isPlaying) Destroy(resource); else DestroyImmediate(resource);
        }
        void OnDisable() => Finish();
        void OnDestroy() => Finish();
    }
}
