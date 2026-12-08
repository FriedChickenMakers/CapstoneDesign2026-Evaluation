using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections.Generic;
using UnityEngine.EventSystems;

namespace CapstoneDesign.Prototype
{
    // Fit the island between UI surfaces; the integrated home can extend its sky
    // beyond that composition area to every edge of the canvas.
    [ExecuteAlways, DefaultExecutionOrder(-20), RequireComponent(typeof(RawImage))]
    public sealed class PrototypeGardenPreviewLayout : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
    {
        public RectTransform upperBoundary, lowerBoundary;
        public PrototypeIslandDrag orbit;
        public Transform gardenRoot;
        // The integrated home replaces these serialized assets at runtime. The
        // standalone prototype still measures all its stages for stable framing.
        [System.NonSerialized] public Transform excludedBoundsRoot;
        public float horizontalPadding = 8;
        public float boundaryGap = 12;
        [Range(0, .2f)] public float edgeMargin = .02f;
        // Only distributes unused vertical space; the complete fitted envelope
        // still stays between the UI boundaries at the overview zoom.
        [Range(0, 1)] public float compositionAnchorY = .5f;
        private bool boundsReady;
        private Vector3 measuredFocus;
        private Transform measuredRoot;
        private float horizontalRadius, radius;
        readonly List<Vector3> compositionCorners = new List<Vector3>();
        private float framingSin = float.NaN, framingCos, framingYaw;
        private float framingBottom, framingTop, orbitBottom, orbitTop;
        private bool fullScreen;
        private RawImage image;
        private Canvas backgroundCanvas;
        private RenderTexture ownedTexture, originalTexture;
        public bool IsFullScreen => fullScreen;
        public bool IsSubjectFocused { get; private set; }
        public float Zoom { get; private set; } = .85f;
        public const float DefaultMaximumZoomScale = 2.25f;
        public float MaximumZoomScale => fullScreen ? 3.5f : DefaultMaximumZoomScale;
        private Transform subject, subjectBase;
        private Vector3 overviewFocus;
        private bool hasOverviewFocus;
        readonly PrototypeTapGesture memoTap=new PrototypeTapGesture();
        public Func<Ray,string> MemoRayPicker {get;set;}
        public Func<Vector2,Camera,string> MemoScreenPicker {get;set;}
        public Func<bool> MemoPickingAllowed {get;set;}
        public Func<bool> InputBlocked {get;set;}
        public event Action<string> MemoClicked;

        // View-only state: switching/zooming never changes a saved plant recipe.
        public void SetSubject(Transform plant, Transform planter)
        {
            if (subject == plant && subjectBase == planter) return;
            subject = plant; subjectBase = planter;
            if (!hasOverviewFocus && orbit != null) { overviewFocus = orbit.focus; hasOverviewFocus = true; }
            RecalculateBounds();
        }

        public void SetSubjectFocus(bool focused)
        {
            if (IsSubjectFocused == focused) return;
            IsSubjectFocused = focused;
            RecalculateBounds();
            Apply();
        }

        public void SetZoom(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            Zoom = Mathf.Clamp01(value);
            Apply();
        }
        public static float ZoomScale(float value, float maximumScale = DefaultMaximumZoomScale)
        {
            if(float.IsNaN(value) || float.IsInfinity(value))return 1;
            value=Mathf.Clamp01(value);
            return value<=.85f?Mathf.Lerp(.5f,1,value/.85f):Mathf.Lerp(1,maximumScale,(value-.85f)/.15f);
        }
        public static float ZoomForScale(float scale, float maximumScale = DefaultMaximumZoomScale)
        {
            if(float.IsNaN(scale) || float.IsInfinity(scale))return .85f;
            return scale<=1?Mathf.Clamp01((scale-.5f)/.5f)*.85f:
                .85f+Mathf.Clamp01((scale-1)/(maximumScale-1))*.15f;
        }
        public Rect VisibleAreaInViewport { get; private set; } = new Rect(0, 0, 1, 1);

        private void OnEnable()
        {
            boundsReady = false;
            Apply();
        }
        // SRP can rebuild canvases inside Camera.Render. Camera projection and
        // target textures must never change in preWillRenderCanvases callbacks.
        // Run before the sky's LateUpdate; it owns the periodic render request.
        private void LateUpdate() {memoTap.Poll();if(InputBlocked?.Invoke()==true)memoTap.Cancel();Apply();}
        private void OnValidate() => boundsReady = false;
        private void OnDisable()=>memoTap.Clear();
        private void OnApplicationFocus(bool focused){if(!focused)memoTap.Clear();}
        private void OnApplicationPause(bool paused){if(paused)memoTap.Clear();}

        bool CanPick=>isActiveAndEnabled && gameObject.activeInHierarchy && InputBlocked?.Invoke()!=true
            && (MemoRayPicker!=null || MemoScreenPicker!=null) && MemoPickingAllowed?.Invoke()==true
            && orbit!=null && orbit.enabled && orbit.previewCamera!=null;
        bool OwnsSurface(RaycastResult hit)=>hit.gameObject==null || hit.gameObject==gameObject;
        bool Inside(PointerEventData data)
        {
            if(image==null)image=GetComponent<RawImage>();
            return data!=null && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform,data.position,data.pressEventCamera)
                && image.Raycast(data.position,data.pressEventCamera);
        }
        public void OnPointerDown(PointerEventData data)
        {if(CanPick && data!=null && OwnsSurface(data.pointerPressRaycast) && Inside(data))memoTap.Down(data);}
        public void OnPointerUp(PointerEventData data)
        {
            bool tap=memoTap.Up(data);
            if(tap && CanPick && OwnsSurface(data.pointerCurrentRaycast) && Inside(data)
                && TryPickMemo(data.position,data.pressEventCamera,out var id))MemoClicked?.Invoke(id);
        }
        public void OnBeginDrag(PointerEventData data)=>memoTap.Cancel();
        public void OnDrag(PointerEventData data)=>memoTap.Cancel();
        public void OnEndDrag(PointerEventData data)=>memoTap.Cancel();
        public void OnScroll(PointerEventData data)=>memoTap.Cancel();

        public bool TryPickMemo(Vector2 screenPoint,Camera eventCamera,out string memoId)
        {
            memoId=null;
            if(!CanPick || !RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,screenPoint,eventCamera,out var local))return false;
            var rect=((RectTransform)transform).rect;
            if(!rect.Contains(local) || rect.width<=0 || rect.height<=0)return false;
            if(image==null)image=GetComponent<RawImage>();
            if(!image.Raycast(screenPoint,eventCamera))return false;
            if(MemoScreenPicker!=null)
            {
                memoId=MemoScreenPicker(screenPoint,eventCamera);
                return !string.IsNullOrEmpty(memoId);
            }
            var uv=image.uvRect;
            var point=new Vector2(uv.x+(local.x-rect.xMin)/rect.width*uv.width,uv.y+(local.y-rect.yMin)/rect.height*uv.height);
            if(point.x<0 || point.x>1 || point.y<0 || point.y>1)return false;
            // ViewportPointToRay respects the home's shifted projection matrix.
            var ray=orbit.previewCamera.ViewportPointToRay(point);
            memoId=MemoRayPicker(ray);
            return !string.IsNullOrEmpty(memoId);
        }

        public void UseFullScreenBackground(Canvas canvas)
        {
            if (fullScreen || canvas == null) return;
            fullScreen = true;
            backgroundCanvas = canvas;
            image = GetComponent<RawImage>();
            if (orbit != null && orbit.previewCamera != null) originalTexture = orbit.previewCamera.targetTexture;
            transform.SetParent(canvas.transform, false);
            // The original paper backdrop remains underneath this home-only sky.
            transform.SetSiblingIndex(1);
            var rounded = GetComponent<PrototypeRoundedPreview>();
            if (rounded != null) rounded.enabled = false;
            image.raycastTarget = true;
            horizontalPadding = 48;
            boundaryGap = 28;
            Apply();
        }

        public void UseCardSurface()
        {
            if (fullScreen) return;
            horizontalPadding = 48;
            boundaryGap = 24;
            if (GetComponent<PrototypeRoundedPreview>() == null) gameObject.AddComponent<PrototypeRoundedPreview>();
            Apply();
        }

        public void Apply()
        {
            if (upperBoundary == null || lowerBoundary == null || orbit == null || gardenRoot == null) return;
            var rect = (RectTransform)transform;
            var parent = rect.parent as RectTransform;
            if (parent == null) return;
            float upper = parent.InverseTransformPoint(upperBoundary.TransformPoint(new Vector3(0, upperBoundary.rect.yMin, 0))).y;
            float lower = parent.InverseTransformPoint(lowerBoundary.TransformPoint(new Vector3(0, lowerBoundary.rect.yMax, 0))).y;
            float unitScale = Mathf.Abs(parent.InverseTransformVector(upperBoundary.TransformVector(Vector3.right)).x);
            if (!TryGetArea(parent.rect, upper, lower, horizontalPadding * (fullScreen ? unitScale : 1),
                boundaryGap * (fullScreen ? unitScale : 1), out Rect area)) return;
            Rect display = fullScreen ? parent.rect : area;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            var position = display.center - parent.rect.center;
            if (rect.anchoredPosition != position) rect.anchoredPosition = position;
            if (rect.sizeDelta != display.size) rect.sizeDelta = display.size;

            // Only the visible preview controls the shared camera/texture.
            if (!isActiveAndEnabled || orbit.previewCamera == null || !orbit.previewCamera.orthographic) return;
            if (!boundsReady || measuredRoot != gardenRoot || measuredFocus != orbit.focus) RecalculateBounds();
            if (!boundsReady) return;
            float aspect = display.width / display.height;
            if (!TryGetComposition(display, area, horizontalRadius, radius, edgeMargin,
                out float size, out Vector2 projectionCenter)) return;
            if(fullScreen && compositionCorners.Count>0)
            {
                MeasureVerticalFraming();
                float pixelsPerUnit=display.height/(2*size);
                float padding=area.height*Mathf.Clamp(edgeMargin,0,.2f);
                float minFocus=area.yMin+padding-orbitBottom*pixelsPerUnit;
                float maxFocus=area.yMax-padding-orbitTop*pixelsPerUnit;
                float preferred=Mathf.Lerp(area.yMin+padding-framingBottom*pixelsPerUnit,
                    area.yMax-padding-framingTop*pixelsPerUnit,compositionAnchorY);
                // When the swept island is taller than the viewport, split the excess
                // evenly. Both paths meet at the same focus as the interval collapses.
                float focusPixel=minFocus<=maxFocus ? Mathf.Clamp(preferred,minFocus,maxFocus) : (minFocus+maxFocus)*.5f;
                projectionCenter.y=(display.center.y-focusPixel)/pixelsPerUnit;
            }
            // .85 is the original complete-garden composition. Gestures can
            // zoom out to half scale or move closer for details without changing
            // the stored plant, camera orbit or the initial fit.
            float zoomScale=ZoomScale(Zoom, MaximumZoomScale);
            size/=zoomScale;projectionCenter/=zoomScale;
            VisibleAreaInViewport = new Rect((area.xMin - display.xMin) / display.width,
                (area.yMin - display.yMin) / display.height, area.width / display.width, area.height / display.height);
            var camera = orbit.previewCamera;
            // The RT is shared; override projection aspect to match the final UI rectangle.
            // This compensates the RawImage stretch without resizing/allocating a texture each frame.
            if (Mathf.Abs(camera.aspect - aspect) > .00001f) camera.aspect = aspect;
            if (Mathf.Abs(camera.orthographicSize - size) > .00001f) camera.orthographicSize = size;
            if (fullScreen)
            {
                var projection = Matrix4x4.Ortho(-size * aspect + projectionCenter.x, size * aspect + projectionCenter.x,
                    -size + projectionCenter.y, size + projectionCenter.y, camera.nearClipPlane, camera.farClipPlane);
                if (camera.projectionMatrix != projection) camera.projectionMatrix = projection;
                // In Play mode the scheduler prepares the target only when it can render.
                if (!Application.isPlaying) TryPrepareRenderTarget(camera);
            }
        }

        public bool TryPrepareRenderTarget(Camera camera)
        {
            if (camera == null) return false;
            var target = camera.targetTexture;
            // A standalone preview or another view borrowing the camera owns its target.
            if (!fullScreen || !isActiveAndEnabled || orbit == null || camera != orbit.previewCamera
                || (target != null && target != (ownedTexture != null ? ownedTexture : originalTexture)))
                return EnsureRenderTargetCreated(target);

            if (backgroundCanvas == null) return false;
            var pixels = backgroundCanvas.pixelRect.size;
            if (!(pixels.x > 1f && pixels.y > 1f) || float.IsInfinity(pixels.x) || float.IsInfinity(pixels.y)) return false;
            float scale = Mathf.Min(1f, 1600f / Mathf.Max(pixels.x, pixels.y));
            int width = Mathf.RoundToInt(pixels.x * scale);
            int height = Mathf.RoundToInt(pixels.y * scale);
            if (width <= 1 || height <= 1) return false;

            if (ownedTexture == null || ownedTexture.width != width || ownedTexture.height != height)
            {
                // Keep the current image bound until its HDR replacement has GPU storage.
                RenderTexture replacement;
                try
                {
                    replacement = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf)
                        { name = "Home background", antiAliasing = 1 };
                }
                catch (UnityException) { return target != null && target.IsCreated(); }
                if (!EnsureRenderTargetCreated(replacement))
                {
                    DestroyTexture(replacement);
                    return target != null && target.IsCreated();
                }
                var previous = ownedTexture;
                ownedTexture = replacement;
                camera.targetTexture = replacement;
                image.texture = replacement;
                if (previous != null) DestroyTexture(previous);
                return true;
            }

            // Android can discard GPU storage while the managed object and dimensions survive.
            if (!EnsureRenderTargetCreated(ownedTexture)) return false;
            if (target != ownedTexture) camera.targetTexture = ownedTexture;
            if (image.texture != ownedTexture) image.texture = ownedTexture;
            return true;
        }

        public static bool EnsureRenderTargetCreated(RenderTexture texture)
        {
            if (texture == null) return false;
            try { return texture.IsCreated() || texture.Create(); }
            catch (UnityException) { return false; }
        }

        static void DestroyTexture(RenderTexture texture)
        {
            // Destroy at the end of the frame instead of releasing the GPU surface inline.
            if (Application.isPlaying) Destroy(texture); else DestroyImmediate(texture);
        }

        void OnDestroy()
        {
            if (ownedTexture == null) return;
            if (orbit != null && orbit.previewCamera != null && orbit.previewCamera.targetTexture == ownedTexture)
            { orbit.previewCamera.targetTexture = originalTexture; orbit.previewCamera.ResetProjectionMatrix(); }
            if (image != null && image.texture == ownedTexture) image.texture = originalTexture;
            DestroyTexture(ownedTexture);
        }

        public void RecalculateBounds()
        {
            boundsReady = false;
            framingSin = float.NaN;
            horizontalRadius = radius = 0;
            compositionCorners.Clear();
            if (gardenRoot == null || orbit == null) return;
            if (subject != null && IsSubjectFocused)
            {
                // A minimum envelope keeps the seed/sprout recognizably small
                // instead of magnifying it to the size of a mature flower.
                var seedBase = subject.position;
                var bounds = new Bounds(seedBase + Vector3.up * .35f, new Vector3(.60f, .80f, .60f));
                Encapsulate(subject, ref bounds);
                if (subjectBase != null) Encapsulate(subjectBase, ref bounds);
                orbit.SetFocus(bounds.center);
                Measure(subject);
                if (subjectBase != null) Measure(subjectBase);
                horizontalRadius = Mathf.Max(horizontalRadius, .32f);
                radius = Mathf.Max(radius, .48f);
            }
            else
            {
                if (subject != null && hasOverviewFocus) orbit.SetFocus(overviewFocus);
                Measure(gardenRoot);
            }
            measuredRoot = gardenRoot; measuredFocus = orbit.focus;
            boundsReady = radius > 0;
        }

        void MeasureVerticalFraming()
        {
            var camera = orbit.previewCamera.transform;
            float sin = -camera.forward.y;
            float cos = camera.up.y;
            float yaw = orbit.defaultAngles.x;
            if (Mathf.Abs(sin - framingSin) < .00001f && Mathf.Abs(cos - framingCos) < .00001f
                && yaw == framingYaw) return;
            framingSin = sin; framingCos = cos; framingYaw = yaw;
            // Keep the default bearing's composition at this pitch, clamped to
            // the envelope swept through every yaw. The camera's focus no
            // longer bobs when a different decoration becomes the upper edge.
            var referenceUp = Quaternion.Euler(0, yaw, 0) * new Vector3(0, cos, sin);
            framingBottom = orbitBottom = float.PositiveInfinity;
            framingTop = orbitTop = float.NegativeInfinity;
            foreach (var corner in compositionCorners)
            {
                var delta = corner - orbit.focus;
                float referenceHeight = Vector3.Dot(delta, referenceUp);
                framingBottom = Mathf.Min(framingBottom, referenceHeight);
                framingTop = Mathf.Max(framingTop, referenceHeight);
                float horizontal = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z) * Mathf.Abs(sin);
                float vertical = delta.y * cos;
                orbitBottom = Mathf.Min(orbitBottom, vertical - horizontal);
                orbitTop = Mathf.Max(orbitTop, vertical + horizontal);
            }
        }

        static void Encapsulate(Transform root, ref Bounds bounds)
        {
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null)
                    foreach (var vertex in filter.sharedMesh.vertices)
                        bounds.Encapsulate(filter.transform.TransformPoint(vertex));
        }

        void Measure(Transform root)
        {
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (excludedBoundsRoot != null && filter.transform.IsChildOf(excludedBoundsRoot)) continue;
                if (filter.sharedMesh == null) continue;
                var bounds=filter.sharedMesh.bounds;
                for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
                    compositionCorners.Add(filter.transform.TransformPoint(bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,z))));
                foreach (var vertex in filter.sharedMesh.vertices)
                {
                    var delta = filter.transform.TransformPoint(vertex) - orbit.focus;
                    horizontalRadius = Mathf.Max(horizontalRadius, new Vector2(delta.x, delta.z).magnitude);
                    radius = Mathf.Max(radius, delta.magnitude);
                }
            }
        }

        public static bool TryGetArea(Rect parent, float upper, float lower, float padding, float gap, out Rect area)
        {
            padding = Mathf.Max(0, padding); gap = Mathf.Max(0, gap);
            area = Rect.MinMaxRect(parent.xMin + padding, Mathf.Max(parent.yMin, lower + gap),
                parent.xMax - padding, Mathf.Min(parent.yMax, upper - gap));
            return area.width > 0 && area.height > 0;
        }

        public static bool TryGetSize(float aspect, float horizontalRadius, float radius, float margin, out float size)
        {
            size = 0;
            if (!(aspect > 0 && horizontalRadius > 0 && radius > 0) || !float.IsFinite(aspect) || !float.IsFinite(margin))
                return false;
            // Yaw changes camera right in XZ only; pitch does not change it. The full radius
            // bounds camera up at every pitch. Use both bounds without unnecessary square padding.
            float fitted = Mathf.Max(radius, horizontalRadius / aspect) / (1 - 2 * Mathf.Clamp(margin, 0, .2f));
            if (!float.IsFinite(fitted)) return false;
            size = fitted;
            return true;
        }

        public static bool TryGetComposition(Rect display, Rect visible, float horizontalRadius, float radius,
            float margin, out float size, out Vector2 projectionCenter)
        {
            size = 0; projectionCenter = Vector2.zero;
            if (display.width <= 0 || display.height <= 0 || visible.width <= 0 || visible.height <= 0
                || !TryGetSize(visible.width / visible.height, horizontalRadius, radius, margin, out float fitted)) return false;
            float scaled = fitted * (display.height / visible.height);
            var center = (display.center - visible.center) * (2 * scaled / display.height);
            if (!(scaled > 0) || !float.IsFinite(scaled) || !float.IsFinite(center.x) || !float.IsFinite(center.y))
                return false;
            size = scaled;
            projectionCenter = center;
            return true;
        }
    }
    // Shared tap discrimination for the garden and saved-photo surfaces. Once a
    // gesture becomes drag/pinch/scroll it cannot turn into a tap on finger-up.
    public sealed class PrototypeTapGesture
    {
        sealed class Press {public Vector2 Start;public bool Cancelled;}
        readonly Dictionary<int,Press> presses=new Dictionary<int,Press>();
        public void Down(PointerEventData data)
        {
            if(data==null || data.button!=PointerEventData.InputButton.Left)return;
            int active=PrototypeIslandDrag.ActiveTouchCount();
            // The input module can discard its pointers without sending Up. A new
            // sole physical touch starts a fresh gesture, regardless of recycled IDs.
            if(active==1 && PrototypeIslandDrag.IsTouch(data)) presses.Clear();
            else presses.Remove(data.pointerId);
            bool multiple=presses.Count>0 || active>1;if(multiple)Cancel();
            presses[data.pointerId]=new Press {Start=data.position,Cancelled=multiple};
        }
        public void Move(PointerEventData data)
        {
            if(data==null || !presses.TryGetValue(data.pointerId,out var press))return;
            float threshold=EventSystem.current==null?10:Mathf.Max(1,EventSystem.current.pixelDragThreshold);
            if((data.position-press.Start).sqrMagnitude>threshold*threshold)press.Cancelled=true;
            Poll();
        }
        public bool Up(PointerEventData data)
        {
            Move(data);
            if(data==null || !presses.TryGetValue(data.pointerId,out var press))return false;
            presses.Remove(data.pointerId);return !press.Cancelled && data.button==PointerEventData.InputButton.Left;
        }
        public static bool IsOnlyActiveTouch(PointerEventData data)
            =>data!=null && PrototypeIslandDrag.IsTouch(data) && PrototypeIslandDrag.ActiveTouchCount()==1;
        public void Poll(){if(PrototypeIslandDrag.ActiveTouchCount()>1)Cancel();}
        public void Cancel(){foreach(var press in presses.Values)press.Cancelled=true;}
        public void Clear()=>presses.Clear();

    }
}
