using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Plants;
using UnityEngine;
using UnityEngine.Rendering;

namespace CapstoneDesign.Plants
{
    // A view-only accent on real leaf edges. It never adds a leaf, changes the
    // botanical mesh, carries record text, or participates in picking.
    [DisallowMultipleComponent]
    public sealed class NaturalMemoryLeafGlow : MonoBehaviour
    {
        const int MaximumMotes = 12;
        readonly ParticleSystem.Particle[] motes = new ParticleSystem.Particle[MaximumMotes];
        readonly List<Vector3> centers = new List<Vector3>();
        readonly List<float> radii = new List<float>();
        readonly List<float> phases = new List<float>();
        Mesh perimeter;
        Material edgeMaterial, moteMaterial;
        MeshFilter filter;
        MeshRenderer edgeRenderer;
        ParticleSystem particles;
        ParticleSystemRenderer particleRenderer;
        bool suspended;
        public int BoundLeafCount => centers.Count;
        public int ParticleCount => particles == null ? 0 : particles.particleCount;
        public int RebuildCount { get; private set; }
        public Mesh PerimeterMesh => perimeter;
        public bool IsSuspended => suspended;
        public bool ReducedMotion { get; set; }
        public bool HasAnimation => BoundLeafCount > 0 && !suspended && !ReducedMotion;
        public bool AutomaticAnimation { get; set; } = true;

        public void Rebuild(PlantMeshData geometry)
        {
            centers.Clear(); radii.Clear(); phases.Clear();
            var selected = new HashSet<string>(geometry.Organs.Where(organ => organ.Selectable)
                .Select(organ => organ.NaturalLeafId));
            var leaves = geometry.NaturalLeaves.Where(leaf => selected.Contains(leaf.LeafId)).ToArray();
            if (leaves.Length == 0) { DisposeOwnedResources(); return; }
            var vertices = new List<Vector3>(); var uv = new List<Vector2>(); var triangles = new List<int>();
            foreach (var leaf in leaves)
            {
                var center = Point(leaf.Center); float radius = .008f;
                foreach (var contour in leaf.Contours)
                    foreach (var point in contour) radius = Mathf.Max(radius, Vector3.Distance(center, Point(point)));
                centers.Add(center); radii.Add(Mathf.Clamp(radius, .008f, .12f)); phases.Add(Phase(leaf.LeafId));
                float width = Mathf.Clamp(radius * .035f, .00045f, .0015f);
                foreach (var contour in leaf.Contours)
                    for (int edge = 0; edge < contour.Length; edge++)
                    {
                        var a = Point(contour[edge]); var b = Point(contour[(edge + 1) % contour.Length]);
                        // Each blade boundary has one adjacent face on each side
                        // of its volume. The strip lies inward on those exact
                        // triangles, including compound leaflets and old flat blades.
                        for (int triangle = leaf.FirstTriangle; triangle < leaf.FirstTriangle + leaf.TriangleCount; triangle++)
                        {
                            var p = Point(geometry.Vertices[triangle * 3]);
                            var q = Point(geometry.Vertices[triangle * 3 + 1]);
                            var r = Point(geometry.Vertices[triangle * 3 + 2]);
                            if (!Contains(p, q, r, a) || !Contains(p, q, r, b)) continue;
                            var c = !Same(p, a) && !Same(p, b) ? p : !Same(q, a) && !Same(q, b) ? q : r;
                            AddStrip(a, b, c, width, vertices, uv, triangles);
                        }
                    }
            }
            EnsureResources();
            var next = new Mesh { name = "Natural memory leaf perimeter (owned)", hideFlags = HideFlags.DontSave,
                indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            next.SetVertices(vertices); next.SetUVs(0, uv); next.SetTriangles(triangles, 0); next.RecalculateBounds();
            var previous = perimeter; perimeter = next; filter.sharedMesh = next; Release(previous);
            RebuildCount++;
            Sample(Time.unscaledTime, AutomaticAnimation);
        }

        static bool Same(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < .000000000001f;
        static bool Contains(Vector3 a, Vector3 b, Vector3 c, Vector3 point) => Same(a, point) || Same(b, point) || Same(c, point);
        static Vector3 Point(PlantVector point) => new Vector3((float)point.X, (float)point.Y, (float)point.Z);
        static float Phase(string identity)
        {
            uint hash = 2166136261;
            foreach (char value in identity ?? "") hash = (hash ^ value) * 16777619;
            return (hash % 10007) / 10007f;
        }
        static void AddStrip(Vector3 a, Vector3 b, Vector3 c, float width,
            List<Vector3> vertices, List<Vector2> uv, List<int> triangles)
        {
            var edge = b - a; if (edge.sqrMagnitude < .000000001f) return;
            float altitude = Vector3.Cross(edge.normalized, c - a).magnitude;
            if (altitude < .000001f) return;
            float inward = Mathf.Min(.15f, width / altitude);
            int first = vertices.Count;
            // No outward extrusion: every strip vertex is within a leaf face.
            // A tiny depth bias in the shader avoids z-fighting on the same face.
            vertices.Add(a); vertices.Add(b); vertices.Add(Vector3.Lerp(a, c, inward)); vertices.Add(Vector3.Lerp(b, c, inward));
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1));
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
            triangles.Add(first + 2); triangles.Add(first + 1); triangles.Add(first + 3);
        }

        void EnsureResources()
        {
            var shader = Resources.Load<Shader>("GardenAtmosphere/NaturalMemoryLeafGlow");
            if (shader == null) throw new InvalidOperationException("Natural memory leaf glow shader is missing.");
            if (edgeMaterial == null)
            {
                edgeMaterial = new Material(shader) { name = "Natural memory leaf rim (owned)", hideFlags = HideFlags.DontSave };
                edgeMaterial.SetFloat("_Round", 0);
                edgeMaterial.SetColor("_Tint", new Color(.80f, .93f, .62f, .35f));
            }
            if (moteMaterial == null)
            {
                moteMaterial = new Material(shader) { name = "Natural memory leaf motes (owned)", hideFlags = HideFlags.DontSave };
                moteMaterial.SetFloat("_Round", 1); moteMaterial.SetColor("_Tint", Color.white);
            }
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
            if (edgeRenderer == null) edgeRenderer = gameObject.AddComponent<MeshRenderer>();
            edgeRenderer.sharedMaterial = edgeMaterial; edgeRenderer.shadowCastingMode = ShadowCastingMode.Off;
            edgeRenderer.receiveShadows = false; edgeRenderer.lightProbeUsage = LightProbeUsage.Off;
            edgeRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (particles == null)
            {
                var node = new GameObject("Natural memory leaf ambient motes") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
                node.SetActive(false); node.transform.SetParent(transform, false);
                particles = node.AddComponent<ParticleSystem>();
                var main = particles.main; main.playOnAwake = false; main.loop = false; main.maxParticles = MaximumMotes;
                main.simulationSpace = ParticleSystemSimulationSpace.Local; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.useUnscaledTime = true; main.startSpeed = 0; main.startSize = .004f; main.startLifetime = 1;
                var emission = particles.emission; emission.enabled = false;
                var shape = particles.shape; shape.enabled = false;
                particles.useAutoRandomSeed = false; particles.randomSeed = 977;
                particleRenderer = particles.GetComponent<ParticleSystemRenderer>();
                particleRenderer.renderMode = ParticleSystemRenderMode.Billboard; particleRenderer.sharedMaterial = moteMaterial;
                particleRenderer.shadowCastingMode = ShadowCastingMode.Off; particleRenderer.receiveShadows = false;
                particleRenderer.lightProbeUsage = LightProbeUsage.Off; particleRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                node.SetActive(true); particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            gameObject.layer = transform.parent.gameObject.layer;
            particles.gameObject.layer = gameObject.layer;
        }

        void LateUpdate()
        {
            if (Application.isPlaying && AutomaticAnimation) Sample(Time.unscaledTime, true);
        }
        public void Sample(float seconds, bool animate = true)
        {
            if (edgeRenderer == null || edgeMaterial == null || centers.Count == 0) return;
            bool motion = animate && !ReducedMotion;
            float time = motion ? seconds : 0;
            edgeRenderer.enabled = !suspended;
            particleRenderer.enabled = !suspended && motion;
            edgeMaterial.SetFloat("_Opacity", motion ? .77f + .13f * Mathf.Sin(time * Mathf.PI * 2 / 3.8f) : .77f);
            if (suspended || !motion) { particles.Clear(); return; }
            // This system is sampled explicitly, including in an offscreen
            // studio that is deactivated between renders. Initialize native
            // simulation before injecting particles and keep its clock paused;
            // neither Editor preview nor runtime culling may advance the motes.
            if (particles.isStopped)
            {
                particles.Simulate(0, false, true, false);
                particles.Pause(false);
            }
            int count = Mathf.Min(MaximumMotes, centers.Count * 2);
            for (int i = 0; i < count; i++)
            {
                int leaf = i * centers.Count / count;
                float phase = phases[leaf] + i * .381966f;
                float cycle = Mathf.Repeat(time / 4.7f + phase, 1);
                float angle = phase * Mathf.PI * 2 + time * .45f;
                float orbit = radii[leaf] * .36f;
                motes[i].position = centers[leaf] + new Vector3(Mathf.Cos(angle) * orbit,
                    .008f + cycle * Mathf.Min(.045f, radii[leaf] * .65f), Mathf.Sin(angle) * orbit);
                motes[i].startSize = Mathf.Clamp(radii[leaf] * .065f, .0027f, .0065f);
                motes[i].startColor = new Color(.88f, .97f, .68f, .34f * Mathf.Pow(Mathf.Sin(cycle * Mathf.PI), 2));
                motes[i].startLifetime = 1; motes[i].remainingLifetime = 1;
            }
            particles.SetParticles(motes, count);
        }
        public void SetSuspended(bool value)
        {
            suspended = value; Sample(Time.unscaledTime, AutomaticAnimation);
        }
        void OnDisable()
        {
            if (particles != null) particles.Clear();
        }
        public void DisposeOwnedResources()
        {
            centers.Clear(); radii.Clear(); phases.Clear();
            if (filter != null) filter.sharedMesh = null;
            if (edgeRenderer != null) { edgeRenderer.sharedMaterial = null; edgeRenderer.enabled = false; }
            if (particles != null)
            {
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                particleRenderer.sharedMaterial = null; particles.gameObject.SetActive(false);
                Release(particles.gameObject); particles = null; particleRenderer = null;
            }
            Release(perimeter); Release(edgeMaterial); Release(moteMaterial);
            perimeter = null; edgeMaterial = moteMaterial = null;
        }
        static void Release(UnityEngine.Object resource)
        {
            if (resource == null) return;
            if (Application.isPlaying) Destroy(resource); else DestroyImmediate(resource);
        }
        void OnDestroy() => DisposeOwnedResources();
    }
}
