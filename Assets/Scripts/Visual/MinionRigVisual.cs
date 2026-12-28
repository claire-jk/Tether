using Tether.Boss;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 雜魚小怪（TrashZombie）的外觀。掛在 Minion.prefab 上，由「Tether > 角色動畫」的工具自動接好。
    /// 只讀 MinionController 的狀態，不影響移動與判定。
    /// </summary>
    public class MinionRigVisual : RigVisual
    {
        [Header("小怪")]
        [SerializeField] private MinionController minion;
        [Tooltip("倒下後停留與淡出的秒數")]
        [SerializeField] private float corpseHold = 0.3f;
        [SerializeField] private float corpseFade = 0.5f;

        // attack 動作的時間點（秒）：0.5 進入判定、0.7 進入站定
        private const float ClipHitTime = 0.5f;
        private const float ClipRecoveryTime = 0.7f;
        private const float ClipEndTime = 1.5f;

        private MinionController.AttackPhase lastPhase;
        private float lastHealth;
        private float lastX;
        private float smoothSpeed;

        protected override float FacingSign => minion.FacingDir;
        protected override bool FlashesWhenHit => true;

        protected override void Awake()
        {
            if (minion == null) minion = GetComponent<MinionController>();
            base.Awake();
            if (!Ready) return;
            lastHealth = float.PositiveInfinity;
            lastX = transform.position.x;
            minion.Died += HandleDied;
        }

        protected override void OnDestroy()
        {
            if (minion != null) minion.Died -= HandleDied;
            base.OnDestroy();
        }

        private void HandleDied() => LeaveCorpse("death", corpseHold, corpseFade);

        protected override void Drive(float dt)
        {
            float speed = (transform.position.x - lastX) / dt;
            lastX = transform.position.x;
            smoothSpeed = Mathf.Lerp(smoothSpeed, speed, 1f - Mathf.Exp(-dt * 15f));

            if (minion.CurrentHealth < lastHealth && !float.IsPositiveInfinity(lastHealth)) Rig.PlayAdditive("hit");
            lastHealth = minion.CurrentHealth;

            MinionController.AttackPhase phase = minion.CurrentAttackPhase;
            if (phase != lastPhase)
            {
                lastPhase = phase;
                EnterPhase(phase);
            }
            if (phase != MinionController.AttackPhase.None) return;

            bool moving = Mathf.Abs(smoothSpeed) > 0.3f;
            if (ActionHolds(moving)) return;
            if (moving) Rig.Play("walk", FootSpeed("walk", smoothSpeed), 0.12f);
            else Rig.Play("idle", 1f, 0.15f);
        }

        /// <summary>每個階段把動作對到該階段的時間點，秒數改了也會跟著對齊。</summary>
        private void EnterPhase(MinionController.AttackPhase phase)
        {
            switch (phase)
            {
                case MinionController.AttackPhase.Telegraph:
                    PlayAction("attack", ClipRecoveryTime, ClipHitTime / Mathf.Max(0.05f, minion.TelegraphDuration), 0f, 0.08f);
                    break;
                case MinionController.AttackPhase.ActiveHit:
                    Align(ClipHitTime, (ClipRecoveryTime - ClipHitTime) / Mathf.Max(0.05f, minion.ActiveHitDuration));
                    break;
                case MinionController.AttackPhase.Recovery:
                    Align(ClipRecoveryTime, (ClipEndTime - ClipRecoveryTime) / Mathf.Max(0.05f, minion.PostAttackStandDuration));
                    break;
            }
        }

        private void Align(float time, float speed)
        {
            if (Rig.Current != "attack") return;
            if (Mathf.Abs(Rig.Time - time) > 0.05f) Rig.Seek(time);
            Rig.SetSpeed(speed);
        }
    }
}
