using Tether.Core;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 諾拉的外觀。普通模式依夥伴 AI 播放；防禦模式操控的是諾拉，改依玩家的操作狀態播放，
    /// 位置與閃爍顏色也跟著玩家。
    /// </summary>
    public class PartnerRigVisual : RigVisual
    {
        [Header("諾拉")]
        [SerializeField] private PartnerController partner;
        [SerializeField] private PlayerController player;
        [SerializeField] private SpriteRenderer playerRenderer;
        [SerializeField] private SwitchManager switchManager;
        [Tooltip("普攻砸中的停頓秒數（只停諾拉的動作）")]
        [SerializeField] private float attackHitStop = 0.08f;
        [Tooltip("追擊砍中的停頓秒數；比普攻輕，震動由 HitFxSet 的 NORA_PURSUIT 決定")]
        [SerializeField] private float pursuitHitStop = 0.045f;
        [SerializeField] private float attackShakeIntensity = 0.1f;
        [SerializeField] private float attackShakeDuration = 0.12f;

        /// <summary>charge_dash 中段的衝刺姿勢；超級衝持續時停在這裡，不播到後面的收招。</summary>
        private const float SuperDashHoldTime = 0.25f;

        private Rigidbody2D playerBody;
        private Vector3 lastPosition;
        private Vector2 smoothVelocity;
        private float facing = 1f;
        private float airTime;
        private bool wasRecalled;
        private bool wasPursuing;
        private bool wasHit;
        private bool wasDashing;
        private bool wasDoubleJump;

        private bool Recalled => switchManager != null && switchManager.currentState == GameControlState.Recalled;

        protected override float FacingSign => facing;
        protected override Color CurrentColor => Recalled && playerRenderer != null ? playerRenderer.color : base.CurrentColor;

        protected override void Awake()
        {
            if (partner == null) partner = GetComponent<PartnerController>();
            if (switchManager == null) switchManager = FindAnyObjectByType<SwitchManager>();
            if (player == null) player = FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                playerBody = player.GetComponent<Rigidbody2D>();
                if (playerRenderer == null) playerRenderer = player.GetComponent<SpriteRenderer>();
            }
            base.Awake();
            if (!Ready) return;

            lastPosition = transform.position;
            wasRecalled = Recalled;
            // 訂閱後，夥伴的普攻會改成砸中那一刻才扣血
            partner.OnAttackStarted += HandleAttackStarted;
            partner.OnAttackImpact += HandleAttackImpact;
            partner.OnParryCounter += HandleParryCounter;
        }

        protected override void OnDestroy()
        {
            if (partner != null)
            {
                partner.OnAttackStarted -= HandleAttackStarted;
                partner.OnAttackImpact -= HandleAttackImpact;
                partner.OnParryCounter -= HandleParryCounter;
            }
            base.OnDestroy();
        }

        private void HandleAttackStarted(float speed)
        {
            FaceTarget(partner.CurrentTarget);
            PlayAction("attack", 0.61f, speed);
        }

        private void HandleAttackImpact()
        {
            if (IsPlayingAction("attack")) Impact();
        }

        private void HandleParryCounter() => PlayAction("parry_counter", 0.42f);

        private void Impact()
        {
            Rig.HitStop(attackHitStop);
            CameraShakeAndTilt.Instance?.TriggerShake(attackShakeIntensity, attackShakeDuration);
        }

        private void FaceTarget(Transform target)
        {
            if (target == null) return;
            float dx = target.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.05f) facing = Mathf.Sign(dx);
        }

        protected override void Drive(float dt)
        {
            if (Hurtbox != null)
            {
                // 飛出途中用原本的框，碰到地形、弱點的時機才不會改變
                if (partner.IsBallFlying) Hurtbox.RestoreBox();
                else Hurtbox.SetBox(HurtCenter, HurtSize);
            }

            bool recalled = Recalled;
            if (recalled != wasRecalled)
            {
                wasRecalled = recalled;
                wasPursuing = wasHit = wasDashing = wasDoubleJump = false;
                airTime = 0f;
                lastPosition = transform.position;
                smoothVelocity = Vector2.zero;
                // 收回瞬間就格擋成功時，反擊優先
                if (recalled && !IsPlayingAction("parry_counter")) PlayAction("recall", 0.12f);
            }

            if (recalled && player != null) DriveControlled(dt);
            else DriveCompanion(dt);
        }

        /// <summary>防禦模式：玩家操控的諾拉。</summary>
        private void DriveControlled(float dt)
        {
            Vector2 velocity = playerBody != null ? playerBody.linearVelocity : Vector2.zero;
            facing = player.LastMoveDirection >= 0 ? 1f : -1f;
            airTime = player.IsGrounded ? 0f : airTime + dt;

            bool hit = player.IsHitStunned;
            bool hitStarted = hit && !wasHit;
            wasHit = hit;
            bool dashing = player.IsDashing;
            bool dashStarted = dashing && !wasDashing;
            wasDashing = dashing;
            bool doubleJump = player.IsInDoubleJump;
            bool doubleJumpStarted = doubleJump && !wasDoubleJump;
            wasDoubleJump = doubleJump;

            if (player.IsDead) { Rig.Play("death"); return; }
            if (player.IsForcedPulling) { Rig.Play("pulled"); return; }
            if (player.IsStunned) { Rig.Play("stun"); return; }
            if (hitStarted) PlayAction("hit", 0.15f);
            if (IsPlayingAction("hit") && ActionHolds(!hit)) return;
            if (player.IsHealing)
            {
                Rig.Play("heal", 0f);
                Rig.Seek(Mathf.Clamp01(player.HealCastProgress) * Rig.ClipLength("heal"));
                return;
            }

            if (dashStarted) PlayAction(player.IsChargedDashing ? "charge_dash" : "dash", 0f);
            if (dashing)
            {
                if (player.IsChargedDashing && Rig.Current == "charge_dash" && Rig.Time >= SuperDashHoldTime) Rig.SetSpeed(0f);
                return;
            }

            bool moving = Mathf.Abs(velocity.x) > 0.3f;
            if (IsPlayingAction("parry_counter") && ActionHolds(moving || airTime > 0.05f)) return;

            if (airTime > 0.05f)
            {
                if (doubleJumpStarted) PlayAction("double_jump", 0.3f);
                if (IsPlayingAction("double_jump") && ActionHolds(velocity.y < 0f)) return;
                Rig.Play(velocity.y > 0.1f ? "jump_rise" : "jump_fall");
                return;
            }

            if (player.IsChargeDashReady)
            {
                if (Rig.Current != "charge_start" && Rig.Current != "charge_hold") PlayAction("charge_start");
                if (!ActionHolds(false)) Rig.Play("charge_hold");
                return;
            }

            DriveGround(moving, ControlledRunClip(), velocity.x);
        }

        /// <summary>普通模式：夥伴 AI。</summary>
        private void DriveCompanion(float dt)
        {
            // 跟隨是直接改位置，不是剛體速度，所以用實際位移計算
            Vector2 raw = (transform.position - lastPosition) / dt;
            lastPosition = transform.position;
            smoothVelocity = Vector2.Lerp(smoothVelocity, raw, 1f - Mathf.Exp(-dt * 20f));

            bool pursuing = partner.IsPursuitDashing;
            if (pursuing && !wasPursuing)
            {
                facing = partner.PursuitFacing;
                PlayAction("pursuit", 0.33f);
            }
            if (!pursuing && wasPursuing && IsPlayingAction("pursuit")) Rig.HitStop(pursuitHitStop);
            wasPursuing = pursuing;
            if (pursuing) return;

            if (partner.IsBallFlying)
            {
                if (Mathf.Abs(partner.Velocity.x) > 0.1f) facing = Mathf.Sign(partner.Velocity.x);
                if (!IsPlayingAction("charge_dash")) PlayAction("charge_dash", 0f);
                return;
            }

            bool grounded = IsNearGround();
            airTime = grounded ? 0f : airTime + dt;
            bool moving = Mathf.Abs(smoothVelocity.x) > 0.6f;
            if ((IsPlayingAction("attack") || IsPlayingAction("pursuit")) && ActionHolds(moving || !grounded)) return;

            if (moving) facing = Mathf.Sign(smoothVelocity.x);
            else if (partner.CurrentTarget != null) FaceTarget(partner.CurrentTarget);
            else if (player != null) facing = player.IsFacingRight ? 1f : -1f;

            if (airTime > 0.05f)
            {
                Rig.Play(smoothVelocity.y > 0.5f ? "jump_rise" : "jump_fall");
                return;
            }

            DriveGround(moving, "follow", smoothVelocity.x);
        }

        /// <summary>操控時的跑步動作：選原設計速度最接近目前最高速度的，避免腳步變成慢動作。</summary>
        private string ControlledRunClip()
        {
            float maxSpeed = partner.GetCurrentMovementData(true, true).maxSpeed;
            float runGap = Mathf.Abs(Rig.ClipSpeed("run") * Scale - maxSpeed);
            float followGap = Mathf.Abs(Rig.ClipSpeed("follow") * Scale - maxSpeed);
            return followGap < runGap ? "follow" : "run";
        }

        private void DriveGround(bool moving, string runClip, float speed)
        {
            if (Rig.Current == "jump_fall" || Rig.Current == "jump_rise") PlayAction("land", 0.08f);
            if (ActionHolds(moving)) return;
            if (moving) Rig.Play(runClip, FootSpeed(runClip, speed));
            else Rig.Play("idle", 1f, 0.12f);
        }

        private bool IsNearGround()
        {
            if (player == null) return true;
            return Physics2D.Raycast(transform.position, Vector2.down, -footOffset + 0.15f, player.GroundLayer);
        }

        protected override bool HasGroundBelow(Vector2 point)
        {
            if (player == null) return true;
            return Physics2D.Raycast(point + Vector2.up * 0.3f, Vector2.down, 0.6f, player.GroundLayer);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (!Ready) return;
            // 防禦模式直接貼在玩家物件上，避免夥伴物件慢一格造成殘影
            Vector3 foot = Recalled && player != null ? player.transform.position : transform.position;
            Pivot.position = new Vector3(foot.x, foot.y + footOffset, Pivot.position.z);
        }
    }
}
