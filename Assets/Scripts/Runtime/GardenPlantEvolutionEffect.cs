using System.Collections.Generic;
using CapstoneDesign.Plants;
using UnityEngine;
using UnityEngine.Rendering;

namespace CapstoneDesign.Runtime
{
    // The first effect implementation uses a white emissive plant silhouette,
    // three rising ribbons, deterministic motes and a one-shot celebratory burst.
    public sealed class GardenPlantEvolutionEffect : GardenGrowthEffect
    {
        const int GrowthBurstCount = 88, CompletionCrownCount = 36;
        readonly List<Renderer> glowing = new List<Renderer>();
        readonly List<Material[]> originalMaterials = new List<Material[]>();
        readonly HashSet<NaturalMemoryLeafGlow> memoryGlows = new HashSet<NaturalMemoryLeafGlow>();
        readonly LineRenderer[] ribbons = new LineRenderer[3];
        readonly ParticleSystem.Particle[] motes = new ParticleSystem.Particle[56];
        ParticleSystem swirl, burst;
        Material ribbonMaterial, particleMaterial, whiteMaterial;
        Vector3 center;
        float height, radius;
        bool revealed, released, showingIntermediate, celebrating;
        public override int ParticleCount => (swirl == null ? 0 : swirl.particleCount) + (burst == null ? 0 : burst.particleCount);

        internal void ConfigureCompletion() => celebrating = true;

        public override void Begin(Transform plant)
        {
            target = plant;
            released = revealed = showingIntermediate = false;
            SuspendMemories(plant);
            var shader = Resources.Load<Shader>("GardenAtmosphere/PlantGrowthParticles");
            particleMaterial = new Material(shader) { name = "Growth particles (owned)", hideFlags = HideFlags.DontSave };
            ribbonMaterial = new Material(shader) { name = "Growth ribbons (owned)", hideFlags = HideFlags.DontSave };
            ribbonMaterial.SetFloat("_Round", 0);
            whiteMaterial = new Material(Resources.Load<Shader>("GardenAtmosphere/PlantGrowthWhite"))
                { name = "Growth white silhouette (owned)", hideFlags = HideFlags.DontSave };
            Measure(plant);
            for (int i = 0; i < ribbons.Length; i++)
            {
                var node = new GameObject("Growth spiral " + i); node.transform.SetParent(transform, false);
                var line = node.AddComponent<LineRenderer>(); ribbons[i] = line;
                line.sharedMaterial = ribbonMaterial; line.useWorldSpace = true; line.positionCount = 60;
                line.widthMultiplier = Mathf.Max(.018f, radius * .12f);
                line.numCornerVertices = 2; line.numCapVertices = 2;
                line.shadowCastingMode = ShadowCastingMode.Off; line.receiveShadows = false;
            }
            swirl = CreateParticles("Growth swirling motes", 56);
            burst = CreateParticles("Growth celebration burst", celebrating ? GrowthBurstCount + CompletionCrownCount : 96);
            if (celebrating)
            {
                var color = new Gradient();
                color.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                    new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(.55f, .45f), new GradientAlphaKey(0, 1) });
                var fade = burst.colorOverLifetime;
                fade.enabled = true; fade.color = new ParticleSystem.MinMaxGradient(color);
            }
            foreach (var child in GetComponentsInChildren<Transform>(true)) child.gameObject.layer = plant.gameObject.layer;
        }

        ParticleSystem CreateParticles(string name, int max)
        {
            var node = new GameObject(name); node.SetActive(false); node.transform.SetParent(transform, false);
            var system = node.AddComponent<ParticleSystem>();
            var main = system.main; main.playOnAwake = false; main.loop = false; main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.useUnscaledTime = true;
            main.startLifetime = 1.25f; main.startSize = .04f; main.startSpeed = 0;
            var emission = system.emission; emission.enabled = false;
            var shape = system.shape; shape.enabled = false;
            var renderer = system.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = particleMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            system.useAutoRandomSeed = false; system.randomSeed = 17;
            node.SetActive(true); system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return system;
        }

        void Measure(Transform plant)
        {
            var bounds = new Bounds(plant.position + Vector3.up * .12f, Vector3.one * .25f);
            foreach (var renderer in plant.GetComponentsInChildren<Renderer>())
                if (renderer.GetComponentInParent<NaturalMemoryLeafGlow>() == null) bounds.Encapsulate(renderer.bounds);
            center = new Vector3(bounds.center.x, plant.position.y, bounds.center.z);
            height = Mathf.Max(.65f, bounds.max.y - center.y + .18f);
            radius = Mathf.Max(.22f, Mathf.Max(bounds.extents.x, bounds.extents.z) + .15f);
        }

        public override void Sample(float progress)
        {
            float strength = revealed ? 1 - Mathf.InverseLerp(.58f, .82f, progress) : Mathf.SmoothStep(0, 1, progress / .25f);
            for (int ribbon = 0; ribbon < ribbons.Length; ribbon++)
            {
                var line = ribbons[ribbon]; if (line == null) continue;
                var color = ribbon == 1 ? new Color(.67f, 1, .88f, strength * .8f) : new Color(1, .88f, .52f, strength * .8f);
                line.startColor = color; line.endColor = new Color(1, 1, 1, 0);
                for (int i = 0; i < line.positionCount; i++)
                {
                    float t = i / (float)(line.positionCount - 1);
                    float angle = progress * 22 + t * Mathf.PI * 4 + ribbon * Mathf.PI * 2 / 3;
                    float width = radius * (.65f + .65f * Mathf.Sin(t * Mathf.PI));
                    line.SetPosition(i, center + new Vector3(Mathf.Cos(angle) * width, t * height, Mathf.Sin(angle) * width));
                }
            }
            for (int i = 0; i < motes.Length; i++)
            {
                float t = Mathf.Repeat(i * .618034f + progress * 1.2f, 1);
                float angle = i * 2.399963f + progress * 25;
                motes[i].position = center + new Vector3(Mathf.Cos(angle) * radius, t * height, Mathf.Sin(angle) * radius);
                motes[i].startColor = new Color(1, .96f, .72f, strength * Mathf.Sin(t * Mathf.PI));
                motes[i].startSize = Mathf.Max(.018f, radius * .065f);
                motes[i].startLifetime = 1; motes[i].remainingLifetime = 1;
            }
            swirl.SetParticles(motes, motes.Length);
            float glow = revealed ? 1 - Mathf.InverseLerp(.58f, .77f, progress) : Mathf.InverseLerp(.20f, .43f, progress);
            // Keep the intervening leaf/bud shapes readable while they glow.
            // The final reveal retains the existing full white flash and burst.
            if (!revealed && showingIntermediate) glow = Mathf.Min(glow, .22f);
            whiteMaterial.SetFloat("_Glow", glow);
            if (!revealed && glow > .02f && glowing.Count == 0) Illuminate(target);
            if (revealed && glow <= .01f) RestoreMaterials(true);
        }
        Transform target;
        void Illuminate(Transform plant)
        {
            if (plant == null) return;
            SuspendMemories(plant);
            foreach (var renderer in plant.GetComponentsInChildren<Renderer>())
            {
                if (renderer.GetComponentInParent<NaturalMemoryLeafGlow>() != null) continue;
                glowing.Add(renderer); originalMaterials.Add(renderer.sharedMaterials);
                var white = new Material[renderer.sharedMaterials.Length];
                for (int i = 0; i < white.Length; i++) white[i] = whiteMaterial;
                renderer.sharedMaterials = white;
            }
        }
        void SuspendMemories(Transform plant)
        {
            if (plant == null) return;
            foreach (var glow in plant.GetComponentsInChildren<NaturalMemoryLeafGlow>(true))
            { memoryGlows.Add(glow); glow.SetSuspended(true); }
        }
        void RestoreMaterials(bool restoreMemories = false)
        {
            for (int i = 0; i < glowing.Count; i++) if (glowing[i] != null) glowing[i].sharedMaterials = originalMaterials[i];
            glowing.Clear(); originalMaterials.Clear();
            if (restoreMemories)
            {
                foreach (var glow in memoryGlows) if (glow != null) glow.SetSuspended(false);
                memoryGlows.Clear();
            }
        }
        public override void BeforePlantChanges() => RestoreMaterials();
        public override void Intermediate(Transform plant)
        {
            target = plant; showingIntermediate = true;
            Measure(plant); Illuminate(plant);
        }
        public override void Reveal(Transform plant)
        {
            revealed = true; target = plant; Measure(plant); Illuminate(plant);
            burst.Play();
            for (int i = 0; i < GrowthBurstCount; i++)
            {
                float y = 1 - 2 * (i + .5f) / GrowthBurstCount;
                float angle = i * 2.399963f, ring = Mathf.Sqrt(1 - y * y);
                var direction = new Vector3(Mathf.Cos(angle) * ring, y * .65f + .4f, Mathf.Sin(angle) * ring);
                var emit = new ParticleSystem.EmitParams {
                    position = center + Vector3.up * height * .48f,
                    velocity = direction * Mathf.Max(.65f, radius * (celebrating ? 2.6f : 3.3f)),
                    startLifetime = celebrating ? 1.1f + (i % 5) * .18f : .8f + (i % 5) * .08f,
                    startSize = celebrating ? Mathf.Max(.022f, radius * .085f) : Mathf.Max(.026f, radius * .11f),
                    startColor = celebrating
                        ? (i % 3 == 0 ? new Color(1, .97f, .86f, .9f) : new Color(1, .84f, .52f, .86f))
                        : i % 3 == 0 ? new Color(.64f, 1, .77f) : i % 3 == 1 ? new Color(1, .84f, .38f) : Color.white
                };
                burst.Emit(emit, 1);
            }
            if (celebrating) EmitCompletionCrown();
        }

        void EmitCompletionCrown()
        {
            // A wide second ring of warm sparks frames the upper plant as its colors return.
            for (int i = 0; i < CompletionCrownCount; i++)
            {
                float angle = i * Mathf.PI * 2 / CompletionCrownCount;
                var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                burst.Emit(new ParticleSystem.EmitParams {
                    position = center + outward * (radius * .3f) + Vector3.up * height * .68f,
                    velocity = outward * Mathf.Max(.72f, radius * 3.1f) + Vector3.up * (.16f + (i % 4) * .13f),
                    startLifetime = 1.35f + (i % 4) * .13f,
                    startSize = Mathf.Max(.027f, radius * .092f),
                    startColor = i % 4 == 0 ? new Color(1, .98f, .88f, .94f) : new Color(1, .76f, .36f, .85f)
                }, 1);
            }
        }
        public override void Finish()
        {
            if (released) return; released = true; RestoreMaterials(true);
            if (swirl != null) swirl.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (burst != null) burst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ReleaseMaterial(whiteMaterial); ReleaseMaterial(ribbonMaterial); ReleaseMaterial(particleMaterial);
        }
        static void ReleaseMaterial(Material material)
        {
            if (material == null) return;
            if (Application.isPlaying) Destroy(material); else DestroyImmediate(material);
        }
        void OnDestroy() => Finish();
    }
}
