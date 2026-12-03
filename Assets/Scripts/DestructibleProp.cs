using System;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 5.2 規格：可在 Inspector 複選的機制破壞來源旗標
/// </summary>
[Flags]
public enum DestructionSourceFlags
{
    None = 0,
    NormalBullet = 1 << 0,        // 普攻彈
    ExplosiveBullet = 1 << 1,     // 炸藥彈
    PartnerBallFlight = 1 << 2,   // 夥伴球
    DefenseDash = 1 << 3,         // 衝刺（防禦模式普通衝刺）
    DefenseChargeDash = 1 << 4,   // 蓄力衝刺（防禦模式蓄力衝刺）
    DoubleJump = 1 << 5,          // 二段跳
    UpwardSlash = 1 << 6,         // 上挑
    DownwardDive = 1 << 7,        // 下壓
    All = NormalBullet | ExplosiveBullet | PartnerBallFlight | DefenseDash | DefenseChargeDash | DoubleJump | UpwardSlash | DownwardDive
}

public interface IDestructible
{
    bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint);
}

public class DestructibleProp : MonoBehaviour, IDestructible, IDamageable
{
    private const DestructionSourceFlags DefaultAllowedSources =
        DestructionSourceFlags.NormalBullet |
        DestructionSourceFlags.PartnerBallFlight |
        DestructionSourceFlags.DefenseDash |
        DestructionSourceFlags.DefenseChargeDash |
        DestructionSourceFlags.DoubleJump |
        DestructionSourceFlags.UpwardSlash |
        DestructionSourceFlags.DownwardDive;

    private const string CsvCategory = "05_DestructibleProp";

    [Header("允許破壞的來源（可複選，預設不含炸藥彈）")]
    [SerializeField]
    private DestructionSourceFlags allowedSources = DefaultAllowedSources;

    [Header("5.2 不可破壞接觸是否阻擋")]
    [SerializeField] private bool blockNonDestructiveContact = true;

    [Header("破壞表現與狀態")]
    [SerializeField] private bool destroyOnBreak = true;
    [SerializeField] private float destroyDelay = 0f;
    [SerializeField] private GameObject breakVfxPrefab;
    [SerializeField] private float vfxDestroyTime = 1.5f;

    [Header("5.2 無效接觸特效")]
    [SerializeField] private GameObject nonDestructiveHitVfxPrefab;
    [SerializeField] private float nonDestructiveHitVfxDestroyTime = 1.0f;

    [Header("機制破壞事件")]
    public UnityEvent onBrokenEvent;

    public event Action<DestructibleProp, DestructionSourceFlags, GameObject> OnBroken;

    private bool isBroken = false;
    private int lastProcessedFrame = -1;
    private float spawnTime;
    private bool hasLoggedSpawn = false;

    public bool IsAlive => !isBroken;
    public bool IsBroken => isBroken;
    public DestructionSourceFlags AllowedSources => allowedSources;
    public bool BlockNonDestructiveContact => blockNonDestructiveContact;
    public float SpawnTime => spawnTime;
    public void SetAllowedSources(DestructionSourceFlags sources)
    {
        allowedSources = sources;
    }

    private void Awake()
    {
        spawnTime = Time.time;
    }

    private void Start()
    {
        LogSpawnIfNeeded();
    }

    private void LogSpawnIfNeeded()
    {
        if (hasLoggedSpawn) return;
        hasLoggedSpawn = true;

        string instId = gameObject.GetEntityId().ToString();
        Debug.Log($"<color=cyan>[DestructibleProp] 生成 {name}（ID:{instId}），BlockNonDestructive={blockNonDestructiveContact}，允許來源：{allowedSources}</color>");
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            CsvCategory,
            "PropSpawned",
            $"Prop={name},Id={instId},BlockNonDestructive={blockNonDestructiveContact},AllowedSources={allowedSources},SpawnTime={spawnTime:F3}"
        );
    }

    private void HandleInvalidContact(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint)
    {
        if (source == DestructionSourceFlags.None) return;

        Vector3 spawnPos = hitPoint == Vector2.zero ? transform.position : (Vector3)hitPoint;
        if (nonDestructiveHitVfxPrefab != null)
        {
            GameObject vfx = Instantiate(nonDestructiveHitVfxPrefab, spawnPos, Quaternion.identity);
            Destroy(vfx, nonDestructiveHitVfxDestroyTime);
        }

        string instigatorName = instigator != null ? instigator.name : "Unknown";
        Debug.Log($"<color=yellow>[DestructibleProp] {name} 無效接觸！來源：{source}，觸發者：{instigatorName}，阻擋：{blockNonDestructiveContact}</color>");
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            CsvCategory,
            "InvalidContact",
            $"Prop={name},Source={source},Instigator={instigatorName},Blocked={blockNonDestructiveContact},HitPos=({spawnPos.x:F2},{spawnPos.y:F2})"
        );
    }

    public bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint)
    {
        LogSpawnIfNeeded();

        if (isBroken) return false;
        if (source == DestructionSourceFlags.None) return false;

        // 檢查來源旗標是否包含在可複選清單中
        if ((allowedSources & source) == 0)
        {
            HandleInvalidContact(source, instigator, hitPoint);
            return false;
        }

        // 同幀只破一次保護：僅在實際破壞成功時記錄當下 frameCount
        if (lastProcessedFrame == Time.frameCount) return false;
        lastProcessedFrame = Time.frameCount;
        isBroken = true;

        float lifeDurationSeconds = Mathf.Max(0f, Time.time - spawnTime);
        Vector3 vfxPos = hitPoint == Vector2.zero ? transform.position : (Vector3)hitPoint;

        if (breakVfxPrefab != null)
        {
            GameObject vfx = Instantiate(breakVfxPrefab, vfxPos, Quaternion.identity);
            Destroy(vfx, vfxDestroyTime);
        }

        string instigatorName = instigator != null ? instigator.name : "Unknown";
        Debug.Log($"<color=magenta>[DestructibleProp] {name} 已被破壞！來源：{source}，觸發者：{instigatorName}，存活時間：{lifeDurationSeconds:F2}s（不削韌）</color>");
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            CsvCategory,
            "PropBroken",
            $"Prop={name},Source={source},Instigator={instigatorName},LifetimeSec={lifeDurationSeconds:F3},DestroyOnBreak={destroyOnBreak}"
        );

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

        Vector2 hitPos = hitInfo.HitPosition != Vector2.zero ? hitInfo.HitPosition : (Vector2)transform.position;
        TryBreak(mappedSource, hitInfo.Attacker, hitPos);
    }

    public void LogBroken(string message)
    {
        Debug.Log($"<color=magenta>[Event Test] {message}</color>");
    }

    private DestructionSourceFlags MapDamageSourceToFlag(DamageSourceType sourceType)
    {
        switch (sourceType)
        {
            case DamageSourceType.PlayerBullet:
                return DestructionSourceFlags.NormalBullet;
            default:
                return DestructionSourceFlags.None;
        }
    }
}