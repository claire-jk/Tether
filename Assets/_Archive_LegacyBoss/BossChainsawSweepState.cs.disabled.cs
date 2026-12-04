using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public enum SweepType
    {
        Low, // 下段掃腿 (需跳躍避開)
        High // 上段橫掃 (需蹲下/衝刺避開)
    }

    public class BossChainsawSweepState : BossState
    {
        private readonly SweepType sweepType;
        private readonly float windupDuration = 0.8f;   // 前搖預警時間
        private readonly float attackDuration = 0.3f;   // 攻擊判定持續時間
        private readonly float recoveryDuration = 0.6f; // 後搖冷卻時間
        private readonly float sweepDamage = 25f;       // 橫掃傷害 25

        private float stateTimer;
        private bool hasAttacked = false;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossChainsawSweepState(BossController boss, SweepType type) : base(boss, BossStateType.Attack)
        {
            this.sweepType = type;
        }

        public override void Enter()
        {
            base.Enter();
            stateTimer = 0f;
            hasAttacked = false;
            damagedTargets.Clear();
            Debug.Log($"<color=orange>[Boss] 進入電鋸橫掃預備 ({sweepType})！前搖 {windupDuration:F1}s 警報中...</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            stateTimer += Time.deltaTime;

            if (stateTimer < windupDuration)
            {
                // 可在此處發送事件觸發視覺 Warning UI / 特效
            }
            else if (stateTimer < windupDuration + attackDuration && !hasAttacked)
            {
                hasAttacked = true;
                ExecuteSweepHit();
            }
            else if (stateTimer >= windupDuration + attackDuration + recoveryDuration)
            {
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        private float GetFlipXFacingSign()
        {
            SpriteRenderer sr = boss.SpriteRenderer != null ? boss.SpriteRenderer : boss.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                return sr.flipX ? 1f : -1f;
            }

            return boss.transform.localScale.x >= 0f ? 1f : -1f;
        }

        private void ExecuteSweepHit()
        {
            float facingSign = GetFlipXFacingSign();
            Vector2 attackOrigin = boss.transform.position;
            Vector2 attackSize = new Vector2(3.5f, sweepType == SweepType.Low ? 1.0f : 1.8f);
            Vector2 attackOffset = new Vector2(facingSign * 1.5f, sweepType == SweepType.Low ? -0.5f : 0.5f);
            Vector2 boxCenter = attackOrigin + attackOffset;

            Debug.Log($"<color=red>★★ [Boss] 電鋸橫掃發動 ({sweepType}，朝向 {(facingSign > 0f ? "右" : "左")})！範圍 {attackSize.x}x{attackSize.y}，傷害 {sweepDamage} ★★</color>");

            Collider2D[] hits = Physics2D.OverlapBoxAll(boxCenter, attackSize, 0f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D hit = hits[i];
                if (hit == null) continue;
                if (hit.gameObject == boss.gameObject || hit.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = hit.GetComponent<IDamageable>();
                if (damageable == null) damageable = hit.GetComponentInParent<IDamageable>();
                if (damageable == null) continue;

                GameObject targetRoot = damageable is Component comp ? comp.gameObject : hit.gameObject;
                if (damagedTargets.Contains(targetRoot)) continue;

                damagedTargets.Add(targetRoot);
                Vector2 hitDir = ((Vector2)targetRoot.transform.position - attackOrigin).normalized;
                if (hitDir.sqrMagnitude <= 0.0001f) hitDir = new Vector2(facingSign, 0f);

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: sweepDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: hitDir,
                    canBeParried: true,
                    attackId: $"BOSS_SWEEP_{sweepType.ToString().ToUpper()}",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss 橫掃] 透過 CombatHitUtility 命中 {targetRoot.name}，造成 {sweepDamage} 點傷害</color>");
            }
        }
    }
}