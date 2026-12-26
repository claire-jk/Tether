using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBoltState : BossState
    {
        private enum BoltPhase
        {
            Charging,   // 蓄力
            Active,     // 判定
            Recovery    // 後搖
        }

        [System.Serializable]
        public class BoltSettings
        {
            [Header("節奏時間（秒）")]
            public float chargeDuration = 0.3f;
            public float activeDuration = 0.5f;
            public float recoveryDuration = 0.25f;

            [Header("傷害與判定")]
            public float boltDamage = 25f;
            public float poiseDamage = 0f;
            public float boltHitStun = 0.2f;
            public Vector2 hitBoxSize = new Vector2(3f, 2f);
        }

        [Header("扣栓槍可調參數")]
        [SerializeField] private BoltSettings settings = new BoltSettings();

        private BoltPhase currentPhase;
        private float phaseTimer;
        private float facingDirX = 1f;
        private bool chainToBackhandOnComplete;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BoltSettings Settings => settings;

        public BossBoltState(BossController boss, BoltSettings customSettings = null)
            : base(boss, BossStateType.Attack)
        {
            if (customSettings != null)
            {
                settings = customSettings;
            }
        }

        public void SetChainToBackhand(bool chain)
        {
            chainToBackhandOnComplete = chain;
        }

        public override void Enter()
        {
            base.Enter();
            currentPhase = BoltPhase.Charging;
            phaseTimer = 0f;
            damagedTargets.Clear();

            boss.SetFacingLocked(true);
            facingDirX = ResolveFacingDirectionX();
            Cue("bolt", 0f, 0.3f / Mathf.Max(0.05f, settings.chargeDuration));

            Debug.Log($"<color=cyan>[Boss][OC_Bolt] 蓄力開始 ({settings.chargeDuration:F1}s)，判定 {settings.activeDuration:F1}s，後搖 {settings.recoveryDuration:F2}s，範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y}，傷害 {settings.boltDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            if (currentPhase == BoltPhase.Charging && phaseTimer >= settings.chargeDuration)
            {
                currentPhase = BoltPhase.Active;
                phaseTimer = 0f;
                Cue("bolt", 0.3f);
                Debug.Log($"<color=cyan>[Boss][OC_Bolt] 進入判定階段 ({settings.activeDuration:F1}s)，中心 {GetBoltBoxCenter()}，範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y}</color>");
                PerformBoltHitCheck();
            }
            else if (currentPhase == BoltPhase.Active)
            {
                PerformBoltHitCheck();
                if (phaseTimer >= settings.activeDuration)
                {
                    currentPhase = BoltPhase.Recovery;
                    phaseTimer = 0f;
                    Cue("bolt_recover");
                }
            }
            else if (currentPhase == BoltPhase.Recovery && phaseTimer >= settings.recoveryDuration)
            {
                bool shouldChainBackhand = chainToBackhandOnComplete;
                chainToBackhandOnComplete = false;

                if (shouldChainBackhand && boss.IsAlive && !boss.IsInBreakdown && !boss.HasPendingPhaseTransition && !boss.IsInvulnerable)
                {
                    boss.ChainIntoBackhandFromOpeningCombo();
                }
                else
                {
                    boss.NotifyAttackCompleted(this);
                    if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                    {
                        boss.StateMachine.ChangeState(boss.IdleState);
                    }
                }
            }
        }

        public override void Exit()
        {
            base.Exit();
            chainToBackhandOnComplete = false;
            boss.SetFacingLocked(false);
        }

        private float ResolveFacingDirectionX()
        {
            if (boss.PlayerTransform != null)
            {
                float dx = boss.PlayerTransform.position.x - boss.transform.position.x;
                if (Mathf.Abs(dx) > 0.01f)
                {
                    float sign = Mathf.Sign(dx);
                    if (boss.SpriteRenderer != null)
                    {
                        boss.SpriteRenderer.flipX = sign > 0f;
                    }
                    return sign;
                }
            }

            return boss.GetFacingSignX();
        }

        private Vector2 GetBoltBoxCenter()
        {
            return (Vector2)boss.transform.position + new Vector2(facingDirX * (settings.hitBoxSize.x * 0.5f), 0f);
        }

        private void PerformBoltHitCheck()
        {
            Vector2 center = GetBoltBoxCenter();
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, settings.hitBoxSize, 0f);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                if (!BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject targetRoot, out IDamageable damageable))
                    continue;
                if (damagedTargets.Contains(targetRoot)) continue;

                damagedTargets.Add(targetRoot);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: settings.boltDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.boltHitStun,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(facingDirX, 0f),
                    canBeParried: true,
                    attackId: "OC_BOLT",
                    hitPosition: targetRoot.transform.position
                );
                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][OC_Bolt] 命中 {targetRoot.name}，造成 {settings.boltDamage} 點傷害</color>");
            }
        }
    }
}