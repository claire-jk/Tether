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
        private readonly float dashSpeed = 16f;
        private readonly float stopDistanceInFront = 1.5f;
        private readonly float maxDashDuration = 2.0f;
        private readonly float dashDamage = 15f;
        private readonly float dashHitRadius = 1.6f;
        private readonly float boltWarningDuration = 0.3f;
        private readonly float boltHitDuration = 0.5f;
        private readonly float recoveryDuration = 1.5f;
        private readonly float shotDamage = 25f;
        private readonly Vector2 boltBoxSize = new Vector2(3.0f, 2.0f);
        private readonly Vector2 bagBreakBoxSize = new Vector2(1.8f, 1.8f);

        private HarvestPhase phase;
        private float timer;
        private float dashTimer;
        private float dashDirX;
        private float aimDirX;
        private readonly HashSet<GameObject> dashDamagedTargets = new HashSet<GameObject>();
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();
        private readonly HashSet<GameObject> brokenBags = new HashSet<GameObject>();

        public BossHarvestState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            dashTimer = 0f;
            dashDamagedTargets.Clear();
            damagedTargets.Clear();
            brokenBags.Clear();
            boss.SetFacingLocked(true);

            dashDirX = ResolveDirTowardPlayerX();
            aimDirX = dashDirX;
            ApplyFlipX(dashDirX);
            phase = HarvestPhase.DashWindup;

            Debug.Log($"<color=orange>[Boss][Harvest] 材料採集啟動：衝刺預備 {dashWindupDuration:F1}s + 衝向玩家前方 {stopDistanceInFront:F1} unit（衝刺 {dashDamage:F0} 傷 / 撞破屍袋）-> 轉身 OC_Bolt（預警 {boltWarningDuration:F1}s / 判定 {boltHitDuration:F1}s / {shotDamage} 傷）-> 後搖 {recoveryDuration:F1}s</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == HarvestPhase.DashWindup && timer >= dashWindupDuration)
            {
                phase = HarvestPhase.Dashing;
                timer = 0f;
                dashTimer = 0f;
                dashDamagedTargets.Clear();
                dashDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(dashDirX);
                BreakOverlappingBags();
                ApplyDashDamage();
            }
            else if (phase == HarvestPhase.Dashing)
            {
                dashTimer += Time.deltaTime;
                if (HasReachedFrontOfPlayer() || dashTimer >= maxDashDuration)
                {
                    TransitionToBoltWarning();
                }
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
            Vector3 desiredStopPos = GetDesiredStopPositionInFrontOfPlayer();
            Vector3 currentPos = boss.transform.position;

            float dx = desiredStopPos.x - currentPos.x;
            if (Mathf.Abs(dx) <= 0.05f)
            {
                BreakOverlappingBags();
                ApplyDashDamage();
                TransitionToBoltWarning();
                return;
            }

            float moveSign = Mathf.Sign(dx);
            dashDirX = moveSign;
            ApplyFlipX(dashDirX);

            float moveAmount = Mathf.Min(step, Mathf.Abs(dx));
            Vector3 nextPos = new Vector3(currentPos.x + moveSign * moveAmount, currentPos.y, currentPos.z);
            if (!IsSafePosition(nextPos)) return;

            boss.transform.position = nextPos;
            BreakOverlappingBags();
            ApplyDashDamage();

            if (Mathf.Abs(desiredStopPos.x - boss.transform.position.x) <= 0.05f)
            {
                TransitionToBoltWarning();
            }
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private void TransitionToBoltWarning()
        {
            if (phase == HarvestPhase.BoltWarning || phase == HarvestPhase.BoltActiveHit || phase == HarvestPhase.Recovery)
                return;

            phase = HarvestPhase.BoltWarning;
            timer = 0f;
            aimDirX = ResolveDirTowardPlayerX();
            ApplyFlipX(aimDirX);
            Debug.Log($"<color=yellow>[Boss][Harvest] 已停在操控角色前方 {stopDistanceInFront:F1} unit 並轉身，OC_Bolt 預警中（{boltWarningDuration:F1}s）...</color>");
        }

        private bool HasReachedFrontOfPlayer()
        {
            Vector3 desiredStopPos = GetDesiredStopPositionInFrontOfPlayer();
            return Mathf.Abs(desiredStopPos.x - boss.transform.position.x) <= 0.05f;
        }

        private Vector3 GetDesiredStopPositionInFrontOfPlayer()
        {
            Vector3 bossPos = boss.transform.position;
            if (boss.PlayerTransform == null)
            {
                return new Vector3(bossPos.x + dashDirX * stopDistanceInFront, bossPos.y, bossPos.z);
            }

            Vector3 playerPos = boss.PlayerTransform.position;
            float sideFromPlayerToBoss = bossPos.x >= playerPos.x ? 1f : -1f;
            return new Vector3(playerPos.x + sideFromPlayerToBoss * stopDistanceInFront, bossPos.y, bossPos.z);
        }

        private static bool IsSafePosition(Vector3 pos)
        {
            return float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z) && Mathf.Abs(pos.y) < 10000f;
        }

        private void ApplyDashDamage()
        {
            Collider2D[] hits = Physics2D.OverlapCircleAll(boss.transform.position, dashHitRadius);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

                GameObject targetRoot = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (dashDamagedTargets.Contains(targetRoot)) continue;

                PlayerController player = targetRoot.GetComponent<PlayerController>() ?? targetRoot.GetComponentInParent<PlayerController>();
                if (player == null && boss.PlayerTransform != null && targetRoot != boss.PlayerTransform.gameObject)
                    continue;

                dashDamagedTargets.Add(targetRoot);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: dashDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(dashDirX, 0f),
                    canBeParried: true,
                    attackId: "BOSS_HARVEST_DASH",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Harvest Dash] 衝刺命中 {targetRoot.name}，造成 {dashDamage} 傷害</color>");
            }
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