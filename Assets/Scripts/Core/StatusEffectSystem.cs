using System;
using System.Collections.Generic;
using UnityEngine;

public enum StatusEffectType
{
    MourningMark // 報喪彈（每層每秒 20 傷、上限 5 層、持續 25s、疊層刷新）
}

[Serializable]
public class ActiveStatusEffect
{
    public StatusEffectType Type;
    public string Source;
    public int Stacks;
    public float RemainingDuration;
    public float TickInterval;
    public float TickTimer;
    public float DamagePerStackPerTick;
}

public class StatusEffectSystem : MonoBehaviour
{
    [Header("報喪彈預設參數（01 狀態效果）")]
    [SerializeField] private int mourningMaxStacks = 5;
    [SerializeField] private float mourningDuration = 25f;
    [SerializeField] private float mourningTickInterval = 1f;
    [SerializeField] private float mourningDamagePerStackPerSecond = 20f;

    private readonly List<ActiveStatusEffect> activeEffects = new List<ActiveStatusEffect>();

    public IReadOnlyList<ActiveStatusEffect> ActiveEffects => activeEffects;

    // 造成狀態效果傷害時觸發（參數：傷害量、效果類型、來源）
    public event Action<float, StatusEffectType, string> OnStatusDamageTick;

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (activeEffects.Count == 0) return;

        for (int i = activeEffects.Count - 1; i >= 0; i--)
        {
            ActiveStatusEffect effect = activeEffects[i];

            // 1. 剩餘時間倒數
            effect.RemainingDuration -= Time.deltaTime;
            if (effect.RemainingDuration <= 0f)
            {
                activeEffects.RemoveAt(i);
                continue;
            }

            // 2. Tick 間隔累計（預設 1 秒）
            effect.TickTimer += Time.deltaTime;
            while (effect.TickTimer >= effect.TickInterval && effect.RemainingDuration > 0f)
            {
                effect.TickTimer -= effect.TickInterval;
                ApplyTickEffect(effect);
            }
        }
    }

    /// <summary>
    /// 施加或疊加報喪彈效果（疊層並刷新時間、上限 5 層、持續 25s）
    /// </summary>
    public void ApplyMourningMark(string source = "MourningBullet")
    {
        ActiveStatusEffect existing = activeEffects.Find(e => e.Type == StatusEffectType.MourningMark);

        if (existing != null)
        {
            existing.Stacks = Mathf.Min(mourningMaxStacks, existing.Stacks + 1);
            existing.RemainingDuration = mourningDuration; // 刷新剩餘時間
            existing.Source = source;
        }
        else
        {
            activeEffects.Add(new ActiveStatusEffect
            {
                Type = StatusEffectType.MourningMark,
                Source = source,
                Stacks = 1,
                RemainingDuration = mourningDuration,
                TickInterval = mourningTickInterval,
                TickTimer = 0f,
                DamagePerStackPerTick = mourningDamagePerStackPerSecond
            });
        }
    }

    private void ApplyTickEffect(ActiveStatusEffect effect)
    {
        if (effect.Type == StatusEffectType.MourningMark)
        {
            float totalDamage = effect.Stacks * effect.DamagePerStackPerTick;
            OnStatusDamageTick?.Invoke(totalDamage, effect.Type, effect.Source);
            ApplyDamageToOwner(totalDamage, effect.Type, effect.Source);
        }
    }

    private void ApplyDamageToOwner(float damage, StatusEffectType type, string source)
    {
        // 若掛在玩家身上（跳傷不觸發受擊硬直，故傳入 0f）
        PlayerController player = GetComponent<PlayerController>();
        if (player == null) player = GetComponentInParent<PlayerController>();
        if (player != null)
        {
            player.TakeDamageFromEnemy(damage, 0f);
            return;
        }

        // 若掛在 Boss 身上
        Tether.Boss.BossController boss = GetComponent<Tether.Boss.BossController>();
        if (boss == null) boss = GetComponentInParent<Tether.Boss.BossController>();
        if (boss != null)
        {
            boss.TakeDamage(damage);
        }
    }

    /// <summary>
    /// 死亡時清除所有狀態效果
    /// </summary>
    public void ClearAllEffectsOnDeath()
    {
        activeEffects.Clear();
    }

    /// <summary>
    /// Boss 轉階段時明確保留狀態效果（可在此做階段過渡 hooks）
    /// </summary>
    public void PreserveEffectsOnPhaseChange()
    {
        // 故意不清除 activeEffects，保留層數與剩餘時間
    }
    [ContextMenu("測試：疊加 1 層報喪彈")]
    private void TestApplyMourningMark()
    {
        ApplyMourningMark("TestInspector");
        ActiveStatusEffect eff = activeEffects.Find(e => e.Type == StatusEffectType.MourningMark);
        if (eff != null)
        {
            Debug.Log($"<color=purple>[StatusEffect] 報喪彈層數：{eff.Stacks}/5，剩餘時間：{eff.RemainingDuration:F1}s</color>");
        }
    }

    [ContextMenu("測試：模擬死亡清效果")]
    private void TestClearOnDeath()
    {
        ClearAllEffectsOnDeath();
        Debug.Log($"<color=gray>[StatusEffect] 死亡清除完畢，目前效果數量：{activeEffects.Count}</color>");
    }
}