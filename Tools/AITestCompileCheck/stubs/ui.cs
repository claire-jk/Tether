namespace Unity.VisualScripting { public class __Dummy {} }
namespace UnityEngine.UI {
 public class Graphic : UnityEngine.MonoBehaviour { public UnityEngine.Color color; public bool raycastTarget; public UnityEngine.RectTransform rectTransform => null; public UnityEngine.Material material; public void SetAllDirty(){} public void CrossFadeAlpha(float a,float d,bool i){} public void SetNativeSize(){} }
 public class MaskableGraphic : Graphic { public bool maskable; }
 public class Text : MaskableGraphic { public string text; public UnityEngine.Font font; public int fontSize; public UnityEngine.TextAnchor alignment; public UnityEngine.FontStyle fontStyle; public bool supportRichText; public UnityEngine.HorizontalWrapMode horizontalOverflow; public UnityEngine.VerticalWrapMode verticalOverflow; public bool resizeTextForBestFit; public int resizeTextMinSize; public int resizeTextMaxSize; public float lineSpacing; public float preferredWidth; public float preferredHeight; }
 public class Image : MaskableGraphic { public enum Type { Simple, Sliced, Tiled, Filled } public enum FillMethod { Horizontal, Vertical, Radial90, Radial180, Radial360 } public enum OriginHorizontal { Left, Right } public enum Origin360 { Bottom, Right, Top, Left } public enum Origin90 { BottomLeft } public UnityEngine.Sprite sprite; public Type type; public FillMethod fillMethod; public float fillAmount; public int fillOrigin; public bool fillClockwise; public bool preserveAspect; public bool fillCenter; public float pixelsPerUnitMultiplier; public UnityEngine.Sprite overrideSprite; }
 public class RawImage : MaskableGraphic { public UnityEngine.Texture texture; public UnityEngine.Rect uvRect; }
 public class Selectable : UnityEngine.MonoBehaviour { public bool interactable; public Graphic targetGraphic; public void Select(){} public Navigation navigation; public ColorBlock colors; public Transition transition; public enum Transition { None, ColorTint, SpriteSwap, Animation } }
 public struct Navigation { public Mode mode; public enum Mode { None, Horizontal, Vertical, Automatic, Explicit } public static Navigation defaultNavigation => default; }
 public struct ColorBlock { public UnityEngine.Color normalColor, highlightedColor, pressedColor, selectedColor, disabledColor; public float colorMultiplier, fadeDuration; public static ColorBlock defaultColorBlock => default; }
 public class Slider : Selectable { public float value, minValue, maxValue; public bool wholeNumbers; public Direction direction; public UnityEngine.RectTransform fillRect, handleRect; public SliderEvent onValueChanged = new SliderEvent(); public class SliderEvent : UnityEngine.Events.UnityEvent<float> {} public enum Direction { LeftToRight, RightToLeft, BottomToTop, TopToBottom } public void SetValueWithoutNotify(float v){} }
 public class Button : Selectable { public ButtonClickedEvent onClick = new ButtonClickedEvent(); public class ButtonClickedEvent : UnityEngine.Events.UnityEvent {} }
 public class Toggle : Selectable { public bool isOn; public ToggleEvent onValueChanged = new ToggleEvent(); public class ToggleEvent : UnityEngine.Events.UnityEvent<bool> {} public void SetIsOnWithoutNotify(bool v){} }
 public class Dropdown : Selectable { }
 public class Outline : UnityEngine.MonoBehaviour { public UnityEngine.Color effectColor; public UnityEngine.Vector2 effectDistance; public bool useGraphicAlpha; }
 public class Shadow : Outline {}
 public class LayoutElement : UnityEngine.MonoBehaviour { public float minWidth, minHeight, preferredWidth, preferredHeight, flexibleWidth, flexibleHeight; public bool ignoreLayout; }
 public class HorizontalOrVerticalLayoutGroup : UnityEngine.MonoBehaviour { public float spacing; public bool childForceExpandWidth, childForceExpandHeight, childControlWidth, childControlHeight, childScaleWidth, childScaleHeight; public UnityEngine.RectOffset padding; public UnityEngine.TextAnchor childAlignment; }
 public class HorizontalLayoutGroup : HorizontalOrVerticalLayoutGroup {} public class VerticalLayoutGroup : HorizontalOrVerticalLayoutGroup {}
 public class GridLayoutGroup : UnityEngine.MonoBehaviour { public UnityEngine.Vector2 cellSize, spacing; }
 public class ContentSizeFitter : UnityEngine.MonoBehaviour { public FitMode horizontalFit, verticalFit; public enum FitMode { Unconstrained, MinSize, PreferredSize } }
 public class CanvasScaler : UnityEngine.MonoBehaviour { public ScaleMode uiScaleMode; public UnityEngine.Vector2 referenceResolution; public float matchWidthOrHeight; public ScreenMatchMode screenMatchMode; public enum ScaleMode { ConstantPixelSize, ScaleWithScreenSize, ConstantPhysicalSize } public enum ScreenMatchMode { MatchWidthOrHeight, Expand, Shrink } }
 public class GraphicRaycaster : UnityEngine.MonoBehaviour {}
 public class Mask : UnityEngine.MonoBehaviour { public bool showMaskGraphic; } public class RectMask2D : UnityEngine.MonoBehaviour {}
 public class ScrollRect : UnityEngine.MonoBehaviour {}
 public static class LayoutRebuilder { public static void ForceRebuildLayoutImmediate(UnityEngine.RectTransform r){} }
}
namespace UnityEngine.EventSystems { public class EventSystem : UnityEngine.MonoBehaviour { public static EventSystem current; public void SetSelectedGameObject(UnityEngine.GameObject g){} } public class StandaloneInputModule : UnityEngine.MonoBehaviour {} }
