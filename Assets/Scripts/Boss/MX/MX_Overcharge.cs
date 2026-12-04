using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Overcharge : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private Transform bossTransform;
        [SerializeField] private Transform weakPointTransform;

        [Header("過載扣栓槍參數")]
        [SerializeField] private float chargeDuration = 4.0f;       // 蓄力 4 秒
        [SerializeField] private float stunDuration = 3.0f;         // 中斷後僵直 3 秒
        [SerializeField] private float shockwaveDamage = 35f;       // 全場衝擊波 35 傷害
        [SerializeField] private float weakPointRadius = 1.2f;

        [Header("弱點視覺表現（選填）")]
        [SerializeField] private GameObject weakPointVisual;
        [SerializeField] private SpriteRenderer weakPointRenderer;

        private bool isCharging = false;
        private bool isWeakPointBroken = false;
        private float chargeTimer = 0f;
        private Coroutine chargeCoroutine;

        public bool IsCharging => isCharging;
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

        [ContextMenu("測試：啟動過載扣栓槍")]
        public void StartOverchargeSequence()
        {
            if (isCharging) return;

            StopSequence();
            isCharging = true;
            isWeakPointBroken = false;
            chargeTimer = 0f;

            SetWeakPointActive(true);
            OnChargeStarted?.Invoke();
            Debug.Log($"<color=orange>[MX_Overcharge] 過載扣栓槍開始蓄力（{chargeDuration:F1} 秒），弱點僅可被夥伴球破壞！</color>");

            chargeCoroutine = StartCoroutine(ChargeRoutine());
        }

        public void StopSequence()
        {
            if (chargeCoroutine != null)
            {
                StopCoroutine(chargeCoroutine);
                chargeCoroutine = null;
            }
            isCharging = false;
            SetWeakPointActive(false);
        }

        private void SetWeakPointActive(bool active)
        {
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
        public bool TryHitWeakPoint(GameObject attacker)
        {
            if (!isCharging || isWeakPointBroken) return false;
            if (!IsPartnerOrb(attacker))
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
            OnWeakPointInterrupted?.Invoke();
            Debug.Log($"<color=green>[MX_Overcharge] 弱點被夥伴球擊破！中斷蓄力並進入 {stunDuration:F1} 秒僵直。</color>");

            chargeCoroutine = StartCoroutine(StunRoutine());
            return true;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other != null)
            {
                TryHitWeakPoint(other.gameObject);
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (collision != null && collision.gameObject != null)
            {
                TryHitWeakPoint(collision.gameObject);
            }
        }

        private static bool IsPartnerOrb(GameObject obj)
        {
            if (obj == null) return false;

            string nameLower = obj.name.ToLowerInvariant();
            if (nameLower.Contains("partner") || nameLower.Contains("orb") || nameLower.Contains("nora") || nameLower.Contains("夥伴"))
            {
                return true;
            }

            MonoBehaviour[] behaviours = obj.GetComponentsInParent<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;
                string typeName = mb.GetType().Name.ToLowerInvariant();
                if (typeName.Contains("partner") || typeName.Contains("orb") || typeName.Contains("overcharge"))
                {
                    return true;
                }
            }

            return false;
        }

        private IEnumerator ChargeRoutine()
        {
            while (chargeTimer < chargeDuration)
            {
                if (isWeakPointBroken) yield break;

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
            chargeCoroutine = null;

            TriggerFullArenaShockwave();
            OnShockwaveTriggered?.Invoke();
            OnSequenceFinished?.Invoke();
        }

        private IEnumerator StunRoutine()
        {
            ApplyBossStun(stunDuration);
            yield return new WaitForSeconds(stunDuration);

            chargeCoroutine = null;
            OnSequenceFinished?.Invoke();
        }

        private void TriggerFullArenaShockwave()
        {
            Debug.Log($"<color=red>[MX_Overcharge] 蓄力逾時未中斷！釋放全場衝擊波，造成 {shockwaveDamage} 傷害！</color>");

            GameObject[] candidates = FindObjectsByType<GameObject>();
            for (int i = 0; i < candidates.Length; i++)
            {
                GameObject go = candidates[i];
                if (go == null) continue;

                string lower = go.name.ToLowerInvariant();
                if (lower.Contains("player") || lower.Contains("penelope") || lower.Contains("佩妮洛普"))
                {
                    ApplyDamageToTarget(go, shockwaveDamage);
                }
            }
        }

        private void ApplyBossStun(float duration)
        {
            if (bossController == null) return;

            Type t = bossController.GetType();
            string[] stunMethods = { "ApplyStun", "SetStunned", "EnterStagger", "TriggerStagger" };

            for (int i = 0; i < stunMethods.Length; i++)
            {
                MethodInfo mFloat = t.GetMethod(
                    stunMethods[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(float) },
                    null
                );
                if (mFloat != null)
                {
                    mFloat.Invoke(bossController, new object[] { duration });
                    return;
                }

                MethodInfo mVoid = t.GetMethod(
                    stunMethods[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null
                );
                if (mVoid != null)
                {
                    mVoid.Invoke(bossController, null);
                    return;
                }
            }
        }

        private static void ApplyDamageToTarget(GameObject target, float damage)
        {
            MonoBehaviour[] behaviours = target.GetComponentsInChildren<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;

                MethodInfo takeDmgFloat = mb.GetType().GetMethod(
                    "TakeDamage",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(float) },
                    null
                );
                if (takeDmgFloat != null)
                {
                    takeDmgFloat.Invoke(mb, new object[] { damage });
                    return;
                }

                MethodInfo takeDmgInt = mb.GetType().GetMethod(
                    "TakeDamage",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(int) },
                    null
                );
                if (takeDmgInt != null)
                {
                    takeDmgInt.Invoke(mb, new object[] { Mathf.RoundToInt(damage) });
                    return;
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 center = weakPointTransform != null ? weakPointTransform.position : transform.position;
            Gizmos.color = isCharging ? Color.red : Color.yellow;
            Gizmos.DrawWireSphere(center, weakPointRadius);
        }
    }
}