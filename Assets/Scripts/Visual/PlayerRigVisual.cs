using Tether.Player;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 佩妮洛普的外觀：普通模式顯示。防禦模式操控的是諾拉，由 PartnerRigVisual 顯示。
    /// </summary>
    public class PlayerRigVisual : RigVisual
    {
        [Header("佩妮洛普")]
        [SerializeField] private PlayerController player;
        [SerializeField] private PlayerShooting shooting;
        [SerializeField] private SwitchManager switchManager;
        [Tooltip("子彈從畫面上的槍口射出（關閉則維持原本的 FirePoint 位置）")]
        [SerializeField] private bool muzzleFollowsGun = true;

        private static readonly string[] AimClips = { "aim_down90", "aim_down45", "aim_0", "aim_up45", "aim_up90" };
        private static readonly float[] AimAngles = { -90f, -45f, 0f, 45f, 90f };

        private Rigidbody2D body;
        private Transform shoulder;
        private Transform chest;
        private float restChestAngle;
        private float aimWeight;
        private float airTime;
        private bool wasHit;
        private bool wasDashing;
        private bool wasStepping;
        private FormationState lastFormation;
        private PartnerRigVisual partnerVisual;

        private bool Shown => switchManager == null || switchManager.currentState == GameControlState.Deployed;

        protected override float FacingSign => player.IsFacingRight ? 1f : -1f;
        protected override bool IsVisible => Shown && base.IsVisible;

        protected override void Awake()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (shooting == null) shooting = GetComponentInChildren<PlayerShooting>();
            if (switchManager == null) switchManager = FindAnyObjectByType<SwitchManager>();
            body = GetComponent<Rigidbody2D>();
            base.Awake();
            if (!Ready) return;

            shoulder = Bone("upper_arm_R");
            chest = Bone("chest");
            if (chest != null) restChestAngle = AngleInPivot(chest);
            Rig.SetupAim(AimClips, AimAngles);
            if (shooting != null)
            {
                lastFormation = shooting.CurrentFormationState;
                shooting.OnShotFired += HandleShotFired;
            }
        }

        protected override void OnDestroy()
        {
            if (shooting != null) shooting.OnShotFired -= HandleShotFired;
            base.OnDestroy();
        }

        private void HandleShotFired(bool heavy)
        {
            if (!Shown) return;
            Rig.PlayAdditive(heavy ? "shoot_heavy" : "shoot_light");
            if (TryGetAimVector(out Vector2 aim)) Tether.Core.CameraShakeAndTilt.Kick(-aim, heavy ? 0.13f : 0.06f);
        }

        protected override void Drive(float dt)
        {
            airTime = player.IsGrounded ? 0f : airTime + dt;
            UpdateHurtbox();
            if (!Shown)
            {
                wasHit = wasDashing = wasStepping = false;
                aimWeight = 0f;
                Rig.SetAim(0f, 0f);
                Rig.StopPartial();
                if (shooting != null) lastFormation = shooting.CurrentFormationState;
                Rig.Play("idle");
                return;
            }

            bool canAim = DriveBody();
            DriveUpperBody(dt, canAim);
        }

        /// <summary>防禦模式畫面上是諾拉，受擊框也換成諾拉的身形。</summary>
        private void UpdateHurtbox()
        {
            if (Hurtbox == null) return;
            if (partnerVisual == null) partnerVisual = FindAnyObjectByType<PartnerRigVisual>();
            RigVisual shape = !Shown && partnerVisual != null && partnerVisual.HasHurtRect ? partnerVisual : (RigVisual)this;
            Hurtbox.SetBox(shape.HurtCenter, shape.HurtSize);
        }

        /// <returns>這個動作期間右手能不能瞄準</returns>
        private bool DriveBody()
        {
            Vector2 velocity = body != null ? body.linearVelocity : Vector2.zero;
            float facing = FacingSign;
            bool hit = player.IsHitStunned;
            bool hitStarted = hit && !wasHit;
            wasHit = hit;
            bool dashing = player.IsDashing;
            bool dashStarted = dashing && !wasDashing;
            wasDashing = dashing;
            float step = player.ComboStepVelocityX;
            bool stepping = Mathf.Abs(step) > 0.01f;
            bool stepStarted = stepping && !wasStepping;
            wasStepping = stepping;

            if (player.IsDead)
            {
                Rig.Play("death");
                return false;
            }
            if (player.IsForcedPulling) { Rig.Play("pulled"); return false; }
            if (player.IsStunned) { Rig.Play("stun"); return false; }
            if (hitStarted) PlayAction("hit", 0.15f);
            if (IsPlayingAction("hit") && ActionHolds(!hit)) return false;
            if (player.IsHealing)
            {
                Rig.Play("heal", 0f);
                Rig.Seek(Mathf.Clamp01(player.HealCastProgress) * Rig.ClipLength("heal"));
                return false;
            }
            if (dashStarted) PlayAction(player.DashDirectionX * facing >= 0f ? "slide" : "slide_back", 0f);
            if (dashing) return true;
            if (stepStarted) PlayAction(step * facing >= 0f ? "combo_step" : "combo_step_back", 0.12f);
            if (stepping) return true;

            if (airTime > 0.05f)
            {
                Rig.Play(velocity.y > 0.1f ? "jump_rise" : "jump_fall");
                return true;
            }

            bool moving = Mathf.Abs(velocity.x) > 0.3f;
            if (player.IsGrounded && (Rig.Current == "jump_fall" || Rig.Current == "jump_rise")) PlayAction("land", 0.06f);
            if (ActionHolds(moving)) return true;

            if (moving)
            {
                string run = velocity.x * facing >= 0f ? "run" : "run_back";
                Rig.Play(run, FootSpeed(run, velocity.x));
            }
            else
            {
                Rig.Play("idle", 1f, 0.12f);
            }
            return true;
        }

        private void DriveUpperBody(float dt, bool canAim)
        {
            if (shooting != null)
            {
                FormationState formation = shooting.CurrentFormationState;
                if (canAim && formation == FormationState.Ready && lastFormation != FormationState.Ready)
                    Rig.PlayPartial("formation_draw");
                lastFormation = formation;
            }
            if (!canAim) Rig.StopPartial();

            aimWeight = Mathf.MoveTowards(aimWeight, canAim ? 1f : 0f, dt / 0.08f);
            float angle = 0f;
            if (TryGetAimVector(out Vector2 toMouse))
            {
                // 動作的瞄準角度是相對胸口，跑步等前傾要扣回來，槍口才會對準滑鼠
                float lean = chest != null ? Mathf.DeltaAngle(restChestAngle, AngleInPivot(chest)) : 0f;
                angle = Mathf.Atan2(toMouse.y, toMouse.x * FacingSign) * Mathf.Rad2Deg - lean;
                if (angle > 180f) angle -= 360f;
                else if (angle < -180f) angle += 360f;
            }
            Rig.SetAim(angle, aimWeight);
        }

        private bool TryGetAimVector(out Vector2 toMouse)
        {
            toMouse = Vector2.zero;
            Camera cam = Camera.main;
            if (cam == null || shoulder == null) return false;
            toMouse = cam.ScreenToWorldPoint(Input.mousePosition) - shoulder.position;
            return toMouse.sqrMagnitude > 0.0001f;
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (Ready && muzzleFollowsGun && Shown) SyncMuzzle();
        }

        private void SyncMuzzle()
        {
            if (Muzzle == null || shoulder == null || shooting == null) return;
            Transform fire = shooting.MuzzlePoint;
            // 沒有指定 FirePoint 時，程式會拿角色本身當槍口，不能移動它
            if (fire == null || fire == transform || !fire.IsChildOf(transform)) return;

            Vector2 origin = transform.position;
            Vector2 target = Muzzle.position;
            // 滑鼠比槍口還近時，從槍口射會往回飛，改從肩膀射出
            if (TryGetAimVector(out Vector2 toMouse) && toMouse.magnitude < Vector2.Distance(shoulder.position, target) + 0.3f)
                target = shoulder.position;
            // 槍管伸進牆裡時退回身體中心，避免隔牆射擊
            if (Physics2D.Linecast(origin, target, player.GroundLayer)) target = origin;
            fire.position = new Vector3(target.x, target.y, fire.position.z);
        }
    }
}
