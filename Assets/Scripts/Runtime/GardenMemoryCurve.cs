using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // One small quadratic ribbon per visible label. Coordinates are local to
    // the full-screen overlay, shared with both the card and projected leaf.
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class GardenMemoryCurve : MaskableGraphic
    {
        Vector2 leaf, control, edge;
        float width;

        public void SetCurve(Vector2 start, Vector2 middle, Vector2 end, float unit)
        {
            float nextWidth = 1.7f * unit;
            if (leaf == start && control == middle && edge == end && Mathf.Approximately(width, nextWidth)) return;
            leaf = start;
            control = middle;
            edge = end;
            width = nextWidth;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Vector2 delta = edge - leaf;
            if (delta.sqrMagnitude < .01f || width <= 0) return;
            // A soft outline keeps the cream line legible over both sky and foliage.
            AddRibbon(mesh, control, width * 2.2f, new Color32(53, 70, 52, (byte)Mathf.RoundToInt(175 * color.a)));
            AddRibbon(mesh, control, width, color);
        }

        void AddRibbon(VertexHelper mesh, Vector2 control, float thickness, Color32 tint)
        {
            int first = mesh.currentVertCount;
            const int segments = 12;
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments, u = 1 - t;
                Vector2 center = u*u*leaf + 2*u*t*control + t*t*edge;
                Vector2 tangent = u*(control-leaf) + t*(edge-control);
                Vector2 side = Vector2.Perpendicular(tangent).normalized * (thickness * .5f);
                mesh.AddVert(center - side, tint, Vector2.zero);
                mesh.AddVert(center + side, tint, Vector2.zero);
                if (i == 0) continue;
                int v = first + i * 2;
                mesh.AddTriangle(v-2, v-1, v);
                mesh.AddTriangle(v, v-1, v+1);
            }
        }
    }
}
