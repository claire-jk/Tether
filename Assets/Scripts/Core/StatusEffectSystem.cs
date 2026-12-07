using System;
using System.Collections.Generic;
using UnityEngine;

public enum StatusEffectType
{
    MourningMark, // 報喪彈（每層每秒 20 傷、上限 5 層、持續 25s、疊層刷新）
    Custom        // 其他通用狀態效果
}

public enum StatusStackRule
{
    RefreshDuration,   // 刷新剩餘時間（不增加層數）
    StackAndRefresh,   // 增加層數（達上限後夾取）並刷新剩餘時間
    IndependentTimers  // 獨立計時（每次施加建立獨立實例，各自倒數與 Tick）
}

[Serializable]
public class StatusEffectDefinition
{
    public string EffectId = "MourningMark";
    public StatusEffectType Type = StatusEffectType.MourningMark;
    public float Duration = 25f;
    public int MaxStacks = 5;
    public StatusStackRule StackRule = StatusStackRule.StackAndRefresh;
    public float TickInterval = 1f;
    public float DamagePerStackPerTick = 20f;
    public float PoiseDamagePerStackPerTick = PoiseRatioSettings.CalculatePoise(20f);
}

[Serializable]
public class ActiveStatusEffect
{
    public string EffectId;
    public StatusEffectType Type;
    public string Source;
    public int Stacks;
    public float RemainingDuration;
    public float TotalDuration;
    public float TickInterval;
    public float TickTimer;
    public float DamagePerStackPerTick;
    public float PoiseDamagePerStackPerTick;
    public StatusStackRule StackRule;
    public int TickSequence;

    public float NormalizedRemaining => TotalDuration > 0.0001f
        ? Mathf.Clamp01(RemainingDuration / TotalDuration)
        : 0f;
}

[Serializable]
public struct StatusEffectUIData
{
    public string EffectId;
    public StatusEffectType Type;
    public string Source;
    public int Stacks;
    public int MaxStacks;
    public float RemainingDuration;
    public float TotalDuration;
    public float NormalizedRemaining;
    public float TickInterval;
}

public class StatusEffectSystem : MonoBehaviour
{
    [Header("報喪彈預設設定（01 狀態效果：5 層、25s、每層每秒 20 傷 / ~10.7 削韌）")]
    [SerializeField]
    private StatusEffectDefinition mourningDefinition = new StatusEffectDefinition
    {
        EffectId = "MourningMark",
        Type = StatusEffectType.MourningMark,
        Duration = 25f,
        MaxStacks = 5,
        StackRule = StatusStackRule.StackAndRefresh,
        TickInterval = 1f,
        DamagePerStackPerTick = 20f,
        PoiseDamagePerStackPerTick = 20f / 1.875f
    };

    [Header("其他通用狀態效果設定表")]
    [SerializeField] private List<StatusEffectDefinition> customDefinitions = new List<StatusEffectDefinition>();

    private readonly List<ActiveStatusEffect> activeEffects = new List<ActiveStatusEffect>();
    private readonly List<StatusEffectUIData> uiSnapshotBuffer = new List<StatusEffectUIData>();

    public IReadOnlyList<ActiveStatusEffect> ActiveEffects => activeEffects;

    // 造成狀態效果傷害時觸發（參數：傷害量、效果類型、來源）
    public event Action<float, StatusEffectType, string> OnStatusDamageTick;

    // 供 UI 監聽：狀態效果清單發生新增、疊加、刷新、移除或清空時觸發
    public event Action<IReadOnlyList<StatusEffectUIData>> OnActiveEffectsChanged;

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (activeEffects.Count == 0) return;

        bool listChanged = false;

        for (int i = activeEffects.Count - 1; i >= 0; i--)
        {
            ActiveStatusEffect effect = activeEffects[i];

            // 1. 剩餘時間倒數
            effect.RemainingDuration -= Time.deltaTime;
            if (effect.RemainingDuration <= 0f)
            {
                activeEffects.RemoveAt(i);
                listChanged = true;
                continue;
            }

            // 2. Tick 間隔累計
            float interval = Mathf.Max(0.01f, effect.TickInterval);
            effect.TickTimer += Time.deltaTime;
            while (effect.TickTimer >= interval && effect.RemainingDuration > 0f)
            {
                effect.TickTimer -= interval;
                ApplyTickEffect(effect);
            }
        }

        if (listChanged)
        {
            NotifyEffectsChanged();
        }
    }

    /// <summary>
    /// 施加或疊加報喪彈效果（預設 5 層、持續 25s、每秒 20 傷、疊層刷新）
    /// </summary>
    public void ApplyMourningMark(string source = "MourningBullet")
    {
        StatusEffectDefinition def = mourningDefinition ?? new StatusEffectDefinition();
        if (string.IsNullOrWhiteSpace(def.EffectId))
        {
            def.EffectId = "MourningMark";
        }
        def.Type = StatusEffectType.MourningMark;
        ApplyEffect(def, source);
    }

    /// <summary>
    /// 依 EffectId 套用已設定的狀態效果定義
    /// </summary>
    public bool ApplyEffectById(string effectId, string source = "StatusEffect")
    {
        if (string.IsNullOrWhiteSpace(effectId)) return false;

        if (mourningDefinition != null &&
            string.Equals(mourningDefinition.EffectId, effectId, StringComparison.OrdinalIgnoreCase))
        {
            ApplyEffect(mourningDefinition, source);
            return true;
        }

        if (customDefinitions != null)
        {
            StatusEffectDefinition found = customDefinitions.Find(d =>
                d != null && string.Equals(d.EffectId, effectId, StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                ApplyEffect(found, source);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 通用狀態效果施加入口：支援刷新、疊層刷新與獨立計時
    /// </summary>
    public void ApplyEffect(StatusEffectDefinition definition, string source = "StatusEffect")
    {
        if (definition == null) return;

        string effectId = string.IsNullOrWhiteSpace(definition.EffectId)
            ? definition.Type.ToString()
            : definition.EffectId;
        int maxStacks = Mathf.Max(1, definition.MaxStacks);
        float duration = Mathf.Max(0.01f, definition.Duration);
        float tickInterval = Mathf.Max(0.01f, definition.TickInterval);

        if (definition.StackRule == StatusStackRule.IndependentTimers)
        {
            activeEffects.Add(CreateActiveEffect(definition, effectId, 1, duration, tickInterval, source));
            NotifyEffectsChanged();
            return;
        }

        ActiveStatusEffect existing = activeEffects.Find(e =>
            string.Equals(e.EffectId, effectId, StringComparison.OrdinalIgnoreCase) &&
            e.StackRule == definition.StackRule);

        if (existing != null)
        {
            if (definition.StackRule == StatusStackRule.StackAndRefresh)
            {
                existing.Stacks = Mathf.Min(maxStacks, existing.Stacks + 1);
            }
            existing.RemainingDuration = duration;
            existing.TotalDuration = duration;
            existing.TickInterval = tickInterval;
            existing.DamagePerStackPerTick = definition.DamagePerStackPerTick;
            existing.PoiseDamagePerStackPerTick = definition.PoiseDamagePerStackPerTick;
            existing.Source = source;
        }
        else
        {
            activeEffects.Add(CreateActiveEffect(definition, effectId, 1, duration, tickInterval, source));
        }

        NotifyEffectsChanged();
    }

    private ActiveStatusEffect CreateActiveEffect(
        StatusEffectDefinition definition,
        string effectId,
        int initialStacks,
        float duration,
        float tickInterval,
        string source)
    {
        return new ActiveStatusEffect
        {
            EffectId = effectId,
            Type = definition.Type,
            Source = source,
            Stacks = Mathf.Clamp(initialStacks, 1, Mathf.Max(1, definition.MaxStacks)),
            RemainingDuration = duration,
            TotalDuration = duration,
            TickInterval = tickInterval,
            TickTimer = 0f,
            DamagePerStackPerTick = definition.DamagePerStackPerTick,
            PoiseDamagePerStackPerTick = definition.PoiseDamagePerStackPerTick,
            StackRule = definition.StackRule,
            TickSequence = 0
        };
    }

    /// <summary>
    /// 接出目前作用中的狀態效果清單給 UI 使用
    /// </summary>
    public List<StatusEffectUIData> GetUIEffectList()
    {
        RebuildUISnapshot();
        return new List<StatusEffectUIData>(uiSnapshotBuffer);
    }

    public void GetUIEffectListNonAlloc(List<StatusEffectUIData> targetList)
    {
        if (targetList == null) return;
        RebuildUISnapshot();
        targetList.Clear();
        targetList.AddRange(uiSnapshotBuffer);
    }

    private void RebuildUISnapshot()
    {
        uiSnapshotBuffer.Clear();

        for (int i = 0; i < activeEffects.Count; i++)
        {
            ActiveStatusEffect eff = activeEffects[i];
            int maxStacks = ResolveMaxStacks(eff.EffectId);

            uiSnapshotBuffer.Add(new StatusEffectUIData
            {
                EffectId = eff.EffectId,
                Type = eff.Type,
                Source = eff.Source,
                Stacks = eff.Stacks,
                MaxStacks = maxStacks,
                RemainingDuration = Mathf.Max(0f, eff.RemainingDuration),
                TotalDuration = eff.TotalDuration,
                NormalizedRemaining = eff.NormalizedRemaining,
                TickInterval = eff.TickInterval
            });
        }
    }

    private int ResolveMaxStacks(string effectId)
    {
        if (mourningDefinition != null &&
            string.Equals(mourningDefinition.EffectId, effectId, StringComparison.OrdinalIgnoreCase))
        {
            return Mathf.Max(1, mourningDefinition.MaxStacks);
        }

        if (customDefinitions != null)
        {
            StatusEffectDefinition found = customDefinitions.Find(d =>
                d != null && string.Equals(d.EffectId, effectId, StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                return Mathf.Max(1, found.MaxStacks);
            }
        }

        int currentMax = 1;
        for (int i = 0; i < activeEffects.Count; i++)
        {
            if (string.Equals(activeEffects[i].EffectId, effectId, StringComparison.OrdinalIgnoreCase))
            {
                currentMax = Mathf.Max(currentMax, activeEffects[i].Stacks);
            }
        }
        return currentMax;
    }

    private void NotifyEffectsChanged()
    {
        RebuildUISnapshot();
        OnActiveEffectsChanged?.Invoke(uiSnapshotBuffer);
    }

    private void ApplyTickEffect(ActiveStatusEffect effect)
    {
        if (effect.DamagePerStackPerTick > 0f || effect.PoiseDamagePerStackPerTick > 0f)
        {
            effect.TickSequence++;
            float totalDamage = effect.Stacks * effect.DamagePerStackPerTick;
            float totalPoiseDamage = effect.Stacks * effect.PoiseDamagePerStackPerTick;
            string attackId = $"DOT_{effect.EffectId}_{effect.TickSequence}_{Time.frameCount}";

            OnStatusDamageTick?.Invoke(totalDamage, effect.Type, effect.Source);
            ApplyHitToOwner(totalDamage, totalPoiseDamage, attackId);
        }
    }

    private void ApplyHitToOwner(float damage, float poiseDamage, string attackId)
    {
        Vector2 hitPos = transform.position;
        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: damage,
            poiseDamage: poiseDamage,
            hitStunDuration: 0f, // 持續跳傷不觸發受擊硬直
            sourceType: DamageSourceType.StatusEffect,
            attacker: gameObject,
            hitDirection: Vector2.zero,
            canBeParried: false,
            attackId: attackId,
            hitPosition: hitPos
        );

        CombatHitUtility.SendHit(gameObject, hitInfo);
    }

    /// <summary>
    /// 死亡時清除所有狀態效果
    /// </summary>
    public void ClearAllEffectsOnDeath()
    {
        if (activeEffects.Count == 0) return;
        activeEffects.Clear();
        NotifyEffectsChanged();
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
        ActiveStatusEffect eff = activeEffects.Find(e => e.EffectId == mourningDefinition.EffectId);
        if (eff != null)
        {
            Debug.Log($"<color=purple>[StatusEffect] {eff.EffectId} 層數：{eff.Stacks}/{mourningDefinition.MaxStacks}，剩餘時間：{eff.RemainingDuration:F1}s</color>");
        }
    }

    [ContextMenu("測試：模擬死亡清效果")]
    private void TestClearOnDeath()
    {
        ClearAllEffectsOnDeath();
        Debug.Log($"<color=gray>[StatusEffect] 死亡清除完畢，目前效果數量：{activeEffects.Count}</color>");
    }
}