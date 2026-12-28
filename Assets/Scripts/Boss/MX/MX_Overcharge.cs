using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Overcharge : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private Transform bossTransform;
        [SerializeField] private Transform weakPointTransform;

        [Header("場地寬度統一設定（B1.1 寬 17.8）")]
        [SerializeField] private bool useArenaWidth = true;
        [SerializeField] private float arenaWidth = 17.8f;
        [SerializeField] private float arenaCenterX = 0f;
        [SerializeField] private float edgeInset = 0f;

        [Header("過載扣栓槍參數")]
        [SerializeField] private float chargeDuration = 4.0f;       // 蓄力 4 秒
        [SerializeField] private float interruptDamageThreshold = 220f; // 蓄力期間累積這麼多傷害就中斷
        [SerializeField] private float stunDuration = 3.0f;         // 中斷後僵直 3 秒
        [SerializeField] private float recoveryDuration = 1.0f;     // 衝擊波後 1 秒後搖
        [SerializeField] private float shockwaveDamage = 35f;       // 全場衝擊波 35 傷害
        [SerializeField] private float weakPointRadius = 1.2f;

        [Header("左右兩端小怪生成設定（統一場地左右端點）")]
        [SerializeField] private GameObject minionPrefab;
        [SerializeField] private float arenaHalfWidth = 8.9f;
        [SerializeField] private float spawnYOffset = 0f;

        [Header("弱點視覺表現（選填）")]
        [SerializeField] private GameObject weakPointVisual;
        [SerializeField] private SpriteRenderer weakPointRenderer;

        private static readonly Vector2 WeakPointOffset = new Vector2(0f, 0.6f);   // 物件中心在小腿高度，弱點移到身體中段
        private const float BarWidth = 2.4f;
        private const float BarHeight = 0.18f;
        private const float BarOffsetY = 2.6f;
        private static Sprite barSprite;
        private Transform barRoot;
        private Transform barFill;
        private float damageTaken = 0f;
        private bool isCharging = false;
        private bool isInterrupted = false;
        private bool hasLoggedOverchargeResult = false;
        private float chargeTimer = 0f;
        private Coroutine chargeCoroutine;
        private readonly List<GameObject> spawnedMinions = new List<GameObject>();

        public bool IsCharging => isCharging;
        /// <summary>整招還沒結束：包含衝擊波後搖，或被中斷後的僵直。</summary>
        public bool IsSequenceRunning => chargeCoroutine != null;
        public float ChargeProgress => chargeDuration > 0f ? Mathf.Clamp01(chargeTimer / chargeDuration) : 0f;

        public event Action OnChargeStarted;
        public event Action OnInterrupted;
        public event Action OnShockwaveTriggered;
        public event Action OnSequenceFinished;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
            }
            if (bossTransform == null)
            {
                bossTransform = bossController != null ? bossController.transform : transform;
            }
            if (weakPointTransform == null)
            {
                weakPointTransform = transform;
            }

            SetWeakPointActive(false);
        }

        private float GetEffectiveArenaWidth()
        {
            return Mathf.Max(0.1f, arenaWidth);
        }

        private float GetEffectiveArenaCenterX()
        {
            return arenaCenterX;
        }

        private float GetResolvedArenaHalfWidth()
        {
            if (!useArenaWidth) return Mathf.Max(0.1f, Mathf.Abs(arenaHalfWidth));
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return Mathf.Max(0.1f, halfWidth - edgeInset);
        }

        [ContextMenu("測試：啟動過載扣栓槍")]
        public void StartOverchargeSequence()
        {
            if (isCharging) return;

            StopSequence();
            isCharging = true;
            isInterrupted = false;
            damageTaken = 0f;
            hasLoggedOverchargeResult = false;
            chargeTimer = 0f;

            SpawnMinionsOnBothSides();
            SetWeakPointActive(true);
            ShowDamageBar();
            if (bossController != null) bossController.OnDamageTaken += HandleBossDamaged;
            // 圈起老卡爾，黃色由中心填滿的瞬間放出衝擊波；頭上的條是打斷進度
            if (weakPointTransform != null) ExplosionRangeVisual.WeakPoint(weakPointTransform, WeakPointOffset, weakPointRadius, chargeDuration);
            OnChargeStarted?.Invoke();
            Debug.Log($"<color=orange>[MX_Overcharge] 過載扣栓槍開始蓄力（{chargeDuration:F1} 秒），場地寬 {GetEffectiveArenaWidth():F2}（半寬 {GetResolvedArenaHalfWidth():F2}）左右兩端各生成 1 隻小怪，累積 {interruptDamageThreshold:F0} 傷害即可中斷！</color>");

            chargeCoroutine = StartCoroutine(ChargeRoutine());
        }

        public void StopSequence()
        {
            bool wasCharging = isCharging;
            if (chargeCoroutine != null)
            {
                StopCoroutine(chargeCoroutine);
                chargeCoroutine = null;
            }
            isCharging = false;
            EndChargeVisuals();

            if (wasCharging && !hasLoggedOverchargeResult)
            {
                RecordOverchargeResult("Stopped", interrupted: isInterrupted, damageDealt: 0f);
            }
        }

        private void RecordOverchargeResult(string outcome, bool interrupted, float damageDealt)
        {
            if (hasLoggedOverchargeResult) return;
            hasLoggedOverchargeResult = true;

            DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                mechanicName: "MX_Overcharge",
                outcome: outcome,
                value: damageDealt,
                detail: $"ChargeElapsed={chargeTimer:F2}s,Duration={chargeDuration:F1}s",
                overchargeInterrupted: interrupted
            );
        }

        private void SpawnMinionsOnBothSides()
        {
            float centerX = GetEffectiveArenaCenterX();
            float halfW = GetResolvedArenaHalfWidth();
            Vector3 leftPos = new Vector3(centerX - halfW, spawnYOffset, 0f);
            Vector3 rightPos = new Vector3(centerX + halfW, spawnYOffset, 0f);

            SpawnSingleMinion("MX_Overcharge_Minion_Left", leftPos);
            SpawnSingleMinion("MX_Overcharge_Minion_Right", rightPos);
        }

        private void SpawnSingleMinion(string defaultName, Vector3 worldPos)
        {
            GameObject minion;
            if (minionPrefab != null)
            {
                minion = Instantiate(minionPrefab, worldPos, Quaternion.identity);
            }
            else
            {
                minion = new GameObject(defaultName);
                minion.transform.position = worldPos;
                BoxCollider2D col = minion.AddComponent<BoxCollider2D>();
                col.isTrigger = true;
            }
            spawnedMinions.Add(minion);
        }

        private void SetWeakPointActive(bool active)
        {
            if (!active) ExplosionRangeVisual.Clear(weakPointTransform);
            if (weakPointVisual != null)
            {
                weakPointVisual.SetActive(active);
            }
            if (weakPointRenderer != null)
            {
                weakPointRenderer.enabled = active;
            }
        }

        private void HandleBossDamaged(float amount)
        {
            if (!isCharging) return;

            damageTaken += amount;
            UpdateDamageBar();
            if (damageTaken >= interruptDamageThreshold) Interrupt();
        }

        private void Interrupt()
        {
            isInterrupted = true;
            isCharging = false;

            if (chargeCoroutine != null)
            {
                StopCoroutine(chargeCoroutine);
                chargeCoroutine = null;
            }

            EndChargeVisuals();
            RecordOverchargeResult("InterruptedByDamage", interrupted: true, damageDealt: 0f);
            OnInterrupted?.Invoke();
            if (weakPointTransform != null)
            {
                Vector3 body = weakPointTransform.position + (Vector3)WeakPointOffset;
                Tether.Visual.HitFxPlayer.PlayBreak("BREAK_OVERCHARGE", body, 0f, Vector2.up);
            }
            Debug.Log($"<color=green>[MX_Overcharge] 累積傷害 {damageTaken:F0}/{interruptDamageThreshold:F0}！中斷蓄力並進入 {stunDuration:F1} 秒僵直（結束後直接完成本招，無後搖）。</color>");

            chargeCoroutine = StartCoroutine(StunRoutine());
        }

        /// <summary>停止計算傷害並收掉蓄力中的圈與進度條。</summary>
        private void EndChargeVisuals()
        {
            if (bossController != null) bossController.OnDamageTaken -= HandleBossDamaged;
            SetWeakPointActive(false);
            if (barRoot != null) Destroy(barRoot.gameObject);
            barRoot = null;
            barFill = null;
        }

        private void ShowDamageBar()
        {
            if (barSprite == null)
            {
                Texture2D tex = Texture2D.whiteTexture;
                barSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0f, 0.5f), tex.width);
            }

            barRoot = new GameObject("OverchargeDamageBar").transform;
            CreateBarPart("Back", new Color(0f, 0f, 0f, 0.7f), 60, BarWidth + 0.08f, BarHeight + 0.08f, -0.04f);
            barFill = CreateBarPart("Fill", new Color(1f, 0.85f, 0.2f, 1f), 61, 0f, BarHeight, 0f);
            FollowDamageBar();
        }

        private Transform CreateBarPart(string partName, Color color, int order, float width, float height, float x)
        {
            Transform part = new GameObject(partName).transform;
            part.SetParent(barRoot, false);
            part.localPosition = new Vector3(x, 0f, 0f);
            part.localScale = new Vector3(width, height, 1f); // 圖是 1 unit、pivot 在左端
            SpriteRenderer sr = part.gameObject.AddComponent<SpriteRenderer>();
            sr.sprite = barSprite;
            sr.color = color;
            sr.sortingOrder = order;
            return part;
        }

        private void UpdateDamageBar()
        {
            if (barFill == null) return;
            float ratio = Mathf.Clamp01(damageTaken / Mathf.Max(1f, interruptDamageThreshold));
            barFill.localScale = new Vector3(BarWidth * ratio, BarHeight, 1f);
        }

        private void FollowDamageBar()
        {
            if (barRoot == null || bossTransform == null) return;
            barRoot.position = bossTransform.position + new Vector3(-BarWidth * 0.5f, BarOffsetY, 0f);
        }

        private void LateUpdate()
        {
            FollowDamageBar();
        }

        private void OnDestroy()
        {
            EndChargeVisuals();
        }

        private IEnumerator ChargeRoutine()
        {
            while (chargeTimer < chargeDuration)
            {
                chargeTimer += Time.deltaTime;
                if (weakPointRenderer != null)
                {
                    float pulse = 0.65f + 0.35f * Mathf.Sin(Time.time * 18f);
                    weakPointRenderer.color = new Color(1f, 0.35f, 0.1f, pulse);
                }
                yield return null;
            }

            isCharging = false;
            EndChargeVisuals();

            TriggerShockwaveOnControlledTarget();
            RecordOverchargeResult("ShockwaveTriggered", interrupted: false, damageDealt: shockwaveDamage);
            OnShockwaveTriggered?.Invoke();

            yield return StartCoroutine(PostActionRecoveryRoutine());

            chargeCoroutine = null;
            OnSequenceFinished?.Invoke();
        }

        private IEnumerator StunRoutine()
        {
            ApplyBossStun(stunDuration);
            yield return new WaitForSeconds(stunDuration);

            chargeCoroutine = null;
            OnSequenceFinished?.Invoke();
        }

        private IEnumerator PostActionRecoveryRoutine()
        {
            float rec = Mathf.Max(0f, recoveryDuration);
            if (rec > 0f)
            {
                Debug.Log($"<color=yellow>[MX_Overcharge] 衝擊波後進入結束後搖（{rec:F1}s）</color>");
                yield return new WaitForSeconds(rec);
            }
        }

        private GameObject ResolveControlledTarget()
        {
            // 一律打在 PlayerController：收回時它帶著諾拉的受擊框（含招架）；放出時諾拉不受傷，打她等於沒傷害
            PlayerController player = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            if (player != null && player.gameObject.activeInHierarchy)
            {
                IDamageable playerDamageable = player.GetComponent<IDamageable>() ?? player.GetComponentInParent<IDamageable>();
                if (playerDamageable != null && playerDamageable.IsAlive)
                {
                    return playerDamageable is Component cComp ? cComp.gameObject : player.gameObject;
                }
            }

            return null;
        }

        private void TriggerShockwaveOnControlledTarget()
        {
            Debug.Log($"<color=red>[MX_Overcharge] 蓄力逾時未中斷！釋放衝擊波，對操控角色造成 {shockwaveDamage} 傷害！</color>");

            GameObject target = ResolveControlledTarget();
            if (target == null) return;

            GameObject attacker = bossTransform != null ? bossTransform.gameObject : gameObject;
            CombatHitInfo hitInfo = new CombatHitInfo(
                damage: shockwaveDamage,
                poiseDamage: 0f,
                hitStunDuration: 0.2f,
                sourceType: DamageSourceType.EnemyAttack,
                attacker: attacker,
                hitDirection: Vector2.zero,
                canBeParried: true,
                attackId: "MX_OVERCHARGE_SHOCKWAVE",
                hitPosition: target.transform.position
            );
            CombatHitUtility.SendHit(target, hitInfo);
        }

        private void ApplyBossStun(float duration)
        {
            if (bossController == null) return;

            bossController.ApplyStun(duration);
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 center = weakPointTransform != null ? weakPointTransform.position : transform.position;
            Gizmos.color = isCharging ? Color.red : Color.yellow;
            Gizmos.DrawWireSphere(center, weakPointRadius);

            float centerX = GetEffectiveArenaCenterX();
            float halfW = GetResolvedArenaHalfWidth();
            Vector3 leftPos = new Vector3(centerX - halfW, spawnYOffset, 0f);
            Vector3 rightPos = new Vector3(centerX + halfW, spawnYOffset, 0f);
            Gizmos.color = new Color(1f, 0.45f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(leftPos, 0.45f);
            Gizmos.DrawWireSphere(rightPos, 0.45f);
        }
    }
}