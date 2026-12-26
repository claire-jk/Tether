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
        private PartnerController cachedPartner;
        private bool isCharging = false;
        private bool isWeakPointBroken = false;
        private bool hasLoggedOverchargeResult = false;
        private float chargeTimer = 0f;
        private Coroutine chargeCoroutine;
        private readonly List<GameObject> spawnedMinions = new List<GameObject>();

        public bool IsCharging => isCharging;
        /// <summary>整招還沒結束：包含衝擊波後搖，或被中斷後的僵直。</summary>
        public bool IsSequenceRunning => chargeCoroutine != null;
        public float ChargeProgress => chargeDuration > 0f ? Mathf.Clamp01(chargeTimer / chargeDuration) : 0f;

        public event Action OnChargeStarted;
        public event Action OnWeakPointInterrupted;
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
            isWeakPointBroken = false;
            hasLoggedOverchargeResult = false;
            chargeTimer = 0f;

            SpawnMinionsOnBothSides();
            SetWeakPointActive(true);
            // 弱點標示：圈起老卡爾，黃色由中心填滿的瞬間放出衝擊波
            if (weakPointTransform != null) ExplosionRangeVisual.WeakPoint(weakPointTransform, WeakPointOffset, weakPointRadius, chargeDuration);
            OnChargeStarted?.Invoke();
            Debug.Log($"<color=orange>[MX_Overcharge] 過載扣栓槍開始蓄力（{chargeDuration:F1} 秒），場地寬 {GetEffectiveArenaWidth():F2}（半寬 {GetResolvedArenaHalfWidth():F2}）左右兩端各生成 1 隻小怪，弱點僅可被夥伴球破壞！</color>");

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
            SetWeakPointActive(false);

            if (wasCharging && !hasLoggedOverchargeResult)
            {
                RecordOverchargeResult("Stopped", interrupted: isWeakPointBroken, damageDealt: 0f);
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

        /// <summary>
        /// 外部碰撞／夥伴球命中弱點時呼叫此方法。只有「夥伴球」能破壞弱點。
        /// </summary>
        public bool TryHitWeakPoint(GameObject attacker, DestructionSourceFlags sourceFlag = DestructionSourceFlags.PartnerBallFlight)
        {
            if (!isCharging || isWeakPointBroken) return false;
            if (!IsPartnerBallSource(attacker, sourceFlag))
            {
                Debug.Log("<color=gray>[MX_Overcharge] 弱點只能被夥伴球破壞，其他攻擊無效。</color>");
                return false;
            }

            isWeakPointBroken = true;
            isCharging = false;

            if (chargeCoroutine != null)
            {
                StopCoroutine(chargeCoroutine);
                chargeCoroutine = null;
            }

            SetWeakPointActive(false);
            RecordOverchargeResult("InterruptedByPartnerBall", interrupted: true, damageDealt: 0f);
            OnWeakPointInterrupted?.Invoke();
            Debug.Log($"<color=green>[MX_Overcharge] 弱點被夥伴球擊破！中斷蓄力並進入 {stunDuration:F1} 秒僵直（結束後直接完成本招，無後搖）。</color>");

            chargeCoroutine = StartCoroutine(StunRoutine());
            return true;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other != null)
            {
                TryHitWeakPoint(other.gameObject, DestructionSourceFlags.PartnerBallFlight);
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (collision != null && collision.gameObject != null)
            {
                TryHitWeakPoint(collision.gameObject, DestructionSourceFlags.PartnerBallFlight);
            }
        }

        /// <summary>弱點在老卡爾身上，這個腳本所在的物件沒有碰撞框，收不到碰撞事件，所以用距離判斷。</summary>
        private bool IsPartnerBallAtWeakPoint(out GameObject ball)
        {
            ball = null;
            if (cachedPartner == null) cachedPartner = UnityEngine.Object.FindAnyObjectByType<PartnerController>();
            if (cachedPartner == null || !cachedPartner.IsBallFlying) return false;

            Vector2 center = (Vector2)(weakPointTransform != null ? weakPointTransform.position : transform.position) + WeakPointOffset;
            if (Vector2.Distance(cachedPartner.transform.position, center) > weakPointRadius) return false;
            ball = cachedPartner.gameObject;
            return true;
        }

        private static bool IsPartnerBallSource(GameObject obj, DestructionSourceFlags sourceFlag)
        {
            if ((sourceFlag & DestructionSourceFlags.PartnerBallFlight) != 0)
            {
                if (obj == null) return true;
                if (obj.GetComponent<OC_Overcharge>() != null || obj.GetComponentInParent<OC_Overcharge>() != null)
                {
                    return true;
                }
            }

            if (obj == null) return false;

            if (obj.GetComponent<PartnerController>() != null || obj.GetComponentInParent<PartnerController>() != null)
            {
                return true;
            }

            return false;
        }

        private IEnumerator ChargeRoutine()
        {
            while (chargeTimer < chargeDuration)
            {
                if (isWeakPointBroken) yield break;
                if (IsPartnerBallAtWeakPoint(out GameObject ball) && TryHitWeakPoint(ball)) yield break;

                chargeTimer += Time.deltaTime;
                if (weakPointRenderer != null)
                {
                    float pulse = 0.65f + 0.35f * Mathf.Sin(Time.time * 18f);
                    weakPointRenderer.color = new Color(1f, 0.35f, 0.1f, pulse);
                }
                yield return null;
            }

            isCharging = false;
            SetWeakPointActive(false);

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
            SwitchManager switchMgr = UnityEngine.Object.FindAnyObjectByType<SwitchManager>();
            if (switchMgr != null && switchMgr.currentState == GameControlState.Deployed)
            {
                PartnerController partner = UnityEngine.Object.FindAnyObjectByType<PartnerController>();
                if (partner != null && partner.gameObject.activeInHierarchy)
                {
                    IDamageable partnerDamageable = partner.GetComponent<IDamageable>() ?? partner.GetComponentInParent<IDamageable>();
                    if (partnerDamageable != null && partnerDamageable.IsAlive)
                    {
                        return partnerDamageable is Component pComp ? pComp.gameObject : partner.gameObject;
                    }
                }
            }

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