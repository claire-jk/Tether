using System.Collections.Generic;
using Tether.Boss;
using Tether.Player;
using Tether.Visual;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Tether.Audio
{
    /// <summary>
    /// 決定戰鬥中什麼時候播什麼聲音。角色與招式在這裡觀察狀態或接事件；
    /// 屍袋、電鋸這類機關由各自的程式直接呼叫 GameAudio。只讀遊戲狀態，不影響戰鬥。
    /// </summary>
    public class CombatAudio : MonoBehaviour
    {
        private const float SlowTellThreshold = 0.4f;
        private const float SwingLead = 0.08f;          // 揮砍聲比判定早一點，波形的最大聲才會落在判定上
        private const float SwingClipHitTime = 0.6f;    // swing 動作的判定時間
        private const float HitGapPerTarget = 0.08f;

        private readonly Dictionary<int, float> lastHit = new Dictionary<int, float>();

        private PlayerController player;
        private Rigidbody2D playerBody;
        private PlayerShooting shooting;
        private SwitchManager switchManager;
        private PartnerController partner;
        private BossController boss;
        private PlayerRigVisual playerVisual;
        private PartnerRigVisual partnerVisual;

        private bool wasGrounded, wasDashing, wasDoubleJump, wasDead, wasPursuing, wasReady, bossWasAlive, battleStarted;
        private float airTime;
        private int lastStep;
        private float lastFormationHeal = -999f;

        private void Awake()
        {
            CombatHitUtility.DamageLanded += HandleDamage;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            Bind();
        }

        private void OnDestroy()
        {
            CombatHitUtility.DamageLanded -= HandleDamage;
            SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) Bind();
        }

        /// <summary>接上目前場景的角色。舊場景的物件已經銷毀，不用解除訂閱。</summary>
        private void Bind()
        {
            player = FindAnyObjectByType<PlayerController>();
            shooting = FindAnyObjectByType<PlayerShooting>();
            switchManager = FindAnyObjectByType<SwitchManager>();
            partner = FindAnyObjectByType<PartnerController>();
            boss = FindAnyObjectByType<BossController>();
            playerVisual = FindAnyObjectByType<PlayerRigVisual>();
            partnerVisual = FindAnyObjectByType<PartnerRigVisual>();
            playerBody = player != null ? player.GetComponent<Rigidbody2D>() : null;

            lastHit.Clear();
            wasGrounded = true;
            wasDashing = wasDoubleJump = wasDead = wasPursuing = wasReady = battleStarted = false;
            bossWasAlive = boss != null && boss.IsAlive;
            airTime = 0f;
            lastFormationHeal = -999f;

            HealthSystem health = player != null ? player.GetComponentInChildren<HealthSystem>() : null;
            if (health != null) health.OnHealApplied += HandleHeal;

            if (switchManager != null)
            {
                switchManager.OnPartnerDeployedStarted += () => GameAudio.Play(Sfx.N_Deploy);
                switchManager.OnPartnerRecalled += HandleRecalled;
            }

            // 諾拉的普攻會依「有沒有人聽 OnAttackStarted」切換扣血時機，只有綁骨外觀在時才能接
            if (partner != null && partnerVisual != null && partnerVisual.isActiveAndEnabled)
            {
                partner.OnAttackStarted += HandlePartnerSwing;
                partner.OnAttackImpact += () => GameAudio.Play(Sfx.N_Slam, partner.transform.position, -6f);
            }

            BossBerserkTimeline berserk = FindAnyObjectByType<BossBerserkTimeline>();
            if (berserk != null)
            {
                berserk.OnBerserkStarted += () => GameAudio.Play(Sfx.Carl_Blast);
                berserk.OnMilestoneReached += HandleMilestone;
            }

            MX_Overcharge overcharge = FindAnyObjectByType<MX_Overcharge>();
            if (overcharge != null)
            {
                overcharge.OnInterrupted += () => GameAudio.Stop(Sfx.Charge);
                overcharge.OnShockwaveTriggered += () =>
                {
                    GameAudio.Stop(Sfx.Charge);
                    GameAudio.Play(Sfx.Carl_Blast);
                };
            }

            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (Button button in root.GetComponentsInChildren<Button>(true))
                {
                    if (button.GetComponent<UiFocusSound>() == null) button.gameObject.AddComponent<UiFocusSound>();
                }
            }
        }

        private void Update()
        {
            if (Time.timeScale <= 0.0001f) return;
            TickPlayer(Time.deltaTime);
            TickPartner();
            TickBoss();
        }

        #region 玩家

        private void TickPlayer(float dt)
        {
            if (player == null) return;

            if (player.IsDead)
            {
                if (wasDead) return;
                wasDead = true;
                GameAudio.FadeOutBattle(0.8f);
                GameAudio.FadeOutMusic(2f);
                GameAudio.Play(Sfx.P_Down);
                return;
            }

            bool grounded = player.IsGrounded;
            bool controlled = !player.IsForcedPulling && !player.IsStunned;
            float vy = playerBody != null ? playerBody.linearVelocity.y : 0f;
            if (wasGrounded && !grounded && vy > 1f && controlled) GameAudio.Play(Sfx.P_Jump);
            if (!wasGrounded && grounded && airTime > 0.12f) GameAudio.Play(Sfx.P_Land);
            airTime = grounded ? 0f : airTime + dt;
            wasGrounded = grounded;

            bool dashing = player.IsDashing;
            if (dashing && !wasDashing) GameAudio.Play(player.IsChargedDashing ? Sfx.P_Super : Sfx.P_Dash);
            wasDashing = dashing;

            bool doubleJump = player.IsInDoubleJump;
            if (doubleJump && !wasDoubleJump) GameAudio.Play(Sfx.P_Dash, null, -4f);
            wasDoubleJump = doubleJump;

            TickFootsteps(grounded && !dashing);

            bool ready = shooting != null && shooting.CurrentFormationState == FormationState.Ready;
            if (ready && !wasReady) GameAudio.Play(Sfx.Charge);
            else if (!ready && wasReady) GameAudio.Stop(Sfx.Charge);
            wasReady = ready;
        }

        /// <summary>跑步動作一輪有兩步，跟著動作的時間走，腳步聲才會對上畫面。</summary>
        private void TickFootsteps(bool canStep)
        {
            bool deployed = switchManager == null || switchManager.currentState == GameControlState.Deployed;
            RigVisual visual = deployed ? playerVisual : (RigVisual)partnerVisual;
            float cycle = canStep && visual != null ? visual.RunCycle : -1f;
            if (cycle < 0f)
            {
                lastStep = int.MinValue;
                return;
            }

            // 兩隻腳分別在一輪的 0.03 與 0.53 附近踩實
            int step = Mathf.FloorToInt((cycle - 0.03f) * 2f);
            if (step == lastStep) return;
            if (lastStep != int.MinValue) GameAudio.Play(Sfx.P_Step);
            lastStep = step;
        }

        private void HandleHeal(HealResult result, string source)
        {
            if (result.ActualHealed <= 0f) return;
            if (source != null && source.StartsWith("Formation"))
            {
                // 回血陣每秒回一次，只有第一次出聲
                bool continuing = Time.time - lastFormationHeal < 2.5f;
                lastFormationHeal = Time.time;
                if (continuing) return;
            }
            GameAudio.Play(Sfx.Heal);
        }

        /// <summary>普攻彈；weaponId 決定輕重。</summary>
        public static void NormalShot(WeaponConfig weapon, bool finalOfCombo, Vector3 at)
        {
            string id = weapon != null ? weapon.weaponId : string.Empty;
            GameAudio.Play(id.Contains("Light") ? Sfx.P_Light : id.Contains("Heavy") ? Sfx.P_Heavy : Sfx.P_Normal, at);
            if (finalOfCombo) GameAudio.PlayAfter(0.18f, Sfx.Cases[Random.Range(0, Sfx.Cases.Length)], at);
        }

        /// <summary>功能彈與陣勢彈：疊在壓低的普通彈上。</summary>
        public static void SpecialShot(Vector3 at)
        {
            GameAudio.Play(Sfx.P_Normal, at, -4f);
            GameAudio.Play(Sfx.P_Function, at);
        }

        public static void FunctionalHit(FunctionalBulletType type, Vector3 at)
        {
            switch (type)
            {
                case FunctionalBulletType.Suppression:
                    GameAudio.PlayPart(Sfx.Charge, 0.25f, at);
                    break;
                case FunctionalBulletType.Mark:
                case FunctionalBulletType.Homing:
                case FunctionalBulletType.Mourning:
                    GameAudio.Play(Sfx.Mark, at);
                    break;
                case FunctionalBulletType.Explosive:
                    GameAudio.Play(Sfx.Explosion, at);
                    break;
                // 追擊彈由諾拉衝出去時的 N_Pursuit 表現
            }
        }

        #endregion

        #region 諾拉

        private void TickPartner()
        {
            if (partner == null) return;
            bool pursuing = partner.IsPursuitDashing;
            if (pursuing && !wasPursuing) GameAudio.Play(Sfx.N_Pursuit, partner.transform.position);
            wasPursuing = pursuing;
        }

        private void HandlePartnerSwing(float speed)
        {
            float impact = partner.AttackImpactDelay / Mathf.Max(0.01f, speed);
            GameAudio.PlayAfter(impact - 0.12f, Sfx.N_Slash, partner.transform.position, -5f);
        }

        private void HandleRecalled()
        {
            GameAudio.Stop(Sfx.N_Slash);
            GameAudio.Play(Sfx.N_Recall);
        }

        #endregion

        #region 命中

        private void HandleDamage(GameObject target, CombatHitInfo hit)
        {
            Vector3 at = target.transform.position;
            bool playerHurt = target.GetComponentInParent<PlayerController>() != null
                || target.GetComponentInParent<PartnerController>() != null;
            if (playerHurt)
            {
                GameAudio.Play(Sfx.P_Hurt);
                if (hit.AttackId != null && hit.AttackId.StartsWith("MINION_")) GameAudio.PlayOneOf(Sfx.Punches, at);
                return;
            }

            if (hit.SourceType != DamageSourceType.PlayerBullet && hit.SourceType != DamageSourceType.PlayerMelee
                && hit.SourceType != DamageSourceType.PartnerAttack) return;

            int id = target.GetHashCode();
            if (lastHit.TryGetValue(id, out float last) && Time.time - last < HitGapPerTarget) return;
            if (lastHit.Count > 64) lastHit.Clear();
            lastHit[id] = Time.time;
            GameAudio.PlayOneOf(Sfx.Hits, at);
        }

        #endregion

        #region 老卡爾

        private void TickBoss()
        {
            if (boss == null) return;

            if (!battleStarted && boss.IsAlive)
            {
                if (boss.HasPlayerEnteredArena)
                {
                    battleStarted = true;
                    GameAudio.StopLoop(Sfx.Room_Loop, this);
                    GameAudio.StartMusic();
                }
                else
                {
                    GameAudio.Loop(Sfx.Room_Loop, this);
                }
            }

            if (bossWasAlive && !boss.IsAlive)
            {
                StopCancellable();
                GameAudio.FadeOutBattle(0.6f);
                GameAudio.FadeOutMusic(3f);
                GameAudio.Play(Sfx.Crash, boss.transform.position, 0f, 0.8f);
            }
            bossWasAlive = boss.IsAlive;
        }

        /// <summary>招式換階段時由 BossState.Cue 呼叫，clip 是動作名稱。</summary>
        public static void BossCue(string clip, float time, float speed, Vector3 at)
        {
            StopCancellable();
            switch (clip)
            {
                case "swing":
                    // 第二次提示是判定開始，聲音已經提早播了
                    if (time < SwingClipHitTime - 0.01f)
                        GameAudio.PlayAfter((SwingClipHitTime - time) / Mathf.Max(0.01f, speed) - SwingLead, Sfx.Carl_Swing, at);
                    break;
                case "backhand":
                    if (time > 0f) GameAudio.Play(Sfx.Carl_Back, at);
                    break;
                case "bolt":
                    if (time > 0f) GameAudio.Play(Sfx.Carl_Bolt, at);
                    break;
                case "bolt_recover":
                case "hook_aim":
                    GameAudio.Play(Sfx.Carl_Load, at);
                    break;
                case "hook_fire": GameAudio.Play(Sfx.Hook_Fire, at); break;
                case "hook_pull": GameAudio.Play(Sfx.Hook_Pull, at); break;
                case "hook_miss": GameAudio.Play(Sfx.Hook_Miss, at); break;
                case "hook_slash": GameAudio.Play(Sfx.Carl_Back, at); break;
                case "charge_dash": GameAudio.Play(Sfx.Carl_Dash, at); break;
                case "kneel_start": GameAudio.Play(Sfx.Carl_Break, at); break;
                case "roar": GameAudio.Play(Sfx.Carl_Wake, at); break;
                case "operate": GameAudio.Play(Sfx.Lift, at); break;
                case "overcharge_start": GameAudio.Play(Sfx.Charge, at); break;
            }
        }

        /// <summary>招式結束或被打斷。</summary>
        public static void BossCueEnded() => StopCancellable();

        /// <summary>連斬每一刀的前搖；依長短用不同的提示音，讓玩家聽得出快慢刀。</summary>
        public static void Tell(float windup, Vector3 at)
        {
            GameAudio.Play(windup >= SlowTellThreshold ? Sfx.Tell_Slow : Sfx.Tell_Fast, at);
        }

        private static void StopCancellable()
        {
            // 還沒揮出的那一刀直接取消；已經揮出的讓它播完
            GameAudio.CancelPending(Sfx.Carl_Swing);
            GameAudio.Stop(Sfx.Tell_Slow);
            GameAudio.Stop(Sfx.Hook_Pull);
            GameAudio.Stop(Sfx.Carl_Dash);
            GameAudio.Stop(Sfx.Charge);
            GameAudio.Stop(Sfx.Lift, 0.2f);
        }

        /// <summary>狂暴時間軸：屍袋、小怪、電鋸、刮板由各自的程式出聲，這裡只補沒有物件的節點。</summary>
        private void HandleMilestone(BossBerserkTimeline.BerserkMilestone milestone)
        {
            switch (milestone)
            {
                case BossBerserkTimeline.BerserkMilestone.M1_PlatformRaise:
                case BossBerserkTimeline.BerserkMilestone.M5_PlatformAndObstacle:
                    GameAudio.Play(Sfx.Lift);
                    break;
                case BossBerserkTimeline.BerserkMilestone.M3_CarlMidAir:
                    GameAudio.Play(Sfx.N_Deploy, boss != null ? boss.transform.position : (Vector3?)null, 0f, 0.8f);
                    break;
                case BossBerserkTimeline.BerserkMilestone.M6_ArenaEndReentry:
                    GameAudio.Play(Sfx.Carl_Dash);
                    break;
            }
        }

        #endregion
    }
}
