using System;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 可在 Inspector 複選的機制破壞來源旗標
/// </summary>
[Flags]
public enum DestructionSourceFlags
{
    None = 0,
    DefenseDash = 1 << 0,         // 防禦模式普通衝刺 (16 unit/s)
    DefenseChargeDash = 1 << 1,   // 防禦模式蓄力衝刺 (24 unit/s)
    PartnerBallFlight = 1 << 2,   // 放出階段夥伴球飛行撞擊
    PlayerMelee = 1 << 3,         // 佩妮洛普近戰棺槨攻擊
    PlayerBullet = 1 << 4,        // 佩妮洛普遠程子彈/爆炸
    FormationPulse = 1 << 5,      // 陣地脈衝
    All = ~0
}

public interface IDestructible
{
    bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint);
}

public class DestructibleProp : MonoBehaviour, IDestructible, IDamageable
{
    [Header("允許破壞的來源（可複選）")]
    [SerializeField]
    private DestructionSourceFlags allowedSources =
        DestructionSourceFlags.DefenseDash |
        DestructionSourceFlags.DefenseChargeDash |
        DestructionSourceFlags.PartnerBallFlight;

    [Header("破壞表現與狀態")]
    [SerializeField] private bool destroyOnBreak = true;
    [SerializeField] private float destroyDelay = 0f;
    [SerializeField] private GameObject breakVfxPrefab;
    [SerializeField] private float vfxDestroyTime = 1.5f;

    [Header("機制破壞事件")]
    public UnityEvent onBrokenEvent;

    public event Action<DestructibleProp, DestructionSourceFlags, GameObject> OnBroken;

    private bool isBroken = false;
    private int lastProcessedFrame = -1;

    public bool IsAlive => !isBroken;
    public bool IsBroken => isBroken;
    public DestructionSourceFlags AllowedSources => allowedSources;

    /// <summary>
    /// 嘗試以指定來源破壞機制物件：
    /// 1. 檢查是否符合複選旗標
    /// 2. 同幀只破一次（防多段碰撞重複觸發）
    /// 3. 不削韌，觸發破壞事件
    /// </summary>
    public bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint)
    {
        if (isBroken) return false;

        // 同幀只破一次保護
        if (lastProcessedFrame == Time.frameCount) return false;
        lastProcessedFrame = Time.frameCount;

        // 檢查來源旗標是否包含在可複選清單中
        if ((allowedSources & source) == 0)
        {
            return false;
        }

        isBroken = true;

        if (breakVfxPrefab != null)
        {
            GameObject vfx = Instantiate(breakVfxPrefab, hitPoint, Quaternion.identity);
            Destroy(vfx, vfxDestroyTime);
        }

        Debug.Log($"<color=magenta>[DestructibleProp] {name} 已被破壞！來源：{source}，觸發者：{instigator?.name}（不削韌）</color>");

        OnBroken?.Invoke(this, source, instigator);
        onBrokenEvent?.Invoke();

        if (destroyOnBreak)
        {
            Destroy(gameObject, destroyDelay);
        }
        else
        {
            // 若不銷毀物件，關閉碰撞體避免重複觸發
            Collider2D[] cols = GetComponentsInChildren<Collider2D>();
            foreach (var col in cols)
            {
                col.enabled = false;
            }
        }

        return true;
    }

    /// <summary>
    /// 兼容 CombatHitUtility.SendHit（依 DamageSourceType 自動對應破壞來源旗標）
    /// </summary>
    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (isBroken) return;

        DestructionSourceFlags mappedSource = MapDamageSourceToFlag(hitInfo.SourceType);
        if (mappedSource == DestructionSourceFlags.None) return;

        TryBreak(mappedSource, hitInfo.Attacker, transform.position);
    }

    public void LogBroken(string message)
    {
        Debug.Log($"<color=magenta>[Event Test] {message}</color>");
    }

    private DestructionSourceFlags MapDamageSourceToFlag(DamageSourceType sourceType)
    {
        switch (sourceType)
        {
            case DamageSourceType.PlayerMelee:
                return DestructionSourceFlags.PlayerMelee;
            case DamageSourceType.PlayerBullet:
                return DestructionSourceFlags.PlayerBullet;
            default:
                return DestructionSourceFlags.None;
        }
    }
}