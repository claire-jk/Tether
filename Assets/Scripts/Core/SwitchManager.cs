using UnityEngine;

// 定義雙機體狀態
public enum GameControlState
{
    Deployed,   // 放出狀態（遠程彈藥模式，夥伴獨立存在）
    Recalled    // 收回狀態（近戰體術模式，夥伴隱藏並提供二段跳）
}

public class SwitchManager : MonoBehaviour
{
    [Header("物件引用")]
    [Tooltip("請將 Hierarchy 中的 Partner 物件拖入此欄位")]
    [SerializeField] private GameObject partnerObject;

    [Header("狀態設定")]
    [Tooltip("當前機體狀態，預設開局為 Recalled (收回狀態)")]
    public GameControlState currentState = GameControlState.Recalled;

    [Header("冷卻與格擋參數")]
    [SerializeField] private float switchCooldown = 1.5f;       // 切換冷卻時間（秒）
    [SerializeField] private float parryWindowDuration = 0.3f;   // 企劃需求：0.3 秒精準 Parry 視窗

    private float nextSwitchTime = 0f;
    private float parryWindowTimer = 0f;

    // 外部程式存取：檢查當前是否處於完美格擋狀態
    public bool IsParryActive => parryWindowTimer > 0f;

    private void Awake()
    {
        currentState = GameControlState.Recalled;
    }

    private void Start()
    {
        if (partnerObject != null && currentState == GameControlState.Recalled)
        {
            partnerObject.SetActive(false);
        }
    }

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (parryWindowTimer > 0f)
        {
            parryWindowTimer -= Time.deltaTime;
        }

        // 偵測玩家按下 E 鍵進行機體狀態切換
        if (Input.GetKeyDown(KeyCode.E))
        {
            TrySwitchState(fromBuffer: false);
        }

        // 檢查是否有冷卻中保留的 E 切換指令，冷卻結束後自動執行
        TryConsumeBufferedSwitch();
    }

    private void TryConsumeBufferedSwitch()
    {
        if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.HasBufferedCommand) return;
        if (Time.time < nextSwitchTime) return;

        BufferedCommand buffered = CombatInputBuffer.Instance.CurrentBuffer;
        if (buffered.Type == CombatCommandType.SwitchE)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out _))
            {
                TrySwitchState(fromBuffer: true);
            }
        }
    }

    /// <summary>
    /// 嘗試執行狀態切換與冷卻檢查
    /// </summary>
    private void TrySwitchState(bool fromBuffer = false)
    {
        // 檢查冷卻時間
        if (Time.time < nextSwitchTime)
        {
            float remainingCD = nextSwitchTime - Time.time;

            // 若不是來自緩衝消耗，則存入冷卻中指令保留（0.15s）
            if (!fromBuffer)
            {
                CombatInputBuffer.Instance?.StoreBuffer(
                    new BufferedCommand(CombatCommandType.SwitchE, Time.time),
                    isCooldownBuffer: true
                );
            }

            Debug.Log($"<color=yellow>[System] 切換冷卻中！剩餘 {remainingCD:F1} 秒</color>");
            return;
        }

        // 發出 E 切換中斷通知（連段歸零、Q 讀條取消）
        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.SwitchE);

        PartnerController partnerCtrl = partnerObject != null ? partnerObject.GetComponent<PartnerController>() : null;

        if (currentState == GameControlState.Deployed)
        {
            currentState = GameControlState.Recalled;
            parryWindowTimer = parryWindowDuration;

            if (partnerCtrl != null)
            {
                partnerCtrl.TriggerParry();
            }

            Debug.Log("<color=cyan>[Switch] 收回夥伴！【UI 切換為主角血條 + 啟動 0.3s 完美格擋】</color>");
        }
        else
        {
            currentState = GameControlState.Deployed;
            Debug.Log("<color=green>[Switch] 放出夥伴！【UI 切換為夥伴血條 + 進入遠程輸出模式】</color>");
        }

        UpdatePartnerVisibility();
        nextSwitchTime = Time.time + switchCooldown;
    }

    private void UpdatePartnerVisibility()
    {
        if (partnerObject == null)
        {
            Debug.LogError("<color=red>[SwitchManager] 未設定 partnerObject！請在 Inspector 面板拖入 Partner 物件！</color>");
            return;
        }

        PartnerController partnerCtrl = partnerObject.GetComponent<PartnerController>();

        if (currentState == GameControlState.Deployed)
        {
            Transform playerTransform = GameObject.FindWithTag("Player")?.transform;
            if (playerTransform != null)
            {
                partnerObject.transform.position = playerTransform.position + new Vector3(-1.5f, 1f, 0f);
            }

            partnerObject.SetActive(true);
        }
        else
        {
            if (partnerCtrl != null && partnerObject.activeInHierarchy)
            {
                partnerCtrl.StartRecalling();
            }
            else
            {
                partnerObject.SetActive(false);
            }
        }
    }

    /// <summary>
    /// 切換 Recalled 與 Deployed 狀態（供外部被動觸發，例如停機時自動收回）
    /// </summary>
    public void ToggleState()
    {
        TrySwitchState(fromBuffer: false);
    }
}