using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossAttackState : BossState
    {
        private enum SwingPhase
        {
            Telegraph,  // 預警
            ActiveHit,  // 判定
            Recovery    // 後搖
        }

        [System.Serializable]
        public class SwingSettings
        {
            [Header("節奏時間（秒）")]
            public float telegraphDuration = 0.6f;
            public float activeDuration = 0.2f;
            public float recoveryDuration = 0.8f;

            [Header("傷害與判定")]
            public float swingDamage = 15f;
            public float poiseDamage = 0f;
            public float swingHitStun = 0.2f;
            public Vector2 hitBoxSize = new Vector2(2f, 2f);
        }

        [Header("普攻可調參數")]
        [SerializeField] private SwingSettings settings = new SwingSettings();

        private SwingPhase currentPhase;
        private float phaseTimer;
        private float facingDirX = 1f;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public SwingSettings Settings => settings;

        public BossAttackState(BossController boss, SwingSettings customSettings = null)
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
            currentPhase = SwingPhase.Telegraph;
            phaseTimer = 0f;
            damagedTargets.Clear();
            // 出招當下決定面向，到後搖結束前都不轉身
            boss.FacePlayerNow();
            boss.SetFacingLocked(true);
            facingDirX = ResolveFacingDirectionX();
            Cue("swing", 0f, 0.6f / Mathf.Max(0.05f, settings.telegraphDuration));

            Debug.Log($"<color=orange>[Boss][OC_Swing] 預警開始 ({settings.telegraphDuration:F1}s)，朝向 {(facingDirX >= 0f ? "右" : "左")}，範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y}，傷害 {settings.swingDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            switch (currentPhase)
            {
                case SwingPhase.Telegraph:
                    if (phaseTimer >= settings.telegraphDuration)
                    {
                        currentPhase = SwingPhase.ActiveHit;
                        phaseTimer = 0f;
                        Cue("swing", 0.6f);
                        Debug.Log($"<color=red>[Boss][OC_Swing] 進入傷害判定 ({settings.activeDuration:F1}s)，範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y} 造成 {settings.swingDamage} 傷害</color>");
                        PerformSwingHitCheck();
                    }
                    break;

                case SwingPhase.ActiveHit:
                    PerformSwingHitCheck();
                    if (phaseTimer >= settings.activeDuration)
                    {
                        currentPhase = SwingPhase.Recovery;
                        phaseTimer = 0f;
                        Debug.Log($"<color=yellow>[Boss][OC_Swing] 判定結束，進入後搖 ({settings.recoveryDuration:F1}s)</color>");
                    }
                    break;

                case SwingPhase.Recovery:
                    if (phaseTimer >= settings.recoveryDuration)
                    {
                        boss.BeginSwingMoveCooldown();
                        boss.NotifyAttackCompleted(this);
                        if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                        {
                            boss.StateMachine.ChangeState(boss.IdleState);
                        }
                    }
                    break;
            }
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private float ResolveFacingDirectionX()
        {
            if (boss != null)
            {
                return boss.GetFacingSignX();
            }

            return 1f;
        }

        private Vector2 GetSwingBoxCenter()
        {
            Vector2 origin = boss.transform.position;
            return origin + new Vector2(facingDirX * (settings.hitBoxSize.x * 0.5f), 0f);
        }

        private void PerformSwingHitCheck()
        {
            Vector2 center = GetSwingBoxCenter();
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
                    damage: settings.swingDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.swingHitStun,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(facingDirX, 0f),
                    canBeParried: true,
                    attackId: "OC_SWING",
                    hitPosition: targetRoot.transform.position
                );
                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][OC_Swing] 命中 {targetRoot.name}，造成 {settings.swingDamage} 點傷害</color>");
            }
        }
    }
}