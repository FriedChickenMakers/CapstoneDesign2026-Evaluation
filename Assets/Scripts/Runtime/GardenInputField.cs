using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    /// <summary>Preserves drafts and supports in-field caret placement on Android.</summary>
    public sealed class GardenInputField : InputField
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        bool usesHiddenNativeEditor;
        int openingCaret;
        string openingText;

        protected override void Awake()
        {
            base.Awake();
            usesHiddenNativeEditor = TouchScreenKeyboard.inputFieldAppearance == TouchScreenKeyboard.InputFieldAppearance.AlwaysHidden;
            if (usesHiddenNativeEditor) shouldHideMobileInput = true;
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            bool wasFocused = isFocused;
            base.OnPointerDown(eventData);
            if (!usesHiddenNativeEditor || eventData.button != PointerEventData.InputButton.Left ||
                !IsActive() || !IsInteractable() || textComponent == null) return;

            if (wasFocused)
            {
                if (eventData.used) PushPointerSelection();
            }
            else
            {
                openingCaret = CaretAtPointer(eventData);
                openingText = text;
            }
        }

        public override void OnDrag(PointerEventData eventData)
        {
            int previousFocus = caretSelectPositionInternal;
            base.OnDrag(eventData);
            if (usesHiddenNativeEditor && isFocused && caretSelectPositionInternal != previousFocus)
                PushPointerSelection();
        }

        public override void OnDeselect(BaseEventData eventData)
        {
            openingText = null;
            base.OnDeselect(eventData);
        }

        void PushPointerSelection()
        {
            openingText = null;
            int anchor = caretPositionInternal;
            int focus = caretSelectPositionInternal;
            TrySetKeyboardSelection(new RangeInt(Mathf.Min(anchor, focus), Mathf.Abs(anchor - focus)));
        }

        bool TrySetKeyboardSelection(RangeInt desired)
        {
            var keyboard = m_Keyboard;
            if (keyboard == null || keyboard.status != TouchScreenKeyboard.Status.Visible ||
                !keyboard.canSetSelection || keyboard.text != text || desired.end > text.Length) return false;

            RangeInt current = keyboard.canGetSelection ? keyboard.selection : new RangeInt(-1, 0);
            if (current.start != desired.start || current.length != desired.length)
                keyboard.selection = desired;
            return true;
        }
#endif

        internal RectTransform CreateTextContainer()
        {
            // Unity adds its caret before the text's siblings. Keep those siblings
            // in their own layer so the themed field surface cannot cover the caret.
            var content = (RectTransform)new GameObject("Input text", typeof(RectTransform)).transform;
            content.SetParent(transform, false);
            content.anchorMin = Vector2.zero;
            content.anchorMax = Vector2.one;
            content.offsetMin = content.offsetMax = Vector2.zero;
            return content;
        }

        int CaretAtPointer(PointerEventData eventData)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(textComponent.rectTransform,
                    eventData.position, eventData.pressEventCamera, out Vector2 localPoint)) return text.Length;
            return Mathf.Clamp(GetCharacterIndexFromPosition(localPoint) + m_DrawStart, 0, text.Length);
        }

        protected override void LateUpdate()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_Keyboard != null && m_Keyboard.status == TouchScreenKeyboard.Status.Canceled &&
                TryDismissCanceledKeyboard(TouchScreenKeyboard.Status.Canceled, m_Keyboard.text))
            {
                openingText = null;
                return;
            }

            // GameActivity always hides the native editor. Retain UGUI's in-field gestures and
            // caret rendering, but let its text poll read selection rather than set it every frame.
            // GameActivity restarts the IME on each setter, interrupting composition.
            bool readNativeSelection = usesHiddenNativeEditor && isFocused && m_Keyboard != null;
            if (readNativeSelection) shouldHideMobileInput = false;
            try { base.LateUpdate(); }
            finally { if (readNativeSelection) shouldHideMobileInput = true; }

            // Base activation defaults to the end. Preserve the first tap if no text has changed.
            if (openingText == null) return;
            if (!isFocused || openingText != text)
            {
                openingText = null;
                return;
            }
            if (TrySetKeyboardSelection(new RangeInt(openingCaret, 0)))
            {
                caretPositionInternal = caretSelectPositionInternal = openingCaret;
                openingText = null;
                UpdateLabel();
            }
#else
            base.LateUpdate();
#endif
        }

        // The native status/text boundary is explicit so it can be exercised
        // without a physical keyboard. Other platforms keep InputField's Escape behavior.
        public bool TryDismissCanceledKeyboard(TouchScreenKeyboard.Status status, string latestText)
        {
            if (!isFocused || status != TouchScreenKeyboard.Status.Canceled) return false;
            if (!readOnly) text = latestText ?? text;
            // Do this before InputField marks the edit canceled: its default
            // cancellation restores the pre-focus text before sending onEndEdit.
            DeactivateInputField();
            return true;
        }
    }
}
