using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossHarvestState : BossState
    {
        private enum HarvestPhase
        {
            DashWindup,
            Dashing,
            BoltWarning,
            BoltActiveHit,
            Recovery
        }

        private readonly float dashWindupDuration = 0.5f;
        private readonly float dashDuration = 0.4f;
        private readonly float dashSpeed = 16f;
        private readonly float boltWarningDuration = 0.3f;
        private readonly float boltHitDuration = 0.5f;
        private readonly float recoveryDuration = 1.5f;
        private readonly float shotDamage = 25f;
        private readonly Vector2 boltBoxSize = new Vector2(3.0f, 2.0f);
        private readonly Vector2 bagBreakBoxSize = new Vector2(1.8f, 1.8f);

        private HarvestPhase phase;
        private float timer;
        private float dashDirX;
        private float aimDirX;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();
        private readonly HashSet<GameObject> brokenBags = new HashSet<GameObject>();

        public BossHarvestState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            damagedTargets.Clear();
            brokenBags.Clear();
            boss.SetFacingLocked(true);

            dashDirX = ResolveDirTowardPlayerX();
            aimDirX = dashDirX;
            ApplyFlipX(dashDirX);
            phase = HarvestPhase.DashWindup;

            Debug.Log($"<color=orange>[Boss][Harvest] 材料採集啟動：衝刺預備 {dashWindupDuration:F1}s + 衝刺 {dashDuration:F1}s（撞破屍袋）-> OC_Bolt（預警 {boltWarningDuration:F1}s / 判定 {boltHitDuration:F1}s / {shotDamage} 傷 / {boltBoxSize.x}x{boltBoxSize.y}）-> 後搖 {recoveryDuration:F1}s</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == HarvestPhase.DashWindup && timer >= dashWindupDuration)
            {
                phase = HarvestPhase.Dashing;
                timer = 0f;
                dashDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(dashDirX);
                BreakOverlappingBags();
            }
            else if (phase == HarvestPhase.Dashing && timer >= dashDuration)
            {
                phase = HarvestPhase.BoltWarning;
                timer = 0f;
                aimDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(aimDirX);
                Debug.Log($"<color=yellow>[Boss][Harvest] 衝刺結束，OC_Bolt 預警中（{boltWarningDuration:F1}s）...</color>");
            }
            else if (phase == HarvestPhase.BoltWarning && timer >= boltWarningDuration)
            {
                phase = HarvestPhase.BoltActiveHit;
                timer = 0f;
                damagedTargets.Clear();
                aimDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(aimDirX);
                ExecuteBoltShot();
            }
            else if (phase == HarvestPhase.BoltActiveHit)
            {
                ExecuteBoltShot();
                if (timer >= boltHitDuration)
                {
                    phase = HarvestPhase.Recovery;
                    timer = 0f;
                }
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

            if (phase != HarvestPhase.Dashing) return;

            float step = dashSpeed * Time.fixedDeltaTime;
            Vector3 nextPos = boss.transform.position + new Vector3(dashDirX * step, 0f, 0f);
            if (!IsSafePosition(nextPos)) return;

            boss.transform.position = nextPos;
            BreakOverlappingBags();
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private static bool IsSafePosition(Vector3 pos)
        {
            return float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z) && Mathf.Abs(pos.y) < 10000f;
        }

        private void BreakOverlappingBags()
        {
            Collider2D[] hits = Physics2D.OverlapBoxAll(boss.transform.position, bagBreakBoxSize, 0f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;

                OC_Bag bag = col.GetComponent<OC_Bag>() ?? col.GetComponentInParent<OC_Bag>();
                if (bag == null || !bag.IsAlive || brokenBags.Contains(bag.gameObject)) continue;

                brokenBags.Add(bag.gameObject);
                if (bag is IExplodable explodable)
                {
                    explodable.Explode();
                }
                else
                {
                    bag.gameObject.SetActive(false);
                }
                Debug.Log($"<color=cyan>[Boss][Harvest] 衝刺撞破屍袋 {bag.gameObject.name}</color>");
            }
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

        private void ExecuteBoltShot()
        {
            Vector2 center = (Vector2)boss.transform.position + new Vector2(aimDirX * (boltBoxSize.x * 0.5f), 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, boltBoxSize, 0f);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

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
                    attackId: "BOSS_HARVEST_BOLT",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Harvest OC_Bolt] 命中 {targetRoot.name}，造成 {shotDamage} 傷害</color>");
            }
        }
    }
}