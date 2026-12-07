using System;
using UnityEngine;

public struct HealRequest
{
    public float Amount;
    public string Source;
    public GameObject RequestedBy;

    public HealRequest(float amount, string source = "HealField", GameObject requestedBy = null)
    {
        Amount = amount;
        Source = string.IsNullOrWhiteSpace(source) ? "UnknownHeal" : source;
        RequestedBy = requestedBy;
    }
}

public struct HealResult
{
    public bool Accepted;
    public float RequestedAmount;
    public float ActualHealed;
    public float OverflowAmount;
    public float CurrentHealth;
    public float MaxHealth;
    public bool IsFullHealth;
}

public interface IHealReceiver
{
    bool CanReceiveHeal { get; }
    HealResult RequestHeal(HealRequest request);
}

/// <summary>
/// 死亡流程預留介面：供後續死亡結算、重生或關卡流程系統實作並掛載
/// </summary>
public interface IDeathHandler
{
    void OnEntityDeath(HealthSystem source);
}

public class HealthSystem : MonoBehaviour, IDamageable, IHealReceiver
{
    [Header("01 戰鬥基礎規則：血量與 Q 回復")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private int maxHealCharges = 3;
    [SerializeField][Range(0f, 1f)] private float healPercentOfMax = 0.4f;

    [Header("死亡流程預留（選填）")]
    [SerializeField] private MonoBehaviour deathHandlerBehaviour; // 未來可掛載實作 IDeathHandler 的元件

    private float currentHealth;
    private int currentHealCharges;
    private bool isDead;

    public float MaxHealth => maxHealth;
    public float CurrentHealth => currentHealth;
    public int MaxHealCharges => maxHealCharges;
    public int CurrentHealCharges => currentHealCharges;
    public bool IsDead => isDead;
    public bool IsAlive => !isDead && currentHealth > 0f;
    public bool CanReceiveHeal => !isDead;

    public event Action<float, float> OnHealthChanged;           // (current, max)
    public event Action<int, int> OnHealChargesChanged;          // (current, max)
    public event Action<HealResult, string> OnHealApplied;       // (result, source)
    public event Action OnDied;
    public event Action<HealthSystem> OnBeforeDeath;             // 死亡流程預留：死亡狀態確立前通知
    public event Action<HealthSystem> OnDeathHandled;            // 死亡流程預留：死亡事件與外部處理器通知後

    private void Awake()
    {
        currentHealth = maxHealth;
        currentHealCharges = maxHealCharges;
        isDead = false;
    }

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        TakeDamage(hitInfo.Damage);
    }

    public void TakeDamage(float amount)
    {
        if (isDead || amount <= 0f) return;

        float prevHealth = currentHealth;
        currentHealth = Mathf.Max(0f, currentHealth - amount);
        float actualDamage = Mathf.Max(0f, prevHealth - currentHealth);

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_Log",
            "TakeDamage",
            $"Target={gameObject.name},Damage={actualDamage:F1},CurrentHP={currentHealth:F1}/{maxHealth:F1}"
        );

        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        if (currentHealth <= 0f)
        {
            EnterDeathState();
        }
    }

    private void EnterDeathState()
    {
        if (isDead) return;

        OnBeforeDeath?.Invoke(this);
        isDead = true;

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_Log",
            "Death",
            $"Target={gameObject.name},FinalHP={currentHealth:F1}/{maxHealth:F1}"
        );

        OnDied?.Invoke();

        if (deathHandlerBehaviour is IDeathHandler handler)
        {
            handler.OnEntityDeath(this);
        }

        OnDeathHandled?.Invoke(this);
    }

    /// <summary>
    /// 死亡流程預留接口：外部流程系統可直接設定死亡旗標（若設為 true 且血量大於 0，會將血量歸零並觸發死亡通知）
    /// </summary>
    public void SetDeathState(bool dead)
    {
        if (dead)
        {
            currentHealth = 0f;
            OnHealthChanged?.Invoke(currentHealth, maxHealth);
            EnterDeathState();
        }
        else
        {
            isDead = false;
        }
    }

    /// <summary>
    /// 死亡流程預留接口：供後續復活流程呼叫，恢復指定比例血量並解除死亡狀態
    /// </summary>
    public void Revive(float healthRatio = 1f)
    {
        float clampedRatio = Mathf.Clamp01(healthRatio);
        isDead = false;
        currentHealth = Mathf.Max(1f, maxHealth * clampedRatio);
        OnHealthChanged?.Invoke(currentHealth, maxHealth);
    }

    /// <summary>
    /// 1.3 Q 回復：只要未死亡且仍有回復次數即可執行（滿血時照常讀條、扣次數、溢出無效）
    /// </summary>
    public bool CanHeal()
    {
        return !isDead && currentHealCharges > 0;
    }

    /// <summary>
    /// Q 讀條順利完成時呼叫：扣除 1 次回復次數並嘗試恢復百分比最大血量（溢出無效）
    /// </summary>
    public float CompleteHealCharge()
    {
        if (!CanHeal()) return 0f;

        currentHealCharges = Mathf.Max(0, currentHealCharges - 1);
        OnHealChargesChanged?.Invoke(currentHealCharges, maxHealCharges);

        float rawHealAmount = Mathf.Max(0f, maxHealth * healPercentOfMax);
        HealResult result = ApplyHealInternal(rawHealAmount, "HealQ");
        return result.ActualHealed;
    }

    /// <summary>
    /// 供醫療陣等外部系統呼叫的「回復請求」介面（不扣除 Q 回復次數，溢出無效）
    /// </summary>
    public HealResult RequestHeal(HealRequest request)
    {
        if (isDead || request.Amount <= 0f)
        {
            return new HealResult
            {
                Accepted = false,
                RequestedAmount = Mathf.Max(0f, request.Amount),
                ActualHealed = 0f,
                OverflowAmount = Mathf.Max(0f, request.Amount),
                CurrentHealth = currentHealth,
                MaxHealth = maxHealth,
                IsFullHealth = currentHealth >= maxHealth
            };
        }

        return ApplyHealInternal(request.Amount, request.Source);
    }

    private HealResult ApplyHealInternal(float amount, string source)
    {
        float clampedRequest = Mathf.Max(0f, amount);
        float prevHealth = currentHealth;
        float missingHealth = Mathf.Max(0f, maxHealth - prevHealth);
        float actualHealed = Mathf.Min(missingHealth, clampedRequest);
        float overflowAmount = Mathf.Max(0f, clampedRequest - actualHealed);

        if (actualHealed > 0f)
        {
            currentHealth = Mathf.Min(maxHealth, prevHealth + actualHealed);
            OnHealthChanged?.Invoke(currentHealth, maxHealth);
        }

        HealResult result = new HealResult
        {
            Accepted = true,
            RequestedAmount = clampedRequest,
            ActualHealed = actualHealed,
            OverflowAmount = overflowAmount,
            CurrentHealth = currentHealth,
            MaxHealth = maxHealth,
            IsFullHealth = currentHealth >= maxHealth
        };

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_Log",
            "UseHeal",
            $"Target={gameObject.name},Source={source},Requested={clampedRequest:F1}," +
            $"ActualHealed={actualHealed:F1},Overflow={overflowAmount:F1}," +
            $"CurrentHP={currentHealth:F1}/{maxHealth:F1},RemainingCharges={currentHealCharges}/{maxHealCharges}"
        );

        OnHealApplied?.Invoke(result, source);
        return result;
    }

    /// <summary>
    /// 回休息點重置：補滿血量、補滿回復次數、重置所有冷卻
    /// </summary>
    public void ResetAtRestPoint()
    {
        isDead = false;
        currentHealth = maxHealth;
        currentHealCharges = maxHealCharges;

        OnHealthChanged?.Invoke(currentHealth, maxHealth);
        OnHealChargesChanged?.Invoke(currentHealCharges, maxHealCharges);

        if (CooldownManager.Instance != null)
        {
            CooldownManager.Instance.ResetAllCooldowns();
        }

        Debug.Log("<color=cyan>[RestPoint] 已於休息點重置血量、Q 回復次數與所有技能冷卻！</color>");
    }
}