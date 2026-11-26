using System;
using UnityEngine;

public class HealthSystem : MonoBehaviour
{
    [Header("01 戰鬥基礎規則：血量與 Q 回復")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private int maxHealCharges = 3;
    [SerializeField][Range(0f, 1f)] private float healPercentOfMax = 0.4f;

    private float currentHealth;
    private int currentHealCharges;
    private bool isDead;

    public float MaxHealth => maxHealth;
    public float CurrentHealth => currentHealth;
    public int MaxHealCharges => maxHealCharges;
    public int CurrentHealCharges => currentHealCharges;
    public bool IsDead => isDead;

    public event Action<float, float> OnHealthChanged;           // (current, max)
    public event Action<int, int> OnHealChargesChanged;          // (current, max)
    public event Action OnDied;

    private void Awake()
    {
        currentHealth = maxHealth;
        currentHealCharges = maxHealCharges;
        isDead = false;
    }

    public void TakeDamage(float amount)
    {
        if (isDead || amount <= 0f) return;

        currentHealth = Mathf.Max(0f, currentHealth - amount);
        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        if (currentHealth <= 0f)
        {
            isDead = true;
            OnDied?.Invoke();
        }
    }

    public bool CanHeal()
    {
        return !isDead && currentHealCharges > 0 && currentHealth < maxHealth;
    }

    /// <summary>
    /// Q 讀條順利完成時呼叫：扣除 1 次並恢復 40% 最大血量
    /// </summary>
    public float CompleteHealCharge()
    {
        if (!CanHeal()) return 0f;

        currentHealCharges = Mathf.Max(0, currentHealCharges - 1);
        float healAmount = maxHealth * healPercentOfMax;
        float prevHealth = currentHealth;
        currentHealth = Mathf.Min(maxHealth, currentHealth + healAmount);

        OnHealChargesChanged?.Invoke(currentHealCharges, maxHealCharges);
        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        return currentHealth - prevHealth;
    }

    /// <summary>
    /// 回休息點重置：補滿血量、補滿 3 次回復次數、重置所有冷卻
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