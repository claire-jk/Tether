using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBackhandState : BossState
    {
        private enum BackhandPhase
        {
            Warning,    // 預警
            Active,     // 判定（背後）
            Recovery    // 後搖
        }

        [System.Serializable]
        public class BackhandSettings
        {
            [Header("節奏時間（秒）")]
            public float warningDuration = 0.3f;
            public float activeDuration = 0.2f;
            public float recoveryDuration = 2.0f;

            [Header("傷害與判定")]
            public float backhandDamage = 20f;
            public float poiseDamage = 0f;
            public float hitStunDuration = 0.2f;
            public Vector2 hitBoxSize = new Vector2(2f, 2f);
            public float backOffsetExtra = 0.5f;
        }

        [Header("回手掏可調參數")]
        [SerializeField] private BackhandSettings settings = new BackhandSettings();

        private BackhandPhase currentPhase;
        private float phaseTimer;
        private float facingDirX = 1f;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BackhandSettings Settings => settings;
        /// <summary>單獨出招時設為 true：掃向玩家那一側。開場連招維持掃原本的身後。</summary>
        public bool AimAtPlayer { get; set; }

        public BossBackhandState(BossController boss, BackhandSettings customSettings = null)
            : base(boss, BossStateType.Attack)
        {
            if (customSettings != null)
            {
                settings = customSettings;
            }
        }

        public override void Enter()
        {
            base.Enter();
            currentPhase = BackhandPhase.Warning;
            phaseTimer = 0f;
            damagedTargets.Clear();

            boss.SetFacingLocked(true);
            facingDirX = ResolveFacingDirectionX();

            // 轉身攻擊：進招就轉過去；判定仍用進招前的方向計算，範圍維持在原本的身後
            if (boss.SpriteRenderer != null)
            {
                boss.SpriteRenderer.flipX = facingDirX < 0f;
            }
            Cue("backhand", 0f, 0.3f / Mathf.Max(0.05f, settings.warningDuration));

            Debug.Log($"<color=orange>[Boss][OC_Backhand] 預警開始 ({settings.warningDuration:F1}s)，判定 {settings.activeDuration:F1}s（範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y}），後搖 {settings.recoveryDuration:F1}s，傷害 {settings.backhandDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            if (currentPhase == BackhandPhase.Warning && phaseTimer >= settings.warningDuration)
            {
                currentPhase = BackhandPhase.Active;
                phaseTimer = 0f;
                Cue("backhand", 0.3f);
                Debug.Log($"<color=orange>[Boss][OC_Backhand] 進入判定階段 ({settings.activeDuration:F1}s)，中心 {GetBackHitBoxCenter()}，範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y}</color>");
                PerformBackhandHitCheck();
            }
            else if (currentPhase == BackhandPhase.Active)
            {
                PerformBackhandHitCheck();
                if (phaseTimer >= settings.activeDuration)
                {
                    currentPhase = BackhandPhase.Recovery;
                    phaseTimer = 0f;
                }
            }
            else if (currentPhase == BackhandPhase.Recovery && phaseTimer >= settings.recoveryDuration)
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
            AimAtPlayer = false;
        }

        private float ResolveFacingDirectionX()
        {
            // 判定打在 facing 的反側，所以要掃到玩家就取反方向
            if (AimAtPlayer && boss.PlayerTransform != null)
            {
                float dx = boss.PlayerTransform.position.x - boss.transform.position.x;
                if (Mathf.Abs(dx) > 0.01f) return -Mathf.Sign(dx);
            }

            float sign = boss.GetFacingSignX();
            return Mathf.Abs(sign) > 0.01f ? Mathf.Sign(sign) : 1f;
        }

        private Vector2 GetBackHitBoxCenter()
        {
            float backDirX = -facingDirX;
            return (Vector2)boss.transform.position + new Vector2(backDirX * (settings.hitBoxSize.x * 0.5f + settings.backOffsetExtra), 0f);
        }

        private void PerformBackhandHitCheck()
        {
            Vector2 center = GetBackHitBoxCenter();
            Vector2 backDir = new Vector2(-facingDirX, 0f);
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
                    damage: settings.backhandDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.hitStunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: backDir,
                    canBeParried: true,
                    attackId: "OC_BACKHAND",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>★★ [OC_Backhand] 背後 {settings.hitBoxSize.x}x{settings.hitBoxSize.y} 命中 {targetRoot.name}！造成 {settings.backhandDamage} 傷害 ★★</color>");
            }
        }
    }
}