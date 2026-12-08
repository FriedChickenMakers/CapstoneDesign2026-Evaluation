using CapstoneDesign.Prototype;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // A dedicated safe-area row, outside page content and navigation hit targets.
    [ExecuteAlways]
    public sealed class ParticipantCodeBadge : MonoBehaviour
    {
        const float BandHeight = 40;
        static ParticipantCodeBadge current;
        RectTransform row;
        Text label;
#if UNITY_EDITOR
        string previewCode;
        public void Preview(string code) { previewCode = ParticipantCodeStore.Valid(code) ? code : null; Apply(); }
#endif
        public static string DisplayCode
        {
            get
            {
                if (Application.isPlaying) return PersonalizationClient.Instance.ParticipantCode;
#if UNITY_EDITOR
                return current == null ? null : current.previewCode;
#else
                return null;
#endif
            }
        }
        public static void Ensure(Transform canvas)
        {
            var badge = canvas.GetComponent<ParticipantCodeBadge>() ?? canvas.gameObject.AddComponent<ParticipantCodeBadge>();
            current = badge;
            badge.Apply();
        }
        public static Rect ContentSafeArea(Rect safe, Vector2 canvas)
        {
            if (current == null || !current.isActiveAndEnabled) return safe;
            // RenderTexture previews can have a different aspect from Screen.
            // Convert a width-scaled row to the safe area's vertical coordinates.
            float ratio = canvas.y > 0 && Screen.width > 0 ? canvas.x * Screen.height / (canvas.y * Screen.width) : 1;
            float height = Mathf.Min(safe.height, safe.width * BandHeight / 720f * ratio);
            return new Rect(safe.x, safe.y + height, safe.width, safe.height - height);
        }
        void OnEnable() { current = this; PrototypePortraitLayout.SafeAreaAdjustment = ContentSafeArea; Canvas.preWillRenderCanvases += Apply; }
        void OnDisable() { Canvas.preWillRenderCanvases -= Apply; if (current == this) { current = null; PrototypePortraitLayout.SafeAreaAdjustment = null; } }
        void OnDestroy() { if (row != null) { if (Application.isPlaying) Destroy(row.gameObject); else DestroyImmediate(row.gameObject); } }
        void Update() => Apply();
        void Apply()
        {
            var canvas = transform as RectTransform;
            if (canvas == null || Screen.width <= 0 || Screen.height <= 0 || canvas.rect.width <= 0) return;
            if (row == null)
            {
                row = (RectTransform)GardenUi.Box(transform, "Participant code footer", 0, 0, 1, 1,
                    new Color32(239, 238, 222, 255)).transform;
                row.GetComponent<Image>().raycastTarget = false;
                var layer = row.gameObject.AddComponent<Canvas>();
                layer.overrideSorting = true; layer.sortingOrder = 6000;
                label = GardenUi.Label(row, "", 0, 0, 1, 1, 24);
                label.name = "Participant code";
                label.fontSize = 24; label.alignment = TextAnchor.MiddleCenter;
                label.color = new Color32(71, 87, 72, 255); label.raycastTarget = false;
            }
            Rect safe = AndroidSystemBarSafeArea.Current();
            var units = new Vector2(canvas.rect.width / Screen.width, canvas.rect.height / Screen.height);
            float scale = safe.width * units.x / 720f;
            if (scale <= 0) return;
            row.anchorMin = row.anchorMax = row.pivot = new Vector2(.5f, .5f);
            row.sizeDelta = new Vector2(720, BandHeight);
            row.localScale = Vector3.one * scale;
            row.anchoredPosition = Vector2.Scale(new Vector2(safe.center.x - Screen.width * .5f,
                safe.yMin - Screen.height * .5f), units) + Vector2.up * BandHeight * scale * .5f;
            string code = DisplayCode;
            string text = ParticipantCodeStore.Valid(code) ? "참여코드 · " + code : "참여코드 · 연결 대기";
            if (label.text != text) label.text = text;
        }
    }
}
