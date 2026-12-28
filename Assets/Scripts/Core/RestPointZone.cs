using UnityEngine;

public class RestPointZone : MonoBehaviour, IRestPointProvider
{
    [Header("休息點設定")]
    [SerializeField] private bool isPlayerInside = false;
    [SerializeField] private bool restOnEnter = true;
    [SerializeField] private KeyCode restInteractKey = KeyCode.None; // 若設為 None 且 restOnEnter 為 true，進入即休息

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [SerializeField] private KeyCode testEquipKey = KeyCode.None; // 僅測試用：若想測試按鍵換裝可指定，預設 None
#endif

    public bool IsAtRestPoint => isPlayerInside;

    private PlayerController currentPlayer;
    private HealthSystem currentPlayerHealth;
    private bool hasRestedInCurrentVisit = false;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void Update()
    {
        if (!isPlayerInside || currentPlayer == null) return;

        if (restInteractKey != KeyCode.None && Input.GetKeyDown(restInteractKey))
        {
            TriggerRest(currentPlayer, forceRepeat: true);
        }

        if (testEquipKey != KeyCode.None && Input.GetKeyDown(testEquipKey))
        {
            if (currentPlayer.ActiveLoadout != null)
            {
                currentPlayer.TryEquipLoadout(currentPlayer.ActiveLoadout);
            }
        }
    }
#else
    private void Update()
    {
        if (!isPlayerInside || currentPlayer == null) return;

        if (restInteractKey != KeyCode.None && Input.GetKeyDown(restInteractKey))
        {
            TriggerRest(currentPlayer, forceRepeat: true);
        }
    }
#endif

    public void TriggerRest(PlayerController player, bool forceRepeat = false)
    {
        if (player == null) return;
        if (!forceRepeat && hasRestedInCurrentVisit) return;

        HealthSystem health = player.GetComponent<HealthSystem>() ?? player.GetComponentInChildren<HealthSystem>();
        if (health != null)
        {
            health.ResetAtRestPoint();
        }

        ResetAllCombatCooldowns(player);
        hasRestedInCurrentVisit = true;
        Tether.Core.RespawnFlow.RecordRestPoint(this);

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_RestPoint",
            "RestTriggered",
            $"Zone={gameObject.name},Player={player.name}"
        );
        Debug.Log($"<color=green>[RestPoint] 於休息點「{gameObject.name}」完成休息：血量、回復次數已補滿，所有冷卻已重置。</color>");
    }

    private void ResetAllCombatCooldowns(PlayerController player)
    {
        if (CooldownManager.Instance != null)
        {
            CooldownManager.Instance.ResetAllCooldowns();
        }

        SwitchManager switchManager = player.GetComponent<SwitchManager>()
            ?? player.GetComponentInChildren<SwitchManager>()
            ?? FindAnyObjectByType<SwitchManager>();
        switchManager?.ResetSwitchCooldown();

        PartnerController partner = player.GetComponentInChildren<PartnerController>()
            ?? FindAnyObjectByType<PartnerController>();
        partner?.ResetRecallEffectCooldown();
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        PlayerController player = other.GetComponent<PlayerController>() ?? other.GetComponentInParent<PlayerController>();
        if (player == null) return;

        bool wasInside = isPlayerInside && currentPlayer == player;
        currentPlayer = player;
        currentPlayerHealth = player.GetComponent<HealthSystem>() ?? player.GetComponentInChildren<HealthSystem>();
        isPlayerInside = true;
        player.SetRestPointState(true);

        if (!wasInside)
        {
            hasRestedInCurrentVisit = false;
            Debug.Log($"<color=green>[RestPoint] 進入休息點：{gameObject.name}（可更換屍鍛工具與追憶）</color>");
            if (restOnEnter && restInteractKey == KeyCode.None)
            {
                TriggerRest(player, forceRepeat: false);
            }
        }
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        PlayerController player = other.GetComponent<PlayerController>() ?? other.GetComponentInParent<PlayerController>();
        if (player == null) return;

        if (currentPlayer == player)
        {
            currentPlayer = null;
            currentPlayerHealth = null;
        }

        isPlayerInside = false;
        hasRestedInCurrentVisit = false;
        player.SetRestPointState(false);
        Debug.Log($"<color=yellow>[RestPoint] 離開休息點：{gameObject.name}（已鎖定配置更換）</color>");
    }
}