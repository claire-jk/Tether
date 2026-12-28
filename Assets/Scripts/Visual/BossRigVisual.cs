using Tether.Boss;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 老卡爾的外觀。招式動作由各 BossState 的 Cue 指定；沒有 Cue 的狀態（待機、逼近）依移動與高度判斷。
    /// </summary>
    public class BossRigVisual : RigVisual
    {
        [Header("老卡爾")]
        [SerializeField] private BossController boss;
        [SerializeField] private BossBerserkTimeline berserkTimeline;
        [SerializeField] private MX_Overcharge overcharge;
        [Tooltip("狂暴時間軸中，離地這麼高就算在半空")]
        [SerializeField] private float airborneHeight = 0.3f;
        [Tooltip("站在二樓時的排序：在場地圖（-40 以下）前面、欄杆 Railing（-29）後面")]
        [SerializeField] private int upperFloorSortingOrder = -30;

        // enter 動作裡腳碰到地面的時間；落地那一刻從這裡播
        private const float EnterTouchdown = 0.12f;

        private BossState lastState;
        private int lastSerial;
        private Vector3 lastPosition;
        private float smoothSpeed;
        private bool wasAirborne;
        private bool behindRailing;
        private bool wasKneeling;

        protected override float FacingSign => boss.GetFacingSignX();
        protected override bool FlashesWhenHit => true;

        protected override void Awake()
        {
            if (boss == null) boss = GetComponent<BossController>();
            if (sourceRenderer == null && boss != null) sourceRenderer = boss.SpriteRenderer;
            if (berserkTimeline == null) berserkTimeline = FindAnyObjectByType<BossBerserkTimeline>();
            if (overcharge == null) overcharge = FindAnyObjectByType<MX_Overcharge>();
            base.Awake();
            if (!Ready) return;

            boss.HookMuzzle = Muzzle;
            lastPosition = transform.position;
            if (overcharge != null) overcharge.OnShockwaveTriggered += HandleShockwave;
            boss.OnPoiseBroken += HandlePoiseBroken;
        }

        protected override void OnDestroy()
        {
            if (overcharge != null) overcharge.OnShockwaveTriggered -= HandleShockwave;
            if (boss != null) boss.OnPoiseBroken -= HandlePoiseBroken;
            base.OnDestroy();
        }

        /// <summary>破韌：整場戰鬥的節奏停一下。</summary>
        private void HandlePoiseBroken()
        {
            Vector3 body = transform.position + new Vector3(0f, 0.6f, 0f);
            HitFxPlayer.PlayBreak("BREAK_POISE", body, transform.position.y - 0.5f, Vector2.up);
        }

        private void HandleShockwave()
        {
            PlayAction("overcharge_blast", 0.6f);
            Tether.Core.CameraShakeAndTilt.Shake(0.32f, 0.45f);
        }

        protected override void Drive(float dt)
        {
            float speed = (transform.position.x - lastPosition.x) / dt;
            lastPosition = transform.position;
            smoothSpeed = Mathf.Lerp(smoothSpeed, speed, 1f - Mathf.Exp(-dt * 15f));

            UpdateRailingOrder();

            if (!boss.IsAlive)
            {
                // 爆條跪著時被擊敗，直接從動作裡跪下之後的部分接，不要先站起來
                bool onKnees = Rig.Current == "kneel_loop" || Rig.Current == "kneel_start";
                Rig.Play("defeat", 1f, 0.12f, onKnees ? 0.9f : 0f);
                return;
            }

            if (boss.IsStunned)
            {
                Rig.Play("overcharge_stun");
                return;
            }

            BossState state = boss.CueOwner ?? boss.StateMachine?.CurrentState;
            bool kneeling = state is BossBreakdownState;
            if (wasKneeling && !kneeling) PlayAction("kneel_rise", 0.5f);
            wasKneeling = kneeling;

            if (state != null && state.CueClip != null)
            {
                wasAirborne = false;
                DriveCue(state);
                return;
            }

            lastState = state;
            lastSerial = state != null ? state.CueSerial : 0;
            DriveLocomotion();
        }

        /// <summary>在二樓時排到欄杆後面；離場時要等升出畫面、被打下來時等離開樓板，才換回平常的順序。</summary>
        private void UpdateRailingOrder()
        {
            if (berserkTimeline == null) return;
            if (boss.IsHalfAir)
            {
                behindRailing = true;
            }
            else if (behindRailing)
            {
                float aboveFloor = transform.position.y - berserkTimeline.UpperFloorCenterY;
                behindRailing = berserkTimeline.IsBerserkActive && aboveFloor > -0.1f && aboveFloor < 4f;
            }
            SetSortingOrder(behindRailing ? upperFloorSortingOrder : sortingOrder);
        }

        private void DriveCue(BossState state)
        {
            if (state != lastState || state.CueSerial != lastSerial)
            {
                lastState = state;
                lastSerial = state.CueSerial;
                // 同一個動作只差一點點時間就不重播，只校正速度，避免跳格
                bool resync = Rig.Current != state.CueClip || Mathf.Abs(Rig.Time - state.CueTime) > 0.05f;
                if (resync) Rig.Play(state.CueClip, state.CueSpeed, 0.06f, state.CueTime, true);
                else Rig.SetSpeed(state.CueSpeed);
                return;
            }

            if (!Rig.Finished) return;
            switch (Rig.Current)
            {
                case "kneel_start": Rig.Play("kneel_loop"); break;
                case "hook_fire": Rig.Play("hook_hold"); break;
                case "overcharge_start": Rig.Play("overcharge_loop"); break;
            }
        }

        private void DriveLocomotion()
        {
            float ground = berserkTimeline != null ? berserkTimeline.BossGroundY : float.NegativeInfinity;
            // 降到二樓樓板後就站著，不再飄在半空
            bool onUpperFloor = boss.IsHalfAir && berserkTimeline != null && transform.position.y <= berserkTimeline.UpperFloorCenterY + 0.02f;
            bool airborne = !onUpperFloor && (boss.IsHalfAir || (berserkTimeline != null && berserkTimeline.IsBerserkActive && transform.position.y > ground + airborneHeight));
            if (wasAirborne && !airborne)
            {
                PlayAction("enter", 0.6f, 1f, EnterTouchdown);
                Tether.Core.CameraShakeAndTilt.Shake(0.16f, 0.22f);
            }
            wasAirborne = airborne;

            if (airborne)
            {
                Rig.Play("midair_idle", 1f, 0.2f);
                return;
            }

            bool moving = Mathf.Abs(smoothSpeed) > 0.3f;
            if (ActionHolds(moving)) return;
            if (moving) Rig.Play("walk", FootSpeed("walk", smoothSpeed), 0.15f);
            else Rig.Play("idle", 1f, 0.15f);
        }
    }
}
