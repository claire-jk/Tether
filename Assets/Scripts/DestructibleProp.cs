using System;
using System.Collections;
using System.Collections.Generic;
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
    BossDash = 1 << 8,            // Boss 衝刺（含老卡爾衝刺 / OC_Harvest 撞破屍袋）
    UpSlash = 1 << 6,
    DownSlash = 1 << 7,
    All = NormalBullet | ExplosiveBullet | PartnerBallFlight | DefenseDash | DefenseChargeDash | DoubleJump | UpwardSlash | DownwardDive | BossDash
}

public interface IDestructible
{
    bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint);
}

public class DestructibleProp : MonoBehaviour, IDestructible, IDamageable
{
    public enum PropPlacementMode
    {
        Ground,
        HighAir
    }

    public enum ExplosionShapeMode
    {
        Radial,
        StraightBeam
    }

    private const DestructionSourceFlags DefaultAllowedSources =
        DestructionSourceFlags.NormalBullet |
        DestructionSourceFlags.PartnerBallFlight |
        DestructionSourceFlags.DefenseDash |
        DestructionSourceFlags.DefenseChargeDash |
        DestructionSourceFlags.DoubleJump |
        DestructionSourceFlags.UpwardSlash |
        DestructionSourceFlags.DownwardDive |
        DestructionSourceFlags.BossDash;

    private const string CsvCategory = "05_DestructibleProp";

    [Header("允許破壞的來源（可複選，預設不含炸藥彈）")]
    [SerializeField]
    private DestructionSourceFlags allowedSources = DefaultAllowedSources;

    [Header("5.2 不可破壞接觸是否阻擋")]
    [SerializeField] private bool blockNonDestructiveContact = true;

    [Header("20. 放置高度與勾爪阻擋")]
    [SerializeField] private PropPlacementMode placementMode = PropPlacementMode.Ground;
    [SerializeField] private float highAirAltitudeOffset = 3.5f;
    [SerializeField] private bool blocksHookShot = true;

    [Header("20. 自爆計時設定")]
    [SerializeField] private bool enableSelfDestructTimer = false;
    [SerializeField] private float selfDestructDelay = 10.0f;

    [Header("20. 破壞後延遲爆炸與閃爍")]
    [SerializeField] private bool enableExplosionOnBreak = false;
    [SerializeField] private float preExplosionFlashDuration = 0.5f;
    [SerializeField] private float flashInterval = 0.08f;
    [SerializeField] private ExplosionShapeMode explosionShape = ExplosionShapeMode.Radial;
    [SerializeField] private float explosionRadius = 2.0f;
    [SerializeField] private float explosionDamage = 15.0f;
    [SerializeField] private float beamLength = 8.0f;
    [SerializeField] private float beamWidth = 1.2f;
    [SerializeField] private Vector2 beamDirection = Vector2.right;
    [SerializeField] private GameObject explosionVfxPrefab;
    [SerializeField] private float explosionVfxDestroyTime = 2.0f;

    [Header("破壞表現與狀態")]
    [SerializeField] private bool destroyOnBreak = true;
    [SerializeField] private float destroyDelay = 0f;
    [SerializeField] private GameObject breakVfxPrefab;
    [SerializeField] private float vfxDestroyTime = 1.5f;

    [Header("5.2 無效接觸特效")]
    [SerializeField] private GameObject nonDestructiveHitVfxPrefab;
    [SerializeField] private float nonDestructiveHitVfxDestroyTime = 1.0f;

    [Header("視覺閃爍引用（可選）")]
    [SerializeField] private SpriteRenderer targetSpriteRenderer;

    [Header("機制破壞事件")]
    public UnityEvent onBrokenEvent;

    public event Action<DestructibleProp, DestructionSourceFlags, GameObject> OnBroken;

    private bool isBroken = false;
    private bool isExplodingSequenceRunning = false;
    private int lastProcessedFrame = -1;
    private float spawnTime;
    private float selfDestructTimer = 0f;
    private bool hasLoggedSpawn = false;
    private Coroutine flashAndExplodeCoroutine;

    public bool IsAlive => !isBroken && !isExplodingSequenceRunning;
    public bool IsBroken => isBroken;
    public DestructionSourceFlags AllowedSources => allowedSources;
    public bool BlockNonDestructiveContact => blockNonDestructiveContact;
    public bool BlocksHookShot => blocksHookShot && !isBroken;
    public PropPlacementMode PlacementMode => placementMode;
    public float SpawnTime => spawnTime;

    public bool IsHookShotBlocked() => BlocksHookShot;

    public void SetAllowedSources(DestructionSourceFlags sources)
    {
        allowedSources = sources;
    }

    private void Awake()
    {
        spawnTime = Time.time;
        selfDestructTimer = 0f;

        if (targetSpriteRenderer == null)
        {
            targetSpriteRenderer = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
        }

        if (placementMode == PropPlacementMode.HighAir)
        {
            transform.position += new Vector3(0f, Mathf.Max(0f, highAirAltitudeOffset), 0f);
            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                rb.gravityScale = 0f;
                rb.linearVelocity = Vector2.zero;
            }
        }
    }

    private void Start()
    {
        LogSpawnIfNeeded();
    }

    private void Update()
    {
        if (isBroken || isExplodingSequenceRunning) return;

        if (enableSelfDestructTimer && selfDestructDelay > 0f)
        {
            selfDestructTimer += Time.deltaTime;
            if (selfDestructTimer >= selfDestructDelay)
            {
                TriggerSelfDestructSequence();
            }
        }
    }

    private void OnDisable()
    {
        if (flashAndExplodeCoroutine != null)
        {
            StopCoroutine(flashAndExplodeCoroutine);
            flashAndExplodeCoroutine = null;
        }
        ResetSpriteVisual();
    }

    private void LogSpawnIfNeeded()
    {
        if (hasLoggedSpawn) return;
        hasLoggedSpawn = true;

        string instId = gameObject.GetEntityId().ToString();
        Debug.Log($"<color=cyan>[DestructibleProp] 生成 {name}（ID:{instId}），Mode={placementMode}，BlocksHook={blocksHookShot}，允許來源：{allowedSources}</color>");
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            CsvCategory,
            "PropSpawned",
            $"Prop={name},Id={instId},Mode={placementMode},BlocksHook={blocksHookShot},BlockNonDestructive={blockNonDestructiveContact},AllowedSources={allowedSources},SpawnTime={spawnTime:F3}"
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

    public void TriggerSelfDestructSequence()
    {
        if (isBroken || isExplodingSequenceRunning) return;
        isBroken = true;
        isExplodingSequenceRunning = true;

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            CsvCategory,
            "PropSelfDestructTriggered",
            $"Prop={name},Delay={selfDestructDelay:F2}s"
        );
        Debug.Log($"<color=red>[DestructibleProp] {name} 自爆計時到達，開始閃爍 {preExplosionFlashDuration:F2}s 後爆炸！</color>");

        flashAndExplodeCoroutine = StartCoroutine(FlashAndExplodeRoutine(transform.position, gameObject, "SELF_DESTRUCT"));
    }

    public bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint)
    {
        LogSpawnIfNeeded();

        if (isBroken || isExplodingSequenceRunning) return false;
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
            $"Prop={name},Source={source},Instigator={instigatorName},LifetimeSec={lifeDurationSeconds:F3},DestroyOnBreak={destroyOnBreak},ExplodeOnBreak={enableExplosionOnBreak}"
        );

        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Crash, transform.position);
        OnBroken?.Invoke(this, source, instigator);
        onBrokenEvent?.Invoke();

        if (enableExplosionOnBreak)
        {
            isExplodingSequenceRunning = true;
            flashAndExplodeCoroutine = StartCoroutine(FlashAndExplodeRoutine(vfxPos, instigator, $"BREAK_{source}"));
            return true;
        }

        if (destroyOnBreak)
        {
            Destroy(gameObject, destroyDelay);
        }
        else
        {
            DisableAllColliders();
        }

        return true;
    }

    private IEnumerator FlashAndExplodeRoutine(Vector2 explosionOrigin, GameObject sourceInstigator, string attackIdTag)
    {
        float flashDur = Mathf.Max(0f, preExplosionFlashDuration);
        float interval = Mathf.Max(0.02f, flashInterval);
        float elapsed = 0f;
        bool toggle = false;

        while (elapsed < flashDur)
        {
            toggle = !toggle;
            if (targetSpriteRenderer != null)
            {
                Color c = toggle ? new Color(1f, 0.35f, 0.35f, 0.3f) : Color.white;
                targetSpriteRenderer.color = c;
            }

            float step = Mathf.Min(interval, flashDur - elapsed);
            yield return new WaitForSeconds(step);
            elapsed += step;
        }

        ResetSpriteVisual();
        ExecuteExplosionDamage(explosionOrigin, sourceInstigator, attackIdTag);
        isExplodingSequenceRunning = false;

        if (destroyOnBreak)
        {
            Destroy(gameObject, destroyDelay);
        }
        else
        {
            DisableAllColliders();
        }
    }

    private void ExecuteExplosionDamage(Vector2 origin, GameObject sourceInstigator, string attackIdTag)
    {
        Tether.Core.CameraShakeAndTilt.Shake(0.25f, 0.3f);
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Explosion, origin);
        if (explosionVfxPrefab != null)
        {
            GameObject vfx = Instantiate(explosionVfxPrefab, origin, Quaternion.identity);
            Destroy(vfx, explosionVfxDestroyTime);
        }

        Collider2D[] hits;
        Vector2 dir = beamDirection.sqrMagnitude > 0.0001f ? beamDirection.normalized : Vector2.right;

        if (explosionShape == ExplosionShapeMode.StraightBeam)
        {
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            Vector2 center = origin + dir * (beamLength * 0.5f);
            hits = Physics2D.OverlapBoxAll(center, new Vector2(beamLength, beamWidth), angle);
        }
        else
        {
            hits = Physics2D.OverlapCircleAll(origin, explosionRadius);
        }

        HashSet<GameObject> damagedTargets = new HashSet<GameObject>();
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i];
            if (col == null) continue;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

            IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
            if (damageable == null || !damageable.IsAlive) continue;

            GameObject root = damageable is Component comp ? comp.gameObject : col.gameObject;
            if (damagedTargets.Contains(root)) continue;
            damagedTargets.Add(root);

            Vector2 hitDir = explosionShape == ExplosionShapeMode.StraightBeam
                ? dir
                : ((Vector2)(root.transform.position - (Vector3)origin)).sqrMagnitude > 0.0001f
                    ? ((Vector2)(root.transform.position - (Vector3)origin)).normalized
                    : Vector2.right;

            CombatHitInfo hitInfo = new CombatHitInfo(
                damage: explosionDamage,
                poiseDamage: 0f,
                hitStunDuration: 0.25f,
                sourceType: DamageSourceType.Environment,
                attacker: sourceInstigator != null ? sourceInstigator : gameObject,
                hitDirection: hitDir,
                canBeParried: true,
                attackId: $"PROP_EXPLOSION_{attackIdTag}",
                hitPosition: root.transform.position
            );
            CombatHitUtility.SendHit(root, hitInfo);
        }

        Debug.Log($"<color=red>[DestructibleProp] {name} 爆炸完成（形狀：{explosionShape}，傷害：{explosionDamage}）</color>");
    }

    private void ResetSpriteVisual()
    {
        if (targetSpriteRenderer != null)
        {
            targetSpriteRenderer.color = Color.white;
        }
    }

    private void DisableAllColliders()
    {
        Collider2D[] cols = GetComponentsInChildren<Collider2D>();
        foreach (var col in cols)
        {
            col.enabled = false;
        }
    }

    /// <summary>
    /// 兼容 CombatHitUtility.SendHit（依 DamageSourceType 自動對應破壞來源旗標）
    /// </summary>
    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (isBroken || isExplodingSequenceRunning) return;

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
            case DamageSourceType.PartnerAttack:
                return DestructionSourceFlags.PartnerBallFlight;
            case DamageSourceType.EnemyAttack:
                return DestructionSourceFlags.BossDash;
            default:
                return DestructionSourceFlags.None;
        }
    }

    private void OnDrawGizmosSelected()
    {
        if (!enableExplosionOnBreak) return;

        if (explosionShape == ExplosionShapeMode.StraightBeam)
        {
            Vector2 dir = beamDirection.sqrMagnitude > 0.0001f ? beamDirection.normalized : Vector2.right;
            Vector2 center = (Vector2)transform.position + dir * (beamLength * 0.5f);
            Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.7f);
            Gizmos.DrawWireCube(center, new Vector3(beamLength, beamWidth, 0.1f));
        }
        else
        {
            Gizmos.color = new Color(1f, 0.45f, 0.15f, 0.7f);
            Gizmos.DrawWireSphere(transform.position, explosionRadius);
        }
    }
}