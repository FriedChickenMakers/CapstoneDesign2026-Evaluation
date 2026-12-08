using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Prototype;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // Projects the current mesh into the very same UI rectangle as the garden camera.
    [DefaultExecutionOrder(20)]
    sealed class GardenMemoryOverlay : MonoBehaviour
    {
        internal readonly struct Entry
        {
            public readonly PlantVector Center;
            public readonly int FirstTriangle, TriangleCount;
            public readonly string Id, Date, Mood, Note;

            public Entry(PlantOrganGeometry organ, string date, string mood, string note)
            { Center = organ.Center; FirstTriangle = organ.FirstTriangle; TriangleCount = organ.TriangleCount; Id = organ.OrganId; Date = date; Mood = mood; Note = note; }
        }

        sealed class Callout
        {
            public RectTransform Panel, NoteViewport;
            public GardenMemoryCurve Line;
            public int Index, Side, CurveSide, SurfaceTriangle = -1;
            public float Priority;
            public Rect Bounds;
            public bool Placed, WasPlaced;
            public TMP_Text Date, Mood, Note;
            public PrototypeMoodFace Face;
            public ScrollRect Scroll;
            public Image NoteHit;
            public Vector2 Anchor, PreviousAnchor;
            public Vector2 MeasuredSize;
        }

        readonly List<Callout> cards = new List<Callout>();
        readonly List<Callout> ordered = new List<Callout>();
        // A triangle clipped to a rectangle has at most seven vertices.
        readonly Vector2[] clipA = new Vector2[8], clipB = new Vector2[8];
        const int MaximumLabels = 5;
        readonly List<Callout> placed = new List<Callout>(MaximumLabels);
        readonly List<Callout> visible = new List<Callout>(MaximumLabels);
        readonly float[] xChoices = new float[1 + MaximumLabels * 4];
        readonly float[] yChoices = new float[1 + MaximumLabels * 4];
        static readonly IComparer<Callout> FrontFirst = Comparer<Callout>.Create((a,b) =>
        {
            int depth = a.Priority.CompareTo(b.Priority);
            return depth != 0 ? depth : a.Index.CompareTo(b.Index);
        });
        GardenMemoryPicker.Snapshot picker;
        PlantMeshData geometry;
        Matrix4x4 previousProjection, previousPlant, previousCanvas;
        Rect previousArea, previousUv;
        bool layoutDirty = true;
        Entry[] entries = Array.Empty<Entry>();
        PrototypeGardenPreviewLayout preview;
        RawImage image;
        Transform plant;
        RectTransform root, header;
        RectTransform[] shade;
        public bool HasEntries => entries.Length > 0;
        public bool Showing { get; private set; }
        public bool Teaching { get; private set; }

        public void Initialize(PrototypeGardenPreviewLayout view, RectTransform toggle)
        {
            root = (RectTransform)transform;
            preview = view;
            image = view.GetComponent<RawImage>();
            header = toggle;
        }

        internal void InvalidateOcclusion()
        {
            picker = null;
            layoutDirty = true;
        }

        public void Bind(Transform subject, Entry[] records)
        {
            var mesh = subject == null ? null : subject.GetComponent<ProceduralPlantView>()?.Geometry;
            if (geometry != mesh || plant != subject)
            {
                picker = null;
                geometry = mesh;
                layoutDirty = true;
            }
            plant = subject;
            if (entries.SequenceEqual(records)) return;
            entries = records;
            layoutDirty = true;
            if (!HasEntries) { SetShowing(false); SetTeaching(false); }
            SyncCards();
        }

        public void SetShowing(bool visible)
        {
            Showing = visible && HasEntries;
            layoutDirty = true;
            SyncCards();
            if (Showing) RefreshLayout();
        }

        void SyncCards()
        {
            int count = Showing ? entries.Length : 0;
            for (int i = 0; i < count; i++)
            {
                if (i == cards.Count) cards.Add(CreateCard());
                var card = cards[i];
                var data = entries[i];
                card.Index = i;
                card.Date.text = data.Date;
                card.Mood.text = data.Mood ?? "";
                card.Face.mood = FaceFor(data.Mood);
                card.Face.SetVerticesDirty();
                if (card.Note.text != (data.Note ?? ""))
                {
                    card.Note.text = data.Note ?? "";
                    card.MeasuredSize = Vector2.zero;
                    card.Scroll.StopMovement();
                    card.Scroll.verticalNormalizedPosition = 1;
                }
            }
            for (int i = count; i < cards.Count; i++)
            {
                Hide(cards[i]);
            }
        }

        static void Hide(Callout card)
        {
            card.Placed = card.WasPlaced = false;
            card.Side = card.CurveSide = 0;
            card.SurfaceTriangle = -1;
            if (card.Panel.gameObject.activeSelf) card.Panel.gameObject.SetActive(false);
            if (card.Line.gameObject.activeSelf) card.Line.gameObject.SetActive(false);
        }

        void HideUntilProjectionReturns()
        {
            foreach (var card in cards) Hide(card);
            layoutDirty = true;
        }

        static Mood FaceFor(string mood)
        {
            switch (mood)
            {
                case "기쁨": case "뿌듯함": return Mood.Happy;
                case "편안함": return Mood.Calm;
                case "슬픔": case "화남": return Mood.Down;
                case "불안함": case "답답함": return Mood.Tired;
                case "무덤덤함": return Mood.Neutral;
                default: return Mood.None;
            }
        }

        Callout CreateCard()
        {
            var line = Node(root, "Garden.MemoryLine").gameObject.AddComponent<GardenMemoryCurve>();
            line.color = new Color32(245, 244, 218, 230);
            line.rectTransform.anchorMin = Vector2.zero;
            line.rectTransform.anchorMax = Vector2.one;
            line.rectTransform.offsetMin = line.rectTransform.offsetMax = Vector2.zero;
            line.raycastTarget = false;
            line.transform.SetAsFirstSibling();
            var panel = ImageNode(root, "Garden.MemoryCallout", new Color32(248, 247, 235, 255));
            GardenUi.Round(panel, panel.color);
            var face = Node(panel.rectTransform, "Garden.MemoryFace").gameObject.AddComponent<PrototypeMoodFace>();
            face.raycastTarget = false;
            var viewport = ImageNode(panel.rectTransform, "Garden.MemoryNoteViewport", Color.clear);
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            var note = Label(viewport.rectTransform, "Garden.MemoryNote", GardenUi.Ink);
            scroll.viewport = viewport.rectTransform;
            scroll.content = note.rectTransform;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 20;
            note.rectTransform.anchorMin = note.rectTransform.anchorMax = new Vector2(.5f, 1);
            note.rectTransform.pivot = new Vector2(.5f, 1);
            note.rectTransform.anchoredPosition = Vector2.zero;
            return new Callout { Panel = panel.rectTransform, Line = line,
                Face = face, Date = Label(panel.rectTransform, "Garden.MemoryDate", GardenUi.Muted),
                Mood = Label(panel.rectTransform, "Garden.MemoryMood", GardenUi.Ink), Note = note,
                Scroll = scroll, NoteViewport = viewport.rectTransform, NoteHit = viewport };
        }

        public void SetTeaching(bool active)
        {
            Teaching = active;
            if (active && shade == null)
            {
                shade = new RectTransform[4];
                for (int i = 0; i < shade.Length; i++)
                {
                    var dim = ImageNode(root, "Garden.MemorySpotlight", new Color(0, 0, 0, .68f));
                    dim.raycastTarget = true;
                    shade[i] = dim.rectTransform;
                }
            }
            if (shade == null) return;
            foreach (var panel in shade) panel.gameObject.SetActive(active);
            if (active) RefreshLayout();
        }

        void LateUpdate() => RefreshLayout();

        internal void RefreshLayout()
        {
            if (Teaching && root != null && header != null) PlaceShade();
            if (!Showing) return;
            if (root == null || header == null || image == null || plant == null || preview == null || preview.orbit?.previewCamera == null)
            { HideUntilProjectionReturns(); return; }
            var camera = preview.orbit.previewCamera;
            var bounds = preview.VisibleAreaInViewport;
            var area = Rect.MinMaxRect(ToLocal(bounds.min).x, ToLocal(bounds.min).y, ToLocal(bounds.max).x, ToLocal(bounds.max).y);
            var uv = image.uvRect;
            if (area.width <= 0 || area.height <= 0 || uv.width == 0 || uv.height == 0)
            { HideUntilProjectionReturns(); return; }
            var projection = camera.projectionMatrix * camera.worldToCameraMatrix;
            var localToWorld = plant.localToWorldMatrix;
            var canvasMatrix = root.worldToLocalMatrix * image.rectTransform.localToWorldMatrix;
            if (!layoutDirty && projection == previousProjection && localToWorld == previousPlant
                && previousArea == area && previousUv == uv && canvasMatrix == previousCanvas) return;
            if (picker == null || picker.LocalToWorld != localToWorld)
            {
                picker = GardenMemoryPicker.Capture(plant.GetComponent<ProceduralPlantView>(), plant.parent);
                picker?.IndexTriangles();
            }
            layoutDirty = false;
            previousPlant = localToWorld;
            previousProjection = projection;
            previousCanvas = canvasMatrix;
            previousArea = area;
            previousUv = uv;

            float unit = area.width / 390f;
            var size = new Vector2(138 * unit, Mathf.Min(80 * unit, area.height * .48f));
            ordered.Clear();
            placed.Clear();
            Vector2 cluster = Vector2.zero;
            float depthMargin = picker == null ? 0 : picker.WorldBounds.size.magnitude * .035f;
            for (int i = 0; i < entries.Length; i++)
            {
                var card = cards[i];
                card.PreviousAnchor = card.Anchor;
                card.WasPlaced = card.Placed;
                card.Placed = false;
                if (!FindVisibleAnchor(card, camera, uv, area, out float depth)) continue;
                // Give an incumbent a small margin when two visible surfaces exchange depth.
                card.Priority = depth - (card.WasPlaced ? depthMargin : 0);
                ordered.Add(card);
            }
            ordered.Sort(FrontFirst);
            visible.Clear();
            for (int i = 0; i < ordered.Count && i < MaximumLabels; i++)
            {
                visible.Add(ordered[i]);
                cluster += ordered[i].Anchor;
            }
            if (visible.Count > 0) cluster /= visible.Count;
            // Reserve the visible leaf locations before placing any card. A front
            // card must leave the anchors of later cards visible and tappable too.
            foreach (var card in visible)
            {
                Vector2 direction = (card.Anchor - cluster) / unit;
                if (direction.sqrMagnitude < 16) direction = new Vector2(1, .45f);
                direction.Normalize();
                // A narrow upright stalk has little horizontal spread. Leave its
                // silhouette readable, while keeping each label near the height of its leaf.
                float bias = LateralBias(direction.x, card.Index, ref card.Side);
                direction = new Vector2(direction.x + .9f * bias, direction.y * .75f).normalized;
                // Offset past the card boundary even when the leaf lies diagonally from its label.
                Vector2 half = size * .5f;
                float toEdge = Mathf.Min(half.x / Mathf.Max(.001f, Mathf.Abs(direction.x)),
                    half.y / Mathf.Max(.001f, Mathf.Abs(direction.y)));
                Vector2 desired = card.Anchor + direction * (toEdge + 28 * unit);
                if (card.WasPlaced && card.Bounds.size == size && (card.Anchor - card.PreviousAnchor).sqrMagnitude < 144 * unit * unit)
                {
                    // Keep near-equivalent positions stable during slow drags while tracking the same leaf.
                    Vector2 previous = card.Bounds.center + card.Anchor - card.PreviousAnchor;
                    desired += Vector2.ClampMagnitude(previous - desired, 10 * unit);
                }
                if (!TryPlace(desired, card.Anchor, size, area, unit, out card.Bounds)) continue;
                card.Placed = true;
                placed.Add(card);
                Place(card.Panel, card.Bounds);
                LayoutCard(card, size, unit);
            }
            foreach (var card in placed)
            {
                Vector2 end = Vector2.Max(card.Bounds.min, Vector2.Min(card.Anchor, card.Bounds.max));
                Vector2 mid = (card.Anchor + end) * .5f;
                var delta = end - card.Anchor;
                var bend = Vector2.Perpendicular(delta.normalized) * Mathf.Min(delta.magnitude * .25f, 20.4f * unit);
                int a = ObstructionSamples(card, mid+bend, end), b = ObstructionSamples(card, mid-bend, end);
                // The default arc rises for left and right labels. Near-vertical curves
                // retain their previous side so crossing vertical does not flip the line.
                if (a!=b) card.CurveSide=a<b ? 1 : -1;
                else if (card.CurveSide==0 || Mathf.Abs(delta.x)>Mathf.Abs(delta.y)*.25f)
                    card.CurveSide=delta.x>=0 ? 1 : -1;
                card.Line.SetCurve(card.Anchor, mid+bend*card.CurveSide, end, unit);
            }
            for (int i = 0; i < entries.Length; i++)
            {
                var card = cards[i];
                if (card.Panel.gameObject.activeSelf != card.Placed) card.Panel.gameObject.SetActive(card.Placed);
                if (card.Line.gameObject.activeSelf != card.Placed) card.Line.gameObject.SetActive(card.Placed);
            }
        }

        static float LateralBias(float x, int index, ref int side)
        {
            const float release = .36f;
            if (side == 0) side = Mathf.Abs(x) >= release ? (x >= 0 ? 1 : -1) : (index % 2 == 0 ? -1 : 1);
            else if (x * side < -release) side = -side;
            // The preference fades to zero at the release threshold. Both the old
            // side and new side give the same offset at the actual switch.
            float absolute = Mathf.Clamp01(Mathf.Abs(x) / release);
            return Mathf.Clamp(x / release + side * (1 - Mathf.SmoothStep(0,1,absolute)), -1, 1);
        }

        int ObstructionSamples(Callout owner, Vector2 control, Vector2 end)
        {
            int hits=0;
            for(int i=1;i<8;i++)
            {
                float t=i/8f,u=1-t;
                var point=u*u*owner.Anchor+2*u*t*control+t*t*end;
                foreach(var other in placed)
                    if(other!=owner && other.Bounds.Contains(point)){hits++;break;}
            }
            return hits;
        }

        bool FindVisibleAnchor(Callout card, Camera camera, Rect uv, Rect area, out float depth)
        {
            depth = 0;
            if (picker == null || geometry == null) return false;
            var entry = entries[card.Index];
            Vector3 View(PlantVector point) => camera.WorldToViewportPoint(plant.TransformPoint(new Vector3((float)point.X,(float)point.Y,(float)point.Z)));
            Vector2 Local(Vector3 v) => ToLocal(new Vector2((v.x - uv.x) / uv.width, (v.y - uv.y) / uv.height));

            // A folded leaf's centre may be off its surface. Use a few actual triangle interiors.
            for (int k = -1; k < 3 && entry.TriangleCount > 0; k++)
            {
                if (k < 0 && (!card.WasPlaced || card.SurfaceTriangle < 0 || card.SurfaceTriangle >= entry.TriangleCount)) continue;
                int fraction = k == 0 ? 3 : k == 1 ? 1 : 5;
                int triangle = k < 0 ? card.SurfaceTriangle : entry.TriangleCount * fraction / 6;
                int offset = (entry.FirstTriangle + triangle) * 3;
                var a = geometry.Vertices[offset]; var b = geometry.Vertices[offset+1]; var c = geometry.Vertices[offset+2];
                var v = View(new PlantVector((a.X+b.X+c.X)/3,(a.Y+b.Y+c.Y)/3,(a.Z+b.Z+c.Z)/3));
                var anchor = Local(v);
                if (v.z > 0 && area.Contains(anchor) && HitDisplayedLeaf(card, entry.Id, camera, uv, anchor, out depth))
                { card.SurfaceTriangle=triangle; return true; }
            }
            // If the centre is outside the panel, the rim of the leaf can still be inside.
            // Clip that projected triangle to the panel and probe inside the visible portion.
            // For interior leaves, sample up to eight more triangles spread across the
            // surface before declaring it occluded. Outside-centre leaves require clipping.
            bool clipped = !area.Contains(Local(View(entry.Center)));
            int probes = clipped ? entry.TriangleCount : Mathf.Min(entry.TriangleCount, 8);
            for (int k = 0; k < probes; k++)
            {
                int t=k*entry.TriangleCount/probes;
                int n = (entry.FirstTriangle + t) * 3;
                var a = View(geometry.Vertices[n]); var b = View(geometry.Vertices[n+1]); var c = View(geometry.Vertices[n+2]);
                if (a.z <= 0 || b.z <= 0 || c.z <= 0) continue;
                clipA[0]=Local(a); clipA[1]=Local(b); clipA[2]=Local(c);
                int count = Clip(clipA,3,clipB,0,area.xMin,true);
                count = Clip(clipB,count,clipA,0,area.xMax,false);
                count = Clip(clipA,count,clipB,1,area.yMin,true);
                count = Clip(clipB,count,clipA,1,area.yMax,false);
                if (count < 3) continue;
                Vector2 anchor = Vector2.zero;
                for(int i=0;i<count;i++) anchor += clipA[i];
                if (HitDisplayedLeaf(card, entry.Id, camera, uv, anchor/count, out depth))
                { card.SurfaceTriangle=t; return true; }
            }
            return false;
        }

        static int Clip(Vector2[] input, int count, Vector2[] output, int axis, float limit, bool keepAbove)
        {
            if (count == 0) return 0;
            int written = 0;
            var previous = input[count-1];
            bool lastInside = keepAbove ? previous[axis]>=limit : previous[axis]<=limit;
            for(int i=0;i<count;i++)
            {
                var next=input[i];
                bool inside=keepAbove ? next[axis]>=limit : next[axis]<=limit;
                if (inside != lastInside)
                    output[written++] = Vector2.LerpUnclamped(previous,next,(limit-previous[axis])/(next[axis]-previous[axis]));
                if (inside) output[written++] = next;
                previous=next;lastInside=inside;
            }
            return written;
        }

        bool HitDisplayedLeaf(Callout card, string id, Camera camera, Rect uv, Vector2 anchor, out float depth)
        {
            Vector2 onImage=image.rectTransform.InverseTransformPoint(card.Line.rectTransform.TransformPoint(anchor));
            var displayed=uv.min+Vector2.Scale(uv.size,Rect.PointToNormalized(image.rectTransform.rect,onImage));
            var ray=camera.ViewportPointToRay(displayed);
            depth=0;
            if(!picker.TryPick(ray,out var hit,out var distance) || hit!=id) return false;
            card.Anchor=anchor;
            depth=Vector3.Dot(ray.GetPoint(distance)-camera.transform.position,camera.transform.forward);
            return true;
        }

        bool TryPlace(Vector2 desired, Vector2 anchor, Vector2 size, Rect area, float unit, out Rect bounds)
        {
            // For axis-aligned cards the closest collision-free centre lies at
            // the request or an edge of an expanded occupied rectangle.
            Vector2 half = size * .5f, pad = Vector2.one * (4 * unit);
            Vector2 low = area.min + half + pad, high = area.max - half - pad;
            bounds = default;
            if (low.x > high.x || low.y > high.y) return false;
            xChoices[0] = desired.x; yChoices[0] = desired.y;
            int n = 1;
            // Use a small tolerance beyond exact boundaries to account for
            // canvas-space rounding when calculating candidate rectangles.
            Vector2 clearance = pad + Vector2.one * (.05f * unit);
            foreach (var leaf in visible)
            {
                xChoices[n] = leaf.Anchor.x - half.x - clearance.x;
                yChoices[n++] = leaf.Anchor.y - half.y - clearance.y;
                xChoices[n] = leaf.Anchor.x + half.x + clearance.x;
                yChoices[n++] = leaf.Anchor.y + half.y + clearance.y;
            }
            foreach (var other in placed)
            {
                xChoices[n] = other.Bounds.xMin - half.x - clearance.x;
                yChoices[n++] = other.Bounds.yMin - half.y - clearance.y;
                xChoices[n] = other.Bounds.xMax + half.x + clearance.x;
                yChoices[n++] = other.Bounds.yMax + half.y + clearance.y;
            }
            float best = float.PositiveInfinity;
            for (int x = 0; x < n; x++)
            for (int y = 0; y < n; y++)
            {
                Vector2 center = new Vector2(Mathf.Clamp(xChoices[x],low.x,high.x), Mathf.Clamp(yChoices[y],low.y,high.y));
                var candidate = new Rect(center - half, size);
                Vector2 edge = Vector2.Max(candidate.min, Vector2.Min(anchor, candidate.max));
                float missingGap = Mathf.Max(0, 20 * unit - (edge - anchor).magnitude);
                float cost = (center - desired).sqrMagnitude + 4 * missingGap * missingGap;
                if (cost >= best) continue;
                var padded = new Rect(candidate.min - pad, candidate.size + 2 * pad);
                bool blocked = false;
                foreach (var other in placed)
                    if (padded.Overlaps(other.Bounds)) { blocked = true; break; }
                if (blocked) continue;
                foreach (var leaf in visible)
                    if (padded.Contains(leaf.Anchor)) { blocked = true; break; }
                if (blocked) continue;
                bounds = candidate;
                best = cost;
            }
            return best < float.PositiveInfinity;
        }

        static void LayoutCard(Callout card, Vector2 size, float unit)
        {
            if (card.MeasuredSize == size) return;
            card.MeasuredSize = size;
            bool compact = size.y < 53 * unit;
            float pad = (compact ? 3 : 6) * unit;
            float face = Mathf.Min((compact ? 17 : 28) * unit, size.y * .42f);
            float dateHeight = (compact ? 11 : 14) * unit;
            float moodHeight = (compact ? 15 : 20) * unit;
            float header = Mathf.Max(face, dateHeight + moodHeight);
            float headerLeft = -size.x * .5f + pad + face + 4 * unit;
            float headerWidth = Mathf.Max(1, size.x * .5f - pad - headerLeft);
            float headerTop = size.y * .5f - pad;
            Place(card.Face.rectTransform, new Rect(-size.x * .5f + pad, headerTop - face, face, face));
            card.Date.fontSize = (compact ? 8 : 10) * unit;
            Place(card.Date.rectTransform, new Rect(headerLeft, headerTop - dateHeight, headerWidth, dateHeight));
            card.Mood.fontSize = (compact ? 11 : 14) * unit;
            Place(card.Mood.rectTransform, new Rect(headerLeft, headerTop - dateHeight - moodHeight, headerWidth, moodHeight));
            float noteWidth = Mathf.Max(1, size.x - 2 * pad);
            float noteHeight = Mathf.Max(1, size.y - header - 2 * pad);
            Place(card.NoteViewport, new Rect(-size.x * .5f + pad, -size.y * .5f + pad, noteWidth, noteHeight));
            card.Note.fontSize = (compact ? 10 : 13) * unit;
            float textHeight = card.Note.GetPreferredValues(card.Note.text, noteWidth, float.PositiveInfinity).y;
            card.Note.rectTransform.sizeDelta = new Vector2(noteWidth, Mathf.Max(noteHeight, textHeight + 1));
            card.Scroll.enabled = card.NoteHit.raycastTarget = textHeight > noteHeight;
        }

        void PlaceShade()
        {
            Vector2 low = root.InverseTransformPoint(header.TransformPoint(header.rect.min));
            Vector2 high = root.InverseTransformPoint(header.TransformPoint(header.rect.max));
            Rect r = root.rect;
            Place(shade[0], Rect.MinMaxRect(r.xMin, high.y, r.xMax, r.yMax));
            Place(shade[1], Rect.MinMaxRect(r.xMin, r.yMin, r.xMax, low.y));
            Place(shade[2], Rect.MinMaxRect(r.xMin, low.y, low.x, high.y));
            Place(shade[3], Rect.MinMaxRect(high.x, low.y, r.xMax, high.y));
        }

        Vector2 ToLocal(Vector2 uv)
        {
            var r = image.rectTransform.rect;
            return root.InverseTransformPoint(image.rectTransform.TransformPoint(r.min + Vector2.Scale(uv, r.size)));
        }

        static RectTransform Node(Transform parent, string name)
        {
            var node = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)node.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            return rect;
        }

        static Image ImageNode(Transform parent, string name, Color color)
        {
            var image = Node(parent, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        static TMP_Text Label(Transform parent, string name, Color color)
        {
            var text = Node(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
            GardenTypography.ApplyBody(text);
            text.color = color;
            text.richText = false;
            text.raycastTarget = false;
            text.textWrappingMode = name == "Garden.MemoryNote" ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            text.overflowMode = name == "Garden.MemoryNote" ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
            text.alignment = name == "Garden.MemoryNote" ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
            return text;
        }

        static void Place(RectTransform rect, Rect bounds)
        {
            rect.sizeDelta = bounds.size;
            rect.anchoredPosition = bounds.center;
        }
    }
}
