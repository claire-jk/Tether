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

        [System.Serializable]
        public class HarvestSettings
        {
            [Header("衝刺與撞破屍袋")]
            public float dashWindupDuration = 0.5f;
            public float dashSpeed = 16f;
            public float stopDistanceInFront = 1.5f;
            public float dashDuration = 0.4f;
            public float dashDamage = 15f;
            public float dashHitRadius = 1.6f;
            public float bagExplosionDelay = 0.5f;
            public Vector2 bagBreakBoxSize = new Vector2(1.8f, 1.8f);

            [Header("OC_Bolt 預警與判定")]
            public float boltWarningDuration = 0.3f;
            public float boltHitDuration = 0.5f;
            public float shotDamage = 25f;
            public Vector2 boltBoxSize = new Vector2(3.0f, 2.0f);

            [Header("後搖與受擊回饋")]
            public float recoveryDuration = 1.5f;
            public float poiseDamage = 0f;
            public float hitStunDuration = 0.2f;
        }

        [Header("材料採集可調參數")]
        [SerializeField] private HarvestSettings settings = new HarvestSettings();

        private HarvestPhase phase;
        private float timer;
        private float dashTimer;
        private float dashDirX;
        private float aimDirX;
        private readonly HashSet<GameObject> dashDamagedTargets = new HashSet<GameObject>();
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();
        private readonly HashSet<GameObject> brokenBags = new HashSet<GameObject>();

        public HarvestSettings Settings => settings;

        public BossHarvestState(BossController boss, HarvestSettings customSettings = null)
            : base(boss, BossStateType.Attack)
        {
            if (customSettings != null)
            {
                settings = customSettings;
            }
        }

        /// <summary>由混合機制（批發屍塊）代為執行：做完只標記完成，不回報也不切換狀態。</summary>
        public bool RunAsSubStep { get; set; }
        public bool IsFinished { get; private set; }

        public override void Enter()
        {
            base.Enter();
            IsFinished = false;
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
            Cue("charge_windup", 0f, 0.6f / Mathf.Max(0.05f, settings.dashWindupDuration));

            Debug.Log($"<color=orange>[Boss][Harvest] 材料採集啟動：衝刺預備 {settings.dashWindupDuration:F1}s + 衝刺 {settings.dashDuration:F1}s（衝刺 {settings.dashDamage:F0} 傷 / 撞破屍袋）-> 轉身 OC_Bolt（預警 {settings.boltWarningDuration:F1}s / 判定 {settings.boltHitDuration:F1}s / {settings.shotDamage} 傷）-> 後搖 {settings.recoveryDuration:F1}s</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == HarvestPhase.DashWindup && timer >= settings.dashWindupDuration)
            {
                phase = HarvestPhase.Dashing;
                Cue("charge_dash", 0f, 0.5f / Mathf.Max(0.05f, settings.dashDuration));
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
                if (dashTimer >= settings.dashDuration)
                {
                    TransitionToBoltWarning();
                }
            }
            else if (phase == HarvestPhase.BoltWarning && timer >= settings.boltWarningDuration)
            {
                phase = HarvestPhase.BoltActiveHit;
                Cue("bolt", 0.3f);
                timer = 0f;
                damagedTargets.Clear();
                aimDirX = ResolveDirTowardPlayerX();
                ApplyFlipX(aimDirX);
                ExecuteBoltShot();
            }
            else if (phase == HarvestPhase.BoltActiveHit)
            {
                ExecuteBoltShot();
                if (timer >= settings.boltHitDuration)
                {
                    phase = HarvestPhase.Recovery;
                    Cue("bolt_recover");
                    timer = 0f;
                }
            }
            else if (phase == HarvestPhase.Recovery && timer >= settings.recoveryDuration)
            {
                IsFinished = true;
                if (RunAsSubStep) return;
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
            if (dashTimer >= settings.dashDuration)
            {
                TransitionToBoltWarning();
                return;
            }

            float step = settings.dashSpeed * Time.fixedDeltaTime;
            Vector3 desiredStopPos = GetDesiredStopPositionInFrontOfPlayer();
            Vector3 currentPos = boss.transform.position;

            float dx = desiredStopPos.x - currentPos.x;
            if (Mathf.Abs(dx) > 0.05f)
            {
                float moveSign = Mathf.Sign(dx);
                dashDirX = moveSign;
                ApplyFlipX(dashDirX);

                float moveAmount = Mathf.Min(step, Mathf.Abs(dx));
                Vector3 nextPos = new Vector3(currentPos.x + moveSign * moveAmount, currentPos.y, currentPos.z);
                if (!IsSafePosition(nextPos)) return;

                boss.transform.position = nextPos;
            }

            BreakOverlappingBags();
            ApplyDashDamage();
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
            Cue("bolt", 0f, 0.3f / Mathf.Max(0.05f, settings.boltWarningDuration));
            timer = 0f;
            aimDirX = ResolveDirTowardPlayerX();
            ApplyFlipX(aimDirX);
            Debug.Log($"<color=yellow>[Boss][Harvest] 衝刺 {settings.dashDuration:F1}s 結束並轉身，OC_Bolt 預警中（{settings.boltWarningDuration:F1}s）...</color>");
        }

        private Vector3 GetDesiredStopPositionInFrontOfPlayer()
        {
            Vector3 bossPos = boss.transform.position;
            if (boss.PlayerTransform == null)
            {
                return new Vector3(bossPos.x + dashDirX * settings.stopDistanceInFront, bossPos.y, bossPos.z);
            }

            Vector3 playerPos = boss.PlayerTransform.position;
            float sideFromPlayerToBoss = bossPos.x >= playerPos.x ? 1f : -1f;
            return new Vector3(playerPos.x + sideFromPlayerToBoss * settings.stopDistanceInFront, bossPos.y, bossPos.z);
        }

        private static bool IsSafePosition(Vector3 pos)
        {
            return float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z) && Mathf.Abs(pos.y) < 10000f;
        }

        private void ApplyDashDamage()
        {
            Collider2D[] hits = Physics2D.OverlapCircleAll(boss.transform.position, settings.dashHitRadius);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                if (!BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject targetRoot, out IDamageable damageable))
                    continue;
                if (damageable == null || !damageable.IsAlive) continue;

                if (dashDamagedTargets.Contains(targetRoot)) continue;

                PlayerController player = targetRoot.GetComponent<PlayerController>() ?? targetRoot.GetComponentInParent<PlayerController>();
                if (player == null && boss.PlayerTransform != null && targetRoot != boss.PlayerTransform.gameObject)
                    continue;

                dashDamagedTargets.Add(targetRoot);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: settings.dashDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.hitStunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(dashDirX, 0f),
                    canBeParried: true,
                    attackId: "BOSS_HARVEST_DASH",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Harvest Dash] 衝刺命中 {targetRoot.name}，造成 {settings.dashDamage} 傷害</color>");
            }
        }

        // 屍袋只能被子彈打破（2026/12/12 決策：地面／高空屍袋合併為同一物件），材料採集衝刺不再撞破屍袋。
        // 要恢復舊行為時把此旗標改為 true。
        private static readonly bool HarvestDashBreaksBags = false;

        private void BreakOverlappingBags()
        {
            if (!HarvestDashBreaksBags) return;

            Collider2D[] hits = Physics2D.OverlapBoxAll(boss.transform.position, settings.bagBreakBoxSize, 0f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;

                OC_Bag bag = col.GetComponent<OC_Bag>() ?? col.GetComponentInParent<OC_Bag>();
                if (bag == null || !bag.IsAlive || bag.IsBroken || brokenBags.Contains(bag.gameObject)) continue;

                brokenBags.Add(bag.gameObject);
                bag.TriggerDelayedExplosion(settings.bagExplosionDelay, "BossHarvestDash");
                Debug.Log($"<color=cyan>[Boss][Harvest] 衝刺撞破屍袋 {bag.gameObject.name}，將於 {settings.bagExplosionDelay:F1}s 後爆炸</color>");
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
            Vector2 center = (Vector2)boss.transform.position + new Vector2(aimDirX * (settings.boltBoxSize.x * 0.5f), 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, settings.boltBoxSize, 0f);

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
                    damage: settings.shotDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.hitStunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(aimDirX, 0f),
                    canBeParried: true,
                    attackId: "BOSS_HARVEST_BOLT",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Harvest OC_Bolt] 命中 {targetRoot.name}，造成 {settings.shotDamage} 傷害</color>");
            }
        }
    }
}