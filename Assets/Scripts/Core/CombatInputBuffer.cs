using System;
using System.Collections.Generic;
using UnityEngine;

public enum CombatCommandType
{
    None = 0,
    HealQ = 1,          // Q 回復
    LeftClick = 2,      // 滑鼠左鍵
    RightClick = 3,     // 滑鼠右鍵
    FormationR = 4,     // R 陣勢彈
    SwitchE = 5,        // E 模式切換
    Jump = 6,           // 跳躍
    Dash = 7            // 滑步 / 衝刺
}

public enum InterruptCause
{
    Move,
    Jump,
    Dash,
    HealQ,
    SwitchE,
    FormationR,
    RightClick,
    LeftClick,
    TakeDamage
}

public struct BufferedCommand
{
    public CombatCommandType Type;
    public float Timestamp;
    public Vector2 MoveInput;
    public bool IsChargedDash;

    public BufferedCommand(CombatCommandType type, float timestamp, Vector2 moveInput = default, bool isChargedDash = false)
    {
        Type = type;
        Timestamp = timestamp;
        MoveInput = moveInput;
        IsChargedDash = isChargedDash;
    }
}

public class CombatInputBuffer : MonoBehaviour
{
    public static CombatInputBuffer Instance { get; private set; }

    [Header("00 總覽：輸入緩衝設定")]
    [SerializeField] private float preInputDuration = 0.15f;        // 預輸入時間（預設 0.15 秒）
    [SerializeField] private float cooldownBufferDuration = 0.15f;  // 冷卻中指令保留時間（預設 0.15 秒）
    [SerializeField] private float postSwitchBlockDuration = 0.15f; // 切模式後防連發/誤觸窗口（預設 0.15 秒）

    [Header("防禦模式左鍵解鎖狀態（上挑 / 下壓）")]
    [Tooltip("若專案有外部解鎖系統，可透過 SetDefensiveAerialAttackUnlocked 同步；未同步時預設為 false")]
    [SerializeField] private bool isDefensiveAerialAttackUnlocked = false;

    [Header("外部暫停狀態（若遊戲有暫停旗標可同步）")]
    [SerializeField] private bool isExternalPaused = false;

    // 同時只保留最新的一個指令
    private BufferedCommand currentBuffer;
    private float bufferExpireTime = -999f;
    private float lastModeSwitchTime = -999f;
    private GameControlState lastObservedState = GameControlState.Recalled;

    // 滑步/衝刺位移中受擊後，等位移結束再進入受擊硬直
    private bool pendingHitStunAfterDash = false;
    private float pendingHitStunDuration = 0f;

    // 行動中斷事件（供連段計數歸零、Q 讀條取消等訂閱）
    public event Action<InterruptCause> OnActionInterrupted;
    // 當位移結束且有待處理的受擊硬直時觸發
    public event Action<float> OnPendingHitStunReady;

    public bool HasBufferedCommand => currentBuffer.Type != CombatCommandType.None && Time.time <= bufferExpireTime;
    public BufferedCommand CurrentBuffer => HasBufferedCommand ? currentBuffer : default;
    public float PreInputDuration => preInputDuration;
    public float CooldownBufferDuration => cooldownBufferDuration;
    public bool IsDefensiveAerialAttackUnlocked => isDefensiveAerialAttackUnlocked;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        SwitchManager sw = FindAnyObjectByType<SwitchManager>();
        if (sw != null)
        {
            lastObservedState = sw.currentState;
        }
    }

    private void Update()
    {
        SyncModeSwitchState();

        // 過期自動清除
        if (currentBuffer.Type != CombatCommandType.None && Time.time > bufferExpireTime)
        {
            ClearBuffer();
        }
    }

    public void SetDefensiveAerialAttackUnlocked(bool unlocked)
    {
        isDefensiveAerialAttackUnlocked = unlocked;
        if (!unlocked && currentBuffer.Type == CombatCommandType.LeftClick)
        {
            GameControlState state = GetCurrentControlState();
            if (!IsCommandAvailableInMode(CombatCommandType.LeftClick, state, isDefensiveAerialAttackUnlocked))
            {
                ClearBuffer();
            }
        }
    }

    public void SetPaused(bool paused)
    {
        isExternalPaused = paused;
        if (paused)
        {
            // 暫停期間不保留預輸入
            ClearBuffer();
        }
    }

    public bool IsGamePaused()
    {
        return isExternalPaused || Mathf.Approximately(Time.timeScale, 0f);
    }

    private GameControlState GetCurrentControlState()
    {
        SwitchManager sw = FindAnyObjectByType<SwitchManager>();
        return sw != null ? sw.currentState : lastObservedState;
    }

    private void SyncModeSwitchState()
    {
        GameControlState currentState = GetCurrentControlState();
        if (currentState != lastObservedState)
        {
            lastObservedState = currentState;
            lastModeSwitchTime = Time.time;

            // 切換模式時清除可能殘留的攻擊指令緩衝，避免切回攻擊模式瞬間多射出一發
            if (currentBuffer.Type == CombatCommandType.LeftClick ||
                currentBuffer.Type == CombatCommandType.RightClick ||
                currentBuffer.Type == CombatCommandType.FormationR ||
                !IsCommandAvailableInMode(currentBuffer.Type, currentState, isDefensiveAerialAttackUnlocked))
            {
                ClearBuffer();
            }
        }
    }

    /// <summary>
    /// 取得指令優先級：
    /// 跳躍、滑步/衝刺 (3) > E 切換 (2) > R、右鍵、左鍵 (1) > Q (0)
    /// </summary>
    public static int GetCommandPriority(CombatCommandType type)
    {
        switch (type)
        {
            case CombatCommandType.Jump:
            case CombatCommandType.Dash:
                return 3;
            case CombatCommandType.SwitchE:
                return 2;
            case CombatCommandType.FormationR:
            case CombatCommandType.RightClick:
            case CombatCommandType.LeftClick:
                return 1;
            case CombatCommandType.HealQ:
                return 0;
            default:
                return -1;
        }
    }

    /// <summary>
    /// 判斷指令在目前模式下是否可用（不可用直接忽略，不進預輸入）
    /// </summary>
    public static bool IsCommandAvailableInMode(CombatCommandType type, GameControlState state)
    {
        bool unlocked = Instance != null && Instance.isDefensiveAerialAttackUnlocked;
        return IsCommandAvailableInMode(type, state, unlocked);
    }

    public static bool IsCommandAvailableInMode(CombatCommandType type, GameControlState state, bool defensiveAerialUnlocked)
    {
        if (type == CombatCommandType.None)
        {
            return false;
        }

        if (state == GameControlState.Deployed)
        {
            // 攻擊模式（放出）：所有表列按鍵皆可用
            return true;
        }

        // 防禦模式（收回）：右鍵、R 不可用；左鍵僅在已解鎖上挑／下壓時可用
        if (type == CombatCommandType.RightClick || type == CombatCommandType.FormationR)
        {
            return false;
        }

        if (type == CombatCommandType.LeftClick && !defensiveAerialUnlocked)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 規格：僅滑步/衝刺（Dash）與 E 切換（SwitchE）允許在冷卻中保留
    /// </summary>
    public static bool CanRetainDuringCooldown(CombatCommandType type)
    {
        return type == CombatCommandType.Dash || type == CombatCommandType.SwitchE;
    }

    /// <summary>
    /// 同一幀收到多個指令時的處理：
    /// 依優先級排序，回傳最高優先級指令供立即執行；其餘中優先級最高者保留為預輸入。
    /// </summary>
    public BufferedCommand SubmitFrameCommands(List<BufferedCommand> frameCommands, GameControlState currentState)
    {
        if (IsGamePaused() || frameCommands == null || frameCommands.Count == 0)
        {
            return default;
        }

        SyncModeSwitchState();

        // 過濾掉當前模式不可用的指令
        List<BufferedCommand> validCommands = new List<BufferedCommand>();
        for (int i = 0; i < frameCommands.Count; i++)
        {
            if (IsCommandAvailableInMode(frameCommands[i].Type, currentState, isDefensiveAerialAttackUnlocked))
            {
                validCommands.Add(frameCommands[i]);
            }
        }

        if (validCommands.Count == 0)
        {
            return default;
        }

        // 依優先級由高到低排序（同優先級則後進者優先）
        validCommands.Sort((a, b) =>
        {
            int prioCompare = GetCommandPriority(b.Type).CompareTo(GetCommandPriority(a.Type));
            if (prioCompare != 0) return prioCompare;
            return b.Timestamp.CompareTo(a.Timestamp);
        });

        BufferedCommand topCommand = validCommands[0];

        // 若有次高優先級指令，保留為最新預輸入
        if (validCommands.Count > 1)
        {
            StoreBuffer(validCommands[1], isCooldownBuffer: false);
        }

        return topCommand;
    }

    /// <summary>
    /// 單一指令因「行動中」或「冷卻中」未能立即執行時，存入緩衝（只保留最新一個）
    /// </summary>
    public void StoreBuffer(BufferedCommand cmd, bool isCooldownBuffer)
    {
        if (IsGamePaused() || cmd.Type == CombatCommandType.None) return;

        SyncModeSwitchState();
        GameControlState currentState = GetCurrentControlState();

        if (!IsCommandAvailableInMode(cmd.Type, currentState, isDefensiveAerialAttackUnlocked))
        {
            return;
        }

        if (isCooldownBuffer && !CanRetainDuringCooldown(cmd.Type))
        {
            return;
        }

        // 剛切換模式 0.15s 內若收到非移動/跳躍/滑步的高風險射擊/攻擊指令，避免切回瞬間誤存造成連發
        if (currentState == GameControlState.Deployed &&
            Time.time - lastModeSwitchTime <= postSwitchBlockDuration &&
            (cmd.Type == CombatCommandType.LeftClick || cmd.Type == CombatCommandType.RightClick || cmd.Type == CombatCommandType.FormationR))
        {
            return;
        }

        float duration = isCooldownBuffer ? cooldownBufferDuration : preInputDuration;
        currentBuffer = cmd;
        bufferExpireTime = Time.time + duration;
    }

    /// <summary>
    /// 嘗試取出並消耗目前有效的緩衝指令
    /// </summary>
    public bool TryConsumeBuffer(out BufferedCommand cmd)
    {
        SyncModeSwitchState();
        GameControlState currentState = GetCurrentControlState();

        if (!IsGamePaused() && HasBufferedCommand &&
            IsCommandAvailableInMode(currentBuffer.Type, currentState, isDefensiveAerialAttackUnlocked))
        {
            cmd = currentBuffer;
            ClearBuffer();
            return true;
        }

        if (currentBuffer.Type != CombatCommandType.None &&
            !IsCommandAvailableInMode(currentBuffer.Type, currentState, isDefensiveAerialAttackUnlocked))
        {
            ClearBuffer();
        }

        cmd = default;
        return false;
    }

    public void ClearBuffer()
    {
        currentBuffer = default;
        bufferExpireTime = -999f;
    }

    /// <summary>
    /// 發出行動中斷通知
    /// </summary>
    public void NotifyInterrupt(InterruptCause cause)
    {
        OnActionInterrupted?.Invoke(cause);
    }

    /// <summary>
    /// 記錄滑步/衝刺期間受擊的硬直，等位移結束再觸發
    /// </summary>
    public void RegisterHitDuringDash(float hitStunDuration)
    {
        pendingHitStunAfterDash = true;
        pendingHitStunDuration = Mathf.Max(pendingHitStunDuration, hitStunDuration);
    }

    /// <summary>
    /// 滑步/衝刺位移結束時呼叫，若有延遲硬直則在此刻開始
    /// </summary>
    public void NotifyDashFinished()
    {
        if (pendingHitStunAfterDash)
        {
            float duration = pendingHitStunDuration;
            pendingHitStunAfterDash = false;
            pendingHitStunDuration = 0f;
            OnPendingHitStunReady?.Invoke(duration);
        }
    }
}