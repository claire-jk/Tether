using System;
using System.Collections;
using UnityEngine;

public enum GameControlState
{
    Deployed,   // 放出狀態（夥伴球飛出與展開、遠程/協同模式）
    Recalled    // 收回狀態（關閉諾拉獨立 Hitbox 不消失、操控交接至諾拉）
}

public class SwitchManager : MonoBehaviour
{
    [Header("物件引用")]
    [Tooltip("請將 Hierarchy 中的 Partner 物件拖入此欄位")]
    [SerializeField] private GameObject partnerObject;
    [Tooltip("可選：指定 PlayerController；若留空會自動尋找")]
    [SerializeField] private PlayerController playerController;

    [Header("狀態設定")]
    [Tooltip("當前機體狀態，預設開局為 Recalled (收回狀態)")]
    public GameControlState currentState = GameControlState.Recalled;

    [Header("冷卻與硬直參數")]
    [SerializeField] private float switchCooldown = 1.5f;       // 共用切換冷卻時間（秒）
    [SerializeField] private float switchStunDuration = 0.1f;   // 切換硬直時間（0.1s）

    [Header("放出（夥伴球）時間參數")]
    [SerializeField] private float deployFlySpeed = 25f;         // 夥伴球飛行速度（25 unit/s）
    [SerializeField] private float deployFlyDuration = 0.5f;     // 夥伴球飛行時間（0.5s）
    [SerializeField] private float deployExpandDelay = 0.5f;     // 展開延遲時間（0.5s）

    private const string SwitchCooldownKey = "Switch_E";

    private float switchStunTimer = 0f;
    private bool hasDeployedInAir = false;
    private bool isHarpoonLocked = false;
    private Coroutine switchSequenceCoroutine;

    public event Action OnPartnerDeployedStarted;
    public event Action OnPartnerDeployedExpanded;
    public event Action OnPartnerRecalled;
    public event Action<Transform> OnPartnerRecalledWithTarget;
    public event Action<GameObject, Vector2> OnWeakPointBroken;

    public bool IsHarpoonLocked => isHarpoonLocked;
    public bool IsSwitchStunned => switchStunTimer > 0f;
    public bool IsPlayerStunned => playerController != null && playerController.IsStunned;
    public bool IsPlayerHitStunned => playerController != null && (playerController.IsHitStunned || playerController.IsStunned);
    public bool IsSwitchOnCooldown => CooldownManager.Instance != null
        && CooldownManager.Instance.IsOnCooldown(SwitchCooldownKey);
    public float SwitchCooldownRemaining => CooldownManager.Instance != null
        ? CooldownManager.Instance.GetRemainingCooldown(SwitchCooldownKey)
        : 0f;
    public bool HasDeployedInAir => hasDeployedInAir;
    public float DeployFlySpeed => deployFlySpeed;
    public float DeployFlyDuration => deployFlyDuration;
    public float DeployExpandDelay => deployExpandDelay;

    private void Awake()
    {
        currentState = GameControlState.Recalled;
        hasDeployedInAir = false;
        isHarpoonLocked = false;

        if (playerController == null)
        {
            playerController = GetComponent<PlayerController>();
            if (playerController == null) playerController = GetComponentInParent<PlayerController>();
            if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        }
    }

    private void Start()
    {
        if (partnerObject != null && currentState == GameControlState.Recalled)
        {
            PartnerController partnerCtrl = partnerObject.GetComponent<PartnerController>();
            if (partnerCtrl != null)
            {
                partnerCtrl.EnterRecalledState(immediate: true);
            }
            else
            {
                partnerObject.SetActive(false);
            }
        }
    }

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (switchStunTimer > 0f)
        {
            switchStunTimer -= Time.deltaTime;
        }
    }

    public void SetHarpoonLock(bool locked)
    {
        if (isHarpoonLocked == locked) return;
        isHarpoonLocked = locked;
        Debug.Log($"<color=yellow>[Switch] 死亡之勾拉扯／暈眩鎖定：{(locked ? "啟用（禁止 E 切換）" : "解除")}</color>");
    }

    public void NotifyLandedOnGround()
    {
        if (hasDeployedInAir)
        {
            hasDeployedInAir = false;
        }
    }

    public void ResetSwitchCooldown()
    {
        CooldownManager.Instance?.StartCooldown(SwitchCooldownKey, 0f);
    }

    private bool CanDeployNow()
    {
        if (currentState == GameControlState.Deployed) return true;
        if (playerController != null && !playerController.IsGrounded && hasDeployedInAir)
        {
            Debug.Log("<color=yellow>[Switch/2.1] 本次滯空已執行過放出，需落地後才能再次於空中放出！</color>");
            return false;
        }
        return true;
    }

    private void LogSwitchBlockedOnCooldown(string source)
    {
        float remainingCD = SwitchCooldownRemaining;
        string detail = $"Source={source},CurrentState={currentState},RemainingCooldown={remainingCD:F2}s";
        DevToolsGMAndCsvLogger.Instance?.LogEvent("02_Switch", "SwitchBlockedOnCooldown", detail);
        Debug.Log($"<color=yellow>[System] 切換冷卻中！剩餘 {remainingCD:F1} 秒</color>");
    }

    public bool ExecuteSwitchCommand()
    {
        if (isHarpoonLocked)
        {
            Debug.Log("<color=yellow>[System] 死亡之勾拉扯或暈眩中，禁止執行 E 切換！</color>");
            return false;
        }

        if (IsPlayerStunned)
        {
            Debug.Log("<color=yellow>[System] 暈眩中，禁止執行 E 切換！</color>");
            return false;
        }

        if (IsPlayerHitStunned)
        {
            Debug.Log("<color=yellow>[System] 受擊硬直中，無法執行 E 切換！</color>");
            return false;
        }

        if (IsSwitchOnCooldown)
        {
            LogSwitchBlockedOnCooldown("ExecuteSwitchCommand_E");
            return false;
        }

        if (!CanDeployNow())
        {
            return false;
        }

        TrySwitchState("ExecuteSwitchCommand_E");
        return true;
    }

    private void TrySwitchState(string triggerSource = "ToggleState")
    {
        if (isHarpoonLocked)
        {
            Debug.Log("<color=yellow>[System] 死亡之勾拉扯或暈眩中，禁止執行狀態切換！</color>");
            return;
        }

        if (IsPlayerStunned)
        {
            Debug.Log("<color=yellow>[System] 暈眩中，禁止執行狀態切換！</color>");
            return;
        }

        if (IsPlayerHitStunned)
        {
            Debug.Log("<color=yellow>[System] 受擊硬直中，無法執行狀態切換！</color>");
            return;
        }

        if (IsSwitchOnCooldown)
        {
            LogSwitchBlockedOnCooldown(triggerSource);
            return;
        }

        if (!CanDeployNow())
        {
            return;
        }

        GameControlState previousState = currentState;

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.SwitchE);

        switchStunTimer = Mathf.Max(switchStunTimer, switchStunDuration);
        CooldownManager.Instance?.StartCooldown(SwitchCooldownKey, switchCooldown);

        if (switchSequenceCoroutine != null)
        {
            StopCoroutine(switchSequenceCoroutine);
            switchSequenceCoroutine = null;
        }

        PartnerController partnerCtrl = partnerObject != null ? partnerObject.GetComponent<PartnerController>() : null;

        if (currentState == GameControlState.Deployed)
        {
            currentState = GameControlState.Recalled;
            Transform targetBeforeRecall = partnerCtrl != null ? partnerCtrl.CurrentTarget : null;

            if (partnerCtrl != null)
            {
                partnerCtrl.PrepareRecallTarget(targetBeforeRecall);
                partnerCtrl.StartRecalling();
            }

            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "02_Switch",
                "ModeSwitched",
                $"From={previousState},To={currentState},Source={triggerSource},RecallTarget={(targetBeforeRecall != null ? targetBeforeRecall.name : "None")}"
            );

            OnPartnerRecalledWithTarget?.Invoke(targetBeforeRecall);
            OnPartnerRecalled?.Invoke();
            Debug.Log("<color=cyan>[Switch] 執行收回！立即結算追擊、關閉諾拉獨立 Hitbox（不消失）並切換操控至諾拉</color>");
        }
        else
        {
            currentState = GameControlState.Deployed;
            if (playerController != null && !playerController.IsGrounded)
            {
                hasDeployedInAir = true;
            }

            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "02_Switch",
                "ModeSwitched",
                $"From={previousState},To={currentState},Source={triggerSource},AirDeployed={hasDeployedInAir}"
            );

            switchSequenceCoroutine = StartCoroutine(DeploySequenceRoutine(partnerCtrl));
            Debug.Log("<color=green>[Switch] 執行放出！夥伴球以 25 unit/s 飛出 0.5s，隨後展開延遲 0.5s</color>");
        }
    }

    private IEnumerator DeploySequenceRoutine(PartnerController partnerCtrl)
    {
        OnPartnerDeployedStarted?.Invoke();

        if (partnerObject != null)
        {
            if (!partnerObject.activeSelf)
            {
                partnerObject.SetActive(true);
            }

            if (partnerCtrl != null)
            {
                partnerCtrl.BeginDeployedBallFlight(deployFlySpeed, deployFlyDuration);
            }
        }

        float flyTimer = 0f;
        while (flyTimer < deployFlyDuration)
        {
            if (currentState != GameControlState.Deployed) yield break;
            if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.IsGamePaused())
            {
                flyTimer += Time.deltaTime;
            }
            yield return null;
        }

        float expandTimer = 0f;
        while (expandTimer < deployExpandDelay)
        {
            if (currentState != GameControlState.Deployed) yield break;
            if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.IsGamePaused())
            {
                expandTimer += Time.deltaTime;
            }
            yield return null;
        }

        if (currentState == GameControlState.Deployed && partnerCtrl != null)
        {
            partnerCtrl.CompleteDeployExpansion();
        }

        OnPartnerDeployedExpanded?.Invoke();
        switchSequenceCoroutine = null;
    }

    public void NotifyWeakPointBroken(GameObject target, Vector2 hitPoint)
    {
        string targetName = target != null ? target.name : "None";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "02_Switch",
            "WeakPointBroken",
            $"Target={targetName},HitPos=({hitPoint.x:F2};{hitPoint.y:F2}),State={currentState}"
        );

        OnWeakPointBroken?.Invoke(target, hitPoint);
        Debug.Log($"<color=magenta>[Switch/WeakPoint] 觸發弱點破壞事件！目標：{targetName}</color>");
    }

    public void ToggleState()
    {
        TrySwitchState("ToggleState");
    }
}