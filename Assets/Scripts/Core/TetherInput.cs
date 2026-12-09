using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 遊戲輸入的統一讀取入口（取代直接呼叫 UnityEngine.Input）。
///
/// 正式版：完全等同 UnityEngine.Input。
/// 開發版（Editor / Development Build）：在真實輸入之上疊加一層「虛擬輸入」，
/// 讓 AI 測試遊玩系統（Assets/Scripts/AITesting）能以和玩家相同的路徑按鍵、移動滑鼠，
/// 驅動 PlayerController / PlayerShooting 等真實邏輯，而不是繞過它們直接改狀態。
///
/// 依 00 總覽 0.6：虛擬輸入只在開發版編譯，正式版以編譯條件排除。
/// </summary>
public static class TetherInput
{
    // ── 按鍵 ───────────────────────────────────────────────

    public static bool GetKey(KeyCode key) => RealGetKey(key) || VirtualHeld(key);
    public static bool GetKeyDown(KeyCode key) => RealGetKeyDown(key) || VirtualDown(key);
    public static bool GetKeyUp(KeyCode key) => RealGetKeyUp(key) || VirtualUp(key);

    // ── 滑鼠按鍵（0=左鍵、1=右鍵、2=中鍵）──────────────────

    public static bool GetMouseButton(int button) => RealGetMouseButton(button) || VirtualHeld(MouseKey(button));
    public static bool GetMouseButtonDown(int button) => RealGetMouseButtonDown(button) || VirtualDown(MouseKey(button));
    public static bool GetMouseButtonUp(int button) => RealGetMouseButtonUp(button) || VirtualUp(MouseKey(button));

    // ── 軸與按鈕（Input Manager）────────────────────────────

    public static float GetAxisRaw(string axisName)
    {
        float real = RealGetAxisRaw(axisName);
        float virt = VirtualAxis(axisName);
        return Mathf.Clamp(real + virt, -1f, 1f);
    }

    public static float GetAxis(string axisName)
    {
        float real = RealGetAxis(axisName);
        float virt = VirtualAxis(axisName);
        return Mathf.Clamp(real + virt, -1f, 1f);
    }

    public static bool GetButton(string buttonName) => RealGetButton(buttonName) || VirtualButtonHeld(buttonName);
    public static bool GetButtonDown(string buttonName) => RealGetButtonDown(buttonName) || VirtualButtonDown(buttonName);
    public static bool GetButtonUp(string buttonName) => RealGetButtonUp(buttonName) || VirtualButtonUp(buttonName);

    // ── 滑鼠位置（螢幕座標）─────────────────────────────────

    public static Vector3 mousePosition
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Virtual.TryGetMouseScreenPosition(out Vector3 virtualScreenPos))
            {
                return virtualScreenPos;
            }
            if (Virtual.SuppressRealInput)
            {
                return Vector3.zero;
            }
#endif
            return Input.mousePosition;
        }
    }

    private static KeyCode MouseKey(int button)
    {
        switch (button)
        {
            case 0: return KeyCode.Mouse0;
            case 1: return KeyCode.Mouse1;
            case 2: return KeyCode.Mouse2;
            case 3: return KeyCode.Mouse3;
            case 4: return KeyCode.Mouse4;
            default: return KeyCode.None;
        }
    }

    // ── 真實輸入（AI 測試中可被抑制，避免人手誤觸影響結果）──

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private static bool RealAllowed => !Virtual.SuppressRealInput;
#else
    private const bool RealAllowed = true;
#endif

    private static bool RealGetKey(KeyCode key) => RealAllowed && Input.GetKey(key);
    private static bool RealGetKeyDown(KeyCode key) => RealAllowed && Input.GetKeyDown(key);
    private static bool RealGetKeyUp(KeyCode key) => RealAllowed && Input.GetKeyUp(key);
    private static bool RealGetMouseButton(int b) => RealAllowed && Input.GetMouseButton(b);
    private static bool RealGetMouseButtonDown(int b) => RealAllowed && Input.GetMouseButtonDown(b);
    private static bool RealGetMouseButtonUp(int b) => RealAllowed && Input.GetMouseButtonUp(b);
    private static float RealGetAxisRaw(string a) => RealAllowed ? Input.GetAxisRaw(a) : 0f;
    private static float RealGetAxis(string a) => RealAllowed ? Input.GetAxis(a) : 0f;
    private static bool RealGetButton(string b) => RealAllowed && Input.GetButton(b);
    private static bool RealGetButtonDown(string b) => RealAllowed && Input.GetButtonDown(b);
    private static bool RealGetButtonUp(string b) => RealAllowed && Input.GetButtonUp(b);

    // ── 虛擬輸入轉接 ───────────────────────────────────────

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private static bool VirtualHeld(KeyCode key) => Virtual.IsHeld(key);
    private static bool VirtualDown(KeyCode key) => Virtual.IsDown(key);
    private static bool VirtualUp(KeyCode key) => Virtual.IsUp(key);

    private static float VirtualAxis(string axisName)
    {
        if (!Virtual.Enabled) return 0f;
        switch (axisName)
        {
            case "Horizontal":
                return (Virtual.IsHeld(KeyCode.D) || Virtual.IsHeld(KeyCode.RightArrow) ? 1f : 0f)
                     - (Virtual.IsHeld(KeyCode.A) || Virtual.IsHeld(KeyCode.LeftArrow) ? 1f : 0f);
            case "Vertical":
                return (Virtual.IsHeld(KeyCode.W) || Virtual.IsHeld(KeyCode.UpArrow) ? 1f : 0f)
                     - (Virtual.IsHeld(KeyCode.S) || Virtual.IsHeld(KeyCode.DownArrow) ? 1f : 0f);
            default:
                return 0f;
        }
    }

    private static KeyCode ButtonKey(string buttonName)
    {
        switch (buttonName)
        {
            case "Jump": return KeyCode.Space;
            case "Fire1": return KeyCode.Mouse0;
            case "Fire2": return KeyCode.Mouse1;
            case "Cancel": return KeyCode.Escape;
            case "Submit": return KeyCode.Return;
            default: return KeyCode.None;
        }
    }

    private static bool VirtualButtonHeld(string b) => Virtual.IsHeld(ButtonKey(b));
    private static bool VirtualButtonDown(string b) => Virtual.IsDown(ButtonKey(b));
    private static bool VirtualButtonUp(string b) => Virtual.IsUp(ButtonKey(b));
#else
    private static bool VirtualHeld(KeyCode key) => false;
    private static bool VirtualDown(KeyCode key) => false;
    private static bool VirtualUp(KeyCode key) => false;
    private static float VirtualAxis(string axisName) => 0f;
    private static bool VirtualButtonHeld(string b) => false;
    private static bool VirtualButtonDown(string b) => false;
    private static bool VirtualButtonUp(string b) => false;
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// 開發版限定的虛擬輸入。按下／放開以「佇列」方式送入，
    /// 由 <see cref="TetherInputPump"/> 在每一幀最早的 Update 套用，
    /// 因此同一幀內所有腳本看到的 GetKeyDown / GetKeyUp 結果一致，
    /// 行為與 UnityEngine.Input 相同（按下只在一幀內為 true）。
    /// </summary>
    public static class Virtual
    {
        private struct PendingKeyEvent
        {
            public KeyCode Key;
            public bool Pressed;
        }

        private static readonly HashSet<KeyCode> held = new HashSet<KeyCode>();
        private static readonly Dictionary<KeyCode, int> downFrame = new Dictionary<KeyCode, int>();
        private static readonly Dictionary<KeyCode, int> upFrame = new Dictionary<KeyCode, int>();
        private static readonly List<PendingKeyEvent> pending = new List<PendingKeyEvent>();

        private static bool hasMouseWorldTarget;
        private static Vector2 mouseWorldTarget;
        private static Transform mouseTargetTransform;
        private static Vector2 mouseTargetOffset;

        /// <summary>虛擬輸入是否啟用（AI 測試執行時開啟）。</summary>
        public static bool Enabled { get; private set; }

        /// <summary>啟用時忽略真人輸入，確保 AI 測試結果可重現。</summary>
        public static bool SuppressRealInput { get; set; }

        /// <summary>最近一次套用的虛擬按鍵（供除錯面板顯示）。</summary>
        public static IReadOnlyCollection<KeyCode> HeldKeys => held;

        public static void Enable(bool suppressRealInput = true)
        {
            Enabled = true;
            SuppressRealInput = suppressRealInput;
            TetherInputPump.EnsureExists();
        }

        public static void Disable()
        {
            ResetAll();
            Enabled = false;
            SuppressRealInput = false;
        }

        /// <summary>清除所有虛擬按鍵與滑鼠覆寫（不觸發 KeyUp）。</summary>
        public static void ResetAll()
        {
            held.Clear();
            downFrame.Clear();
            upFrame.Clear();
            pending.Clear();
            ClearMouseTarget();
        }

        public static void Press(KeyCode key)
        {
            if (key == KeyCode.None) return;
            pending.Add(new PendingKeyEvent { Key = key, Pressed = true });
        }

        public static void Release(KeyCode key)
        {
            if (key == KeyCode.None) return;
            pending.Add(new PendingKeyEvent { Key = key, Pressed = false });
        }

        /// <summary>放開目前所有按住的虛擬按鍵（會產生 KeyUp）。</summary>
        public static void ReleaseAll()
        {
            foreach (KeyCode key in held)
            {
                pending.Add(new PendingKeyEvent { Key = key, Pressed = false });
            }
        }

        public static bool IsHeld(KeyCode key) => Enabled && key != KeyCode.None && held.Contains(key);

        public static bool IsDown(KeyCode key) =>
            Enabled && key != KeyCode.None && downFrame.TryGetValue(key, out int f) && f == Time.frameCount;

        public static bool IsUp(KeyCode key) =>
            Enabled && key != KeyCode.None && upFrame.TryGetValue(key, out int f) && f == Time.frameCount;

        /// <summary>讓虛擬游標固定指向一個世界座標。</summary>
        public static void SetMouseWorld(Vector2 worldPos)
        {
            hasMouseWorldTarget = true;
            mouseWorldTarget = worldPos;
            mouseTargetTransform = null;
        }

        /// <summary>讓虛擬游標持續追蹤一個物件（每次讀取時換算）。</summary>
        public static void SetMouseFollow(Transform target, Vector2 offset = default)
        {
            hasMouseWorldTarget = target != null;
            mouseTargetTransform = target;
            mouseTargetOffset = offset;
        }

        public static void ClearMouseTarget()
        {
            hasMouseWorldTarget = false;
            mouseTargetTransform = null;
        }

        public static bool TryGetMouseWorldPosition(out Vector2 worldPos)
        {
            worldPos = default;
            if (!Enabled || !hasMouseWorldTarget) return false;
            if (mouseTargetTransform != null)
            {
                worldPos = (Vector2)mouseTargetTransform.position + mouseTargetOffset;
                return true;
            }
            worldPos = mouseWorldTarget;
            return true;
        }

        public static bool TryGetMouseScreenPosition(out Vector3 screenPos)
        {
            screenPos = default;
            if (!TryGetMouseWorldPosition(out Vector2 world)) return false;
            Camera cam = Camera.main;
            if (cam == null) return false;
            screenPos = cam.WorldToScreenPoint(new Vector3(world.x, world.y, 0f));
            return true;
        }

        /// <summary>由 TetherInputPump 在每一幀開頭呼叫。</summary>
        internal static void ApplyPendingForThisFrame()
        {
            if (pending.Count == 0) return;
            int frame = Time.frameCount;
            for (int i = 0; i < pending.Count; i++)
            {
                PendingKeyEvent e = pending[i];
                if (e.Pressed)
                {
                    if (held.Add(e.Key))
                    {
                        downFrame[e.Key] = frame;
                    }
                }
                else if (held.Remove(e.Key))
                {
                    upFrame[e.Key] = frame;
                }
            }
            pending.Clear();
        }
    }
#endif
}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
/// <summary>
/// 在每一幀最早的時間點套用虛擬輸入佇列。執行順序設為極小值，
/// 確保早於 PlayerController、PlayerShooting 等所有讀取輸入的腳本。
/// </summary>
[DefaultExecutionOrder(-32000)]
public class TetherInputPump : MonoBehaviour
{
    private static TetherInputPump instance;

    public static void EnsureExists()
    {
        if (instance != null) return;
        GameObject go = new GameObject("[TetherInputPump]");
        go.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(go);
        instance = go.AddComponent<TetherInputPump>();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    private void Update()
    {
        TetherInput.Virtual.ApplyPendingForThisFrame();
    }
}
#endif
