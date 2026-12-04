using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossHarvestState : BossState
    {
        private enum HarvestPhase
        {
            DashingToStopPoint,
            TurnAndAim,
            BoltActionShot,
            Recovery
        }

        private readonly float stopDistanceInFrontOfPlayer = 1.5f; // 停在玩家前 1.5 unit
        private readonly float dashSpeed = 16f;
        private readonly float turnDuration = 0.2f;
        private readonly float shotWindup = 0.25f;
        private readonly float recoveryDuration = 0.35f;
        private readonly float shotDamage = 25f;
        private readonly Vector2 shotBoxSize = new Vector2(4.5f, 1.6f);

        private HarvestPhase phase;
        private float timer;
        private float dashDirX;
        private float aimDirX;
        private bool hasFiredShot;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossHarvestState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            hasFiredShot = false;
            damagedTargets.Clear();
            boss.SetFacingLocked(true);

            float targetStopX = GetStopTargetX();
            float dx = targetStopX - boss.transform.position.x;

            if (Mathf.Abs(dx) > 0.05f)
            {
                dashDirX = Mathf.Sign(dx);
                ApplyFlipX(dashDirX);
                phase = HarvestPhase.DashingToStopPoint;
                Debug.Log($"<color=orange>[Boss][Harvest] 材料採集衝刺中，目標停在玩家前 {stopDistanceInFrontOfPlayer:F1} unit</color>");
            }
            else
            {
                phase = HarvestPhase.TurnAndAim;
                timer = 0f;
                aimDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(aimDirX);
                Debug.Log("<color=orange>[Boss][Harvest] 已在目標停點附近，準備轉身接扣栓槍</color>");
            }
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == HarvestPhase.TurnAndAim && timer >= turnDuration)
            {
                aimDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(aimDirX);
                phase = HarvestPhase.BoltActionShot;
                timer = 0f;
                Debug.Log("<color=yellow>[Boss][Harvest] 轉身完成，扣栓槍瞄準中...</color>");
            }
            else if (phase == HarvestPhase.BoltActionShot && timer >= shotWindup)
            {
                if (!hasFiredShot)
                {
                    hasFiredShot = true;
                    ExecuteBoltActionShot();
                }
                phase = HarvestPhase.Recovery;
                timer = 0f;
            }
            else if (phase == HarvestPhase.Recovery && timer >= recoveryDuration)
            {
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (phase != HarvestPhase.DashingToStopPoint) return;

            float targetStopX = GetStopTargetX();
            float remaining = targetStopX - boss.transform.position.x;

            if (Mathf.Abs(remaining) <= 0.05f || Mathf.Sign(remaining) != dashDirX)
            {
                boss.transform.position = new Vector3(targetStopX, boss.transform.position.y, boss.transform.position.z);
                phase = HarvestPhase.TurnAndAim;
                timer = 0f;
                aimDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(aimDirX);
                return;
            }

            float step = Mathf.Min(dashSpeed * Time.fixedDeltaTime, Mathf.Abs(remaining));
            boss.transform.position += new Vector3(dashDirX * step, 0f, 0f);
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private float GetStopTargetX()
        {
            if (boss.PlayerTransform == null)
            {
                return boss.transform.position.x + boss.GetFacingSignX() * stopDistanceInFrontOfPlayer;
            }

            float playerX = boss.PlayerTransform.position.x;
            float sideFromPlayer = boss.transform.position.x >= playerX ? 1f : -1f;
            return playerX + sideFromPlayer * stopDistanceInFrontOfPlayer;
        }

        private float ResolveDirTowardPlayerX()
        {
            if (boss.PlayerTransform != null)
            {
                float dx = boss.PlayerTransform.position.x - boss.transform.position.x;
                if (Mathf.Abs(dx) > 0.01f)
                {
                    return Mathf.Sign(dx);
                }
            }
            return boss.GetFacingSignX();
        }

        private void ApplyFlipX(float dirX)
        {
            if (boss.SpriteRenderer != null && Mathf.Abs(dirX) > 0.01f)
            {
                boss.SpriteRenderer.flipX = dirX > 0f;
            }
        }

        private void ExecuteBoltActionShot()
        {
            aimDirX = ResolveDirTowardPlayerX();
            ApplyFlipX(aimDirX);

            Vector2 center = (Vector2)boss.transform.position + new Vector2(aimDirX * (shotBoxSize.x * 0.5f), 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, shotBoxSize, 0f);

            Debug.Log($"<color=red>[Boss][Harvest 扣栓槍] 開火！方向 {(aimDirX > 0f ? "右" : "左")}，傷害 {shotDamage}</color>");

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
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: shotDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(aimDirX, 0f),
                    canBeParried: true,
                    attackId: "BOSS_HARVEST_BOLTACTION",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Harvest 扣栓槍] 命中 {targetRoot.name}，造成 {shotDamage} 傷害</color>");
            }
        }
    }
}