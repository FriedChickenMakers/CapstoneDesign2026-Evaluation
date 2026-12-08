using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // Give the camera target the remaining readable space, including safe-area
    // and save-error changes. The shared page still owns the footer and scrolling.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class MissionPhotoLayout : MonoBehaviour
    {
        public GardenPageLayout Page;
        public Text Status, Privacy;
        public RectTransform Reward, Photo, Prompt;
        public RawImage Preview;
        void OnEnable() { Canvas.preWillRenderCanvases += Refresh; }
        void OnDisable() { Canvas.preWillRenderCanvases -= Refresh; }

        public void Refresh()
        {
            if (Page == null || Reward == null || Photo == null || Status == null || Privacy == null) return;
            Page.Refresh();
            const float rewardHeight = 40, photoTop = rewardHeight + 6;
            FigmaMissionUi.SetRect(Reward, 73, 0, 244, rewardHeight);
            float statusHeight = Mathf.Max(24, Mathf.Ceil(Status.preferredHeight) + 4);
            float privacyHeight = Mathf.Max(36, Mathf.Ceil(Privacy.preferredHeight) + 4);
            float tailHeight = 12 + statusHeight + 8 + privacyHeight + 8;
            float photoHeight = Mathf.Max(180, Page.Viewport.rect.height - photoTop - tailHeight);
            FigmaMissionUi.SetRect(Photo, 24, photoTop, 342, photoHeight);
            if (Prompt != null) FigmaMissionUi.SetRect(Prompt, 16, (photoHeight - 86) * .5f, 310, 86);
            if (Preview != null && Preview.texture != null)
            {
                float scale = Mathf.Min(342f / Preview.texture.width, photoHeight / Preview.texture.height);
                float width = Preview.texture.width * scale, height = Preview.texture.height * scale;
                FigmaMissionUi.SetRect(Preview.rectTransform, (342 - width) * .5f, (photoHeight - height) * .5f, width, height);
            }
            float statusTop = photoTop + photoHeight + 12;
            FigmaMissionUi.SetRect(Status.rectTransform, 24, statusTop, 342, statusHeight);
            FigmaMissionUi.SetRect(Privacy.rectTransform, 24, statusTop + statusHeight + 8, 342, privacyHeight);
            Page.ContentHeight = photoTop + photoHeight + tailHeight;
            Page.Refresh();
        }
    }
}
