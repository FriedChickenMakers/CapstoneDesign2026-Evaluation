using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

namespace CapstoneDesign.Prototype
{
    // View-only orbit/zoom. Presses and wheel input must reach this garden surface,
    // so buttons over the image retain their own input and never initiate zoom.
    [DefaultExecutionOrder(-30), RequireComponent(typeof(RawImage))]
    public sealed class PrototypeIslandDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler,
        IPointerDownHandler, IPointerUpHandler, IScrollHandler
    {
        public Camera previewCamera;
        public PrototypeGardenPreviewLayout zoomLayout;
        // Optional runtime scheduler; keep this reusable prototype assembly
        // independent of the app/runtime assembly that owns the garden sky.
        public static Func<Camera, bool> DeferredRenderRequest { private get; set; }
        public Func<bool> InputBlocked {get;set;}
        public bool SmoothUserOrbit { get; set; }
        public Vector3 focus = new Vector3(0, .58f, 0);
        public const float DefaultDistance = 5.8f;
        public float distance = DefaultDistance;
        public Vector2 defaultAngles = new Vector2(-25, 28); // yaw, pitch
        public const float PitchLimit = 85;
        public Vector2 Angles { get; private set; }
        public bool IsDragging { get; private set; }
        public bool IsPinching { get; private set; }
        private bool initialized;
        private int pointerId;
        private Vector2 lastLocal;
        readonly Dictionary<int,Vector2> touches = new Dictionary<int,Vector2>();
        float pinchDistance;
        bool orbitNeedsBaseline;
        Vector2 presentedAngles;
        float targetYaw;
        bool orbitPending;

        private void OnEnable()
        {
            if(zoomLayout==null)zoomLayout=GetComponent<PrototypeGardenPreviewLayout>();
            if (!initialized) { Angles = defaultAngles; initialized = true; }
            presentedAngles = Angles;
            Apply(Angles);
        }
        private void OnDisable()
        {
            CancelInteraction();
            // Mission/result reuse this render texture, with their default composition.
            Apply(defaultAngles);
        }
        private void OnApplicationFocus(bool focused) { if (!focused) CancelInteraction(); }
        private void OnApplicationPause(bool paused) { if (paused) CancelInteraction(); }

        void Update()
        {
            if(InputBlocked?.Invoke()==true){CancelInteraction();return;}
            // The second finger can land on a UI control, whose pointer events do
            // not reach this image. Suspend orbit without treating that as a pinch.
            if(IsDragging && touches.Count<2 && ActiveTouchCount()>1)SuspendOrbit();
        }

        void LateUpdate()
        {
            if (!orbitPending) return;
            if (InputBlocked?.Invoke() == true) { StopOrbitAtPresentedPose(); return; }
            // Compose the final camera pose once per frame, before the preview
            // layout and its deferred renderer. Release settles the last input.
            var target = new Vector2(targetYaw, Angles.y);
            float weight = 1 - Mathf.Exp(-20 * Mathf.Min(Time.unscaledDeltaTime, .05f));
            var next = Vector2.Lerp(presentedAngles, target, weight);
            if ((next - target).sqrMagnitude < .0025f)
            {
                next = Angles;
                orbitPending = false;
            }
            if (next == presentedAngles) return;
            presentedAngles = next;
            Apply(presentedAngles);
        }

        void StopOrbitAtPresentedPose()
        {
            if (!orbitPending) return;
            orbitPending = false;
            presentedAngles.x = Mathf.Repeat(presentedAngles.x + 180, 360) - 180;
            Angles = presentedAngles;
        }

        void CancelInteraction()
        { IsDragging=false;IsPinching=false;orbitNeedsBaseline=false;touches.Clear();pinchDistance=0; StopOrbitAtPresentedPose(); }
        void SuspendOrbit()
        { IsDragging=false;orbitNeedsBaseline=true; StopOrbitAtPresentedPose(); }

        public void OnPointerDown(PointerEventData eventData)
        {
            if(!CanInteract(eventData) || !IsTouch(eventData) || !Contains(eventData,eventData.position)
                || !OwnsRaycast(eventData.pointerPressRaycast))return;
            if(touches.Count>0 && ActiveTouchCount()==1) CancelInteraction();
            touches[eventData.pointerId]=eventData.position;
            if(touches.Count>=2){SuspendOrbit();BeginPinch();}
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            bool wasPinching=IsPinching;
            touches.Remove(eventData.pointerId);
            if(touches.Count>=2){BeginPinch();return;}
            IsPinching=false;pinchDistance=0;
            if(wasPinching && touches.Count==1)
            {
                foreach(var touch in touches){pointerId=touch.Key;break;}
                // The first subsequent motion supplies a fresh orbit baseline.
                orbitNeedsBaseline=true;IsDragging=false;
            }
            else if(pointerId==eventData.pointerId)IsDragging=false;
        }

        void BeginPinch()
        {
            IsPinching=touches.Count==2 && ActiveTouchCount()<=2;
            pinchDistance=IsPinching?TouchDistance():0;
        }

        float TouchDistance()
        {
            Vector2 first=Vector2.zero;bool hasFirst=false;
            foreach(var touch in touches)
            {
                if(hasFirst)return Vector2.Distance(first,touch.Value);
                first=touch.Value;hasFirst=true;
            }
            return 0;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!isActiveAndEnabled || InputBlocked?.Invoke()==true || previewCamera == null || IsDragging
                || eventData.button != PointerEventData.InputButton.Left) return;
            if(!Contains(eventData,eventData.pressPosition) || !OwnsRaycast(eventData.pointerPressRaycast))return;
            pointerId=eventData.pointerId;
            if(touches.Count>=2 || ActiveTouchCount()>1){SuspendOrbit();return;}
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,
                orbitNeedsBaseline?eventData.position:eventData.pressPosition, eventData.pressEventCamera, out lastLocal)) return;
            pointerId = eventData.pointerId;
            IsDragging = true;orbitNeedsBaseline=false;
        }
        public void OnDrag(PointerEventData eventData)
        {
            if(!CanInteract(eventData))return;
            if(touches.ContainsKey(eventData.pointerId))touches[eventData.pointerId]=eventData.position;
            if(touches.Count>=2)
            {
                SuspendOrbit();
                if(touches.Count!=2 || ActiveTouchCount()>2){IsPinching=false;pinchDistance=0;return;}
                float separation=TouchDistance();
                if(!IsPinching){BeginPinch();return;}
                SetGestureZoom(ZoomFromPinch(CurrentZoom,pinchDistance,separation,MaximumZoomScale));
                pinchDistance=separation;return;
            }
            if(ActiveTouchCount()>1){SuspendOrbit();return;}
            if(pointerId!=eventData.pointerId)return;
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                eventData.pressEventCamera, out Vector2 local)) return;
            if(orbitNeedsBaseline){lastLocal=local;orbitNeedsBaseline=false;IsDragging=true;return;}
            if(!IsDragging)return;
            var delta = local - lastLocal;
            var size = rect.rect.size;
            lastLocal = local;
            if (size.x <= 0 || size.y <= 0 || delta == Vector2.zero) return;
            Angles = DragAngles(Angles, delta, size);
            if (SmoothUserOrbit && Application.isPlaying)
            {
                if (!orbitPending) targetYaw = presentedAngles.x;
                // Keep the requested direction across the ±180° representation seam.
                targetYaw += delta.x / size.x * 360;
                orbitPending = true;
            }
            else
            {
                presentedAngles = Angles;
                Apply(Angles);
            }
        }
        public void OnEndDrag(PointerEventData eventData)
        {
            if (pointerId == eventData.pointerId) IsDragging = false;
        }
        public void OnScroll(PointerEventData eventData)
        {
            if(!CanInteract(eventData) || !Contains(eventData,eventData.position) || !OwnsRaycast(eventData.pointerCurrentRaycast)
                || touches.Count>=2 || ActiveTouchCount()>1)return;
            float ticks=eventData.scrollDelta.y;
#if ENABLE_INPUT_SYSTEM
            if(EventSystem.current!=null && EventSystem.current.currentInputModule is InputSystemUIInputModule module
                && module.scrollDeltaPerTick>0)ticks/=module.scrollDeltaPerTick;
#endif
            SetGestureZoom(ZoomFromWheel(CurrentZoom,ticks,MaximumZoomScale));
        }

        float CurrentZoom
        {
            get
            {
                if(zoomLayout==null)zoomLayout=GetComponent<PrototypeGardenPreviewLayout>();
                return zoomLayout!=null?zoomLayout.Zoom:.85f;
            }
        }
        float MaximumZoomScale => zoomLayout != null ? zoomLayout.MaximumZoomScale : PrototypeGardenPreviewLayout.DefaultMaximumZoomScale;
        void SetGestureZoom(float value)
        {
            if(zoomLayout==null)zoomLayout=GetComponent<PrototypeGardenPreviewLayout>();
            if(zoomLayout==null || !zoomLayout.isActiveAndEnabled)return;
            zoomLayout.SetZoom(value);Apply(presentedAngles);
        }
        bool CanInteract(PointerEventData data)=>isActiveAndEnabled && previewCamera!=null && data!=null
            && InputBlocked?.Invoke()!=true && data.button==PointerEventData.InputButton.Left;
        bool Contains(PointerEventData data,Vector2 point)=>RectTransformUtility.RectangleContainsScreenPoint(
            (RectTransform)transform,point,data.pressEventCamera??data.enterEventCamera);
        bool OwnsRaycast(RaycastResult hit)=>hit.gameObject==null || hit.gameObject.GetComponentInParent<PrototypeIslandDrag>()==this;
        internal static bool IsTouch(PointerEventData data)
        {
#if ENABLE_INPUT_SYSTEM
            if(data is ExtendedPointerEventData extended)return extended.pointerType==UIPointerType.Touch;
#endif
            return data.pointerId>=0;
        }
        internal static int ActiveTouchCount()
        {
            int count=0;
#if ENABLE_INPUT_SYSTEM
            if(Touchscreen.current!=null)
            {
                foreach(var touch in Touchscreen.current.touches)if(touch.press.isPressed)count++;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            int legacy=0;
            for(int i=0;i<UnityEngine.Input.touchCount;i++)
            {
                var phase=UnityEngine.Input.GetTouch(i).phase;
                if(phase!=UnityEngine.TouchPhase.Ended && phase!=UnityEngine.TouchPhase.Canceled) legacy++;
            }
            count=Mathf.Max(count,legacy);
#endif
            return count;
        }
        public static float ZoomFromWheel(float current,float ticks,float maximumScale=PrototypeGardenPreviewLayout.DefaultMaximumZoomScale)
        {
            if(float.IsNaN(ticks) || float.IsInfinity(ticks))return current;
            float scale = PrototypeGardenPreviewLayout.ZoomScale(current, maximumScale);
            return PrototypeGardenPreviewLayout.ZoomForScale(scale * Mathf.Pow(1.18f,Mathf.Clamp(ticks,-12,12)), maximumScale);
        }
        public static float ZoomFromPinch(float current,float previousDistance,float currentDistance,float maximumScale=PrototypeGardenPreviewLayout.DefaultMaximumZoomScale)
        {
            if(previousDistance<=.001f || currentDistance<=.001f || float.IsNaN(previousDistance)
                || float.IsNaN(currentDistance) || float.IsInfinity(previousDistance) || float.IsInfinity(currentDistance))return current;
            float scale = PrototypeGardenPreviewLayout.ZoomScale(current, maximumScale);
            return PrototypeGardenPreviewLayout.ZoomForScale(scale * currentDistance / previousDistance, maximumScale);
        }
        public void SetFocus(Vector3 value)
        {
            focus = value;
            if (!initialized) { presentedAngles = Angles = defaultAngles; initialized = true; }
            Apply(presentedAngles, false);
        }
        public void ResetView()
        {
            initialized = true;
            CancelInteraction();
            Angles = presentedAngles = defaultAngles;
            Apply(defaultAngles);
        }
        public void RestoreAngles(Vector2 value)
        {
            initialized=true;CancelInteraction();Angles=presentedAngles=value;Apply(value);
        }
        public static Vector2 DragAngles(Vector2 angles, Vector2 delta, Vector2 size)
        {
            if (size.x <= 0 || size.y <= 0) return angles;
            return new Vector2(Mathf.Repeat(angles.x + delta.x / size.x * 360 + 180, 360) - 180,
                Mathf.Clamp(angles.y - delta.y / size.y * 180, -PitchLimit, PitchLimit));
        }
        private void Apply(Vector2 angles, bool render = true)
        {
            if (previewCamera == null) return;
            Quaternion rotation = Quaternion.Euler(angles.y, angles.x, 0);
            previewCamera.transform.SetPositionAndRotation(focus + rotation * (Vector3.back * distance), rotation);
            // The integrated home keeps its camera disabled between changes.
            if (render && Application.isPlaying && !previewCamera.enabled && previewCamera.gameObject.activeInHierarchy)
            {
                if (DeferredRenderRequest?.Invoke(previewCamera) != true)
                    previewCamera.Render();
            }
        }
    }
}
