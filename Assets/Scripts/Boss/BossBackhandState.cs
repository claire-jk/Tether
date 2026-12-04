using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBackhandState : BossState
    {
        private readonly float attackDelay = 0.2f;       // 預警／出招延遲 0.2s
        private readonly float recoveryDuration = 0.4f; // 後搖時間 0.4s
        private readonly float hitRadius = 2.5f;        // 判定半徑 2.5
        private readonly float backhandDamage = 20f;    // 傷害 20
        private readonly float knockbackDistance = 2.5f;

        private float timer;
        private bool hitChecked = false;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossBackhandState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            hitChecked = false;
            damagedTargets.Clear();
            boss.SetFacingLocked(true);
            Debug.Log($"<color=orange>[Boss][OC_Backhand] 發動屠夫擊／回手掏！鎖定轉向，延遲 {attackDelay:F1}s 後判定半徑 {hitRadius:F1}，傷害 {backhandDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (timer >= attackDelay && !hitChecked)
            {
                hitChecked = true;
                ExecuteBackhandHit();
            }

            if (timer >= attackDelay + recoveryDuration)
            {
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private void ExecuteBackhandHit()
        {
            Vector2 origin = boss.transform.position;
            Collider2D[] hits = Physics2D.OverlapCircleAll(origin, hitRadius);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>();
                if (damageable == null) damageable = col.GetComponentInParent<IDamageable>();
                if (damageable == null) continue;

                GameObject targetRoot = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (damagedTargets.Contains(targetRoot)) continue;

                damagedTargets.Add(targetRoot);

                Vector2 dir = (Vector2)targetRoot.transform.position - origin;
                if (dir.sqrMagnitude <= 0.0001f)
                {
                    dir = new Vector2(boss.GetFacingSignX(), 0f);
                }
                else
                {
                    dir.Normalize();
                }

                Rigidbody2D targetRb = col.attachedRigidbody != null ? col.attachedRigidbody : targetRoot.GetComponent<Rigidbody2D>();
                if (targetRb != null)
                {
                    targetRb.position += dir * knockbackDistance;
                }
                else
                {
                    targetRoot.transform.position += (Vector3)(dir * knockbackDistance);
                }

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: backhandDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: dir,
                    canBeParried: true,
                    attackId: "OC_BACKHAND",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>★★ [OC_Backhand] 透過 CombatHitUtility 命中 {targetRoot.name}！造成 {backhandDamage} 傷害與 {knockbackDistance:F1} 擊退 ★★</color>");
            }
        }
    }
}