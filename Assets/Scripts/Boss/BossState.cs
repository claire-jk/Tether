using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// Boss 的所有可能狀態枚舉
    /// </summary>
    public enum BossStateType
    {
        Idle,               // 待機 / 巡邏
        Chase,              // 追攻玩家 / Partner
        Attack,             // 一般招式攻擊
        ParriedStun,        // 被 Parry 成功的硬直狀態
        BreakdownPBR,       // 進入 PBR (Partner Breakdown Recovery) 停機/破防狀態
        PhaseTransition,    // 一階段轉二階段演繹狀態
        Enraged             // 二階段狂暴狀態
    }

    /// <summary>
    /// Boss 狀態基類 (FSM State Base)
    /// </summary>
    public abstract class BossState
    {
        protected BossController boss;
        protected BossStateType stateType;

        public BossStateType StateType => stateType;

        public BossState(BossController boss, BossStateType stateType)
        {
            this.boss = boss;
            this.stateType = stateType;
        }

        // ── 角色外觀提示：招式在換階段時告訴外觀層要播哪個動作，不影響判定 ──
        /// <summary>目前要播的動作名稱；null 代表由外觀層自行判斷（待機、走路）。</summary>
        public string CueClip { get; private set; }
        public float CueTime { get; private set; }
        public float CueSpeed { get; private set; } = 1f;
        /// <summary>每次提示都會加一，外觀層靠它判斷有沒有新的提示。</summary>
        public int CueSerial { get; private set; }

        /// <param name="time">從動作的第幾秒開始播；同一個動作重複提示時用來重新對時</param>
        /// <param name="speed">播放速度；招式秒數與動作不同時用來對齊</param>
        protected void Cue(string clip, float time = 0f, float speed = 1f)
        {
            CueClip = clip;
            CueTime = time;
            CueSpeed = speed;
            CueSerial++;
            boss.CueOwner = this;
            Tether.Audio.CombatAudio.BossCue(clip, time, speed, boss.transform.position);
        }

        /// <summary>給不是 BossState 的混合機制腳本使用。</summary>
        public void CueFromSkill(string clip, float time = 0f, float speed = 1f) => Cue(clip, time, speed);

        public virtual void Enter() { boss.CueOwner = null; }
        public virtual void LogicUpdate() { }
        public virtual void PhysicsUpdate() { }
        public virtual void Exit()
        {
            if (boss.CueOwner == this) boss.CueOwner = null;
            Tether.Audio.CombatAudio.BossCueEnded();
        }
    }

    /// <summary>
    /// 1.1 規格：敵方攻擊（Boss 招式、勾爪、屍袋爆炸）只對操控角色生效，不影響小怪等非操控單位
    /// </summary>
    internal static class BossEnemyTargetFilter
    {
        public static bool TryGetValidControllableTarget(Collider2D col, out GameObject targetRoot, out IDamageable damageable)
        {
            targetRoot = null;
            damageable = null;
            if (col == null) return false;

            // 排除小怪與 Boss 本體
            if (col.GetComponentInParent<MinionController>() != null) return false;
            if (col.GetComponentInParent<BossController>() != null) return false;

            PlayerController player = col.GetComponent<PlayerController>() ?? col.GetComponentInParent<PlayerController>();
            PartnerController partner = col.GetComponent<PartnerController>() ?? col.GetComponentInParent<PartnerController>();

            if (player == null && partner == null)
            {
                return false;
            }

            if (player != null && player.GetComponent<MinionController>() != null) return false;
            if (partner != null && partner.GetComponent<MinionController>() != null) return false;

            damageable = col.GetComponent<IDamageable>()
                ?? col.GetComponentInParent<IDamageable>()
                ?? (player != null ? player.GetComponent<IDamageable>() : null)
                ?? (partner != null ? partner.GetComponent<IDamageable>() : null);

            if (damageable == null || !damageable.IsAlive) return false;

            if (player != null)
            {
                targetRoot = player.gameObject;
            }
            else if (partner != null)
            {
                targetRoot = partner.gameObject;
            }
            else if (damageable is Component comp)
            {
                targetRoot = comp.gameObject;
            }
            else
            {
                targetRoot = col.gameObject;
            }

            if (targetRoot.GetComponentInParent<MinionController>() != null)
            {
                targetRoot = null;
                damageable = null;
                return false;
            }

            return true;
        }
    }

    internal static class BossArenaCleanupUtility
    {
        public static int ClearArenaMinions(string reason = "PhaseTransitionCleanup")
        {
            MinionController[] minions = Object.FindObjectsByType<MinionController>();
            if (minions == null || minions.Length == 0) return 0;

            int clearedCount = 0;
            for (int i = 0; i < minions.Length; i++)
            {
                MinionController minion = minions[i];
                if (minion == null) continue;

                if (minion.IsAlive)
                {
                    minion.KillImmediately(reason);
                    clearedCount++;
                }
                else if (minion.gameObject != null)
                {
                    Object.Destroy(minion.gameObject);
                    clearedCount++;
                }
            }

            return clearedCount;
        }

        public static int ClearArenaHazards(BossController boss)
        {
            if (boss == null) return 0;

            StopAllActiveMXAndTimeline(boss);

            int clearedCount = 0;
            HashSet<GameObject> targetsToDestroy = new HashSet<GameObject>();

            OC_Bag[] bags = Object.FindObjectsByType<OC_Bag>();
            for (int i = 0; i < bags.Length; i++)
            {
                if (bags[i] != null && bags[i].gameObject != null)
                {
                    bags[i].ForceClearWithoutExplosion();
                    targetsToDestroy.Add(bags[i].gameObject);
                }
            }

            OC_Saw[] saws = Object.FindObjectsByType<OC_Saw>();
            for (int i = 0; i < saws.Length; i++)
            {
                if (saws[i] != null && saws[i].gameObject != null)
                {
                    targetsToDestroy.Add(saws[i].gameObject);
                }
            }

            OC_SweepDebris[] debrisList = Object.FindObjectsByType<OC_SweepDebris>();
            for (int i = 0; i < debrisList.Length; i++)
            {
                if (debrisList[i] != null && debrisList[i].gameObject != null)
                {
                    targetsToDestroy.Add(debrisList[i].gameObject);
                }
            }

            string prefabBaseName = boss.ProjectilePrefab != null ? boss.ProjectilePrefab.name : string.Empty;
            MonoBehaviour[] allBehaviours = Object.FindObjectsByType<MonoBehaviour>();
            for (int i = 0; i < allBehaviours.Length; i++)
            {
                MonoBehaviour mb = allBehaviours[i];
                if (mb == null || mb.gameObject == null) continue;

                GameObject go = mb.gameObject;
                if (IsProtectedEntity(go, boss)) continue;

                string typeLower = mb.GetType().Name.ToLowerInvariant();
                string goName = go.name;
                string goLower = goName.ToLowerInvariant();

                bool isProjectile = !string.IsNullOrEmpty(prefabBaseName) && goName.StartsWith(prefabBaseName);
                bool isHazardKeyword = goLower.Contains("projectile") ||
                                       goLower.Contains("harpoon") ||
                                       goLower.Contains("hook") ||
                                       goLower.Contains("勾爪") ||
                                       goLower.Contains("saw") ||
                                       goLower.Contains("圓鋸") ||
                                       goLower.Contains("debris") ||
                                       goLower.Contains("障礙") ||
                                       goLower.Contains("bag") ||
                                       goLower.Contains("corpse") ||
                                       goLower.Contains("屍袋") ||
                                       typeLower.Contains("hook") ||
                                       typeLower.Contains("harpoon") ||
                                       typeLower.Contains("oc_bag");

                if (isProjectile || isHazardKeyword)
                {
                    targetsToDestroy.Add(go);
                }
            }

            string[] hazardTags = { "EnemyProjectile", "Hazard", "BossProjectile" };
            for (int t = 0; t < hazardTags.Length; t++)
            {
                try
                {
                    GameObject[] tagged = GameObject.FindGameObjectsWithTag(hazardTags[t]);
                    for (int i = 0; i < tagged.Length; i++)
                    {
                        if (tagged[i] != null && !IsProtectedEntity(tagged[i], boss))
                        {
                            targetsToDestroy.Add(tagged[i]);
                        }
                    }
                }
                catch (UnityException)
                {
                    // 專案未定義該 Tag 時安全略過
                }
            }

            foreach (GameObject obj in targetsToDestroy)
            {
                if (obj != null && !IsProtectedEntity(obj, boss))
                {
                    Object.Destroy(obj);
                    clearedCount++;
                }
            }

            return clearedCount;
        }

        private static void StopAllActiveMXAndTimeline(BossController boss)
        {
            MX_Duck2[] duck2List = Object.FindObjectsByType<MX_Duck2>();
            for (int i = 0; i < duck2List.Length; i++)
            {
                if (duck2List[i] != null)
                {
                    duck2List[i].StopAllCoroutines();
                    duck2List[i].StopDuck2();
                }
            }

            MX_Duck[] duckList = Object.FindObjectsByType<MX_Duck>();
            for (int i = 0; i < duckList.Length; i++)
            {
                if (duckList[i] != null)
                {
                    duckList[i].StopAllCoroutines();
                    duckList[i].StopDuckGame();
                }
            }

            MX_Overcharge[] overchargeList = Object.FindObjectsByType<MX_Overcharge>();
            for (int i = 0; i < overchargeList.Length; i++)
            {
                if (overchargeList[i] != null)
                {
                    overchargeList[i].StopAllCoroutines();
                    overchargeList[i].StopSequence();
                }
            }

            MX_BecomeMaterial[] materialList = Object.FindObjectsByType<MX_BecomeMaterial>();
            for (int i = 0; i < materialList.Length; i++)
            {
                if (materialList[i] != null)
                {
                    materialList[i].StopAllCoroutines();
                    materialList[i].StopBecomeMaterial();
                }
            }

            MX_WholesaleCorpse[] wholesaleList = Object.FindObjectsByType<MX_WholesaleCorpse>();
            for (int i = 0; i < wholesaleList.Length; i++)
            {
                if (wholesaleList[i] != null)
                {
                    wholesaleList[i].StopAllCoroutines();
                    wholesaleList[i].StopWholesaleSettlement();
                }
            }

            MX_WorkshopCorpseDisposal[] disposalList = Object.FindObjectsByType<MX_WorkshopCorpseDisposal>();
            for (int i = 0; i < disposalList.Length; i++)
            {
                if (disposalList[i] != null)
                {
                    disposalList[i].StopAllCoroutines();
                    disposalList[i].StopCorpseDisposal();
                }
            }

            MX_Workshop[] workshopList = Object.FindObjectsByType<MX_Workshop>();
            for (int i = 0; i < workshopList.Length; i++)
            {
                if (workshopList[i] != null)
                {
                    workshopList[i].StopAllCoroutines();
                    workshopList[i].StopFullPowerWorkshop();
                }
            }

            BossBerserkTimeline timeline = Object.FindAnyObjectByType<BossBerserkTimeline>();
            if (timeline != null && timeline.IsBerserkActive)
            {
                timeline.StopAllCoroutines();
                timeline.StopBerserkTimeline(snapBossToArenaEnd: false);
            }

            if (boss != null)
            {
                boss.StopAllCoroutines();
            }
        }

        private static bool IsProtectedEntity(GameObject go, BossController boss)
        {
            if (go == null) return true;
            if (boss != null && (go == boss.gameObject || go.transform.IsChildOf(boss.transform))) return true;
            if (go.GetComponentInParent<PlayerController>() != null) return true;
            if (go.GetComponentInParent<PartnerController>() != null) return true;

            string lower = go.name.ToLowerInvariant();
            string tag = string.Empty;
            try { tag = go.tag.ToLowerInvariant(); } catch { tag = string.Empty; }

            if (lower.Contains("minion") || lower.Contains("mob") || lower.Contains("小怪") ||
                tag.Contains("minion") || tag.Contains("mob"))
            {
                return true;
            }

            return false;
        }
    }

    public class BossBreakdownState : BossState
    {
        private readonly float duration;
        private readonly float shockwaveRadius;
        private readonly float shockwavePushDistance;
        private float timer;
        private bool finishedNormally;

        public BossBreakdownState(
            BossController boss,
            float durationSec = 5f,
            float radius = 3f,
            float pushDistance = 4f)
            : base(boss, BossStateType.BreakdownPBR)
        {
            duration = Mathf.Max(0.1f, durationSec);
            shockwaveRadius = Mathf.Max(0f, radius);
            shockwavePushDistance = Mathf.Max(0f, pushDistance);
        }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            finishedNormally = false;
            Cue("kneel_start");

            int cleared = BossArenaCleanupUtility.ClearArenaHazards(boss);
            Debug.Log($"<color=yellow>[Boss 爆條] 跪下 {duration:F1} 秒！已清除 {cleared} 個危險物件（不造成傷害、韌性不累積、保留小怪）</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (timer >= duration)
            {
                finishedNormally = true;
                boss.CompleteBreakdownAndResumeNextSkill(shockwaveRadius, shockwavePushDistance);
            }
        }

        public override void Exit()
        {
            base.Exit();
            if (!finishedNormally)
            {
                boss.ClearBreakdownStateFlag();
            }
        }
    }

    public class BossPhaseTransitionState : BossState
    {
        private readonly float duration;
        private float timer;
        private bool roarTriggered;
        private bool arenaCleared;

        public BossPhaseTransitionState(BossController boss, float transitionDuration = 2.5f)
            : base(boss, BossStateType.PhaseTransition)
        {
            duration = Mathf.Max(0.1f, transitionDuration);
        }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            roarTriggered = false;
            arenaCleared = false;
            Cue("roar", 0f, 2.5f / duration);

            boss.SetTransitionInvulnerable(true);
            TriggerRoar();
            ClearArenaHazards();
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (timer >= duration)
            {
                boss.CompletePhaseTransition();
                boss.StateMachine.ChangeState(boss.IdleState);
            }
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetTransitionInvulnerable(false);
        }

        private void TriggerRoar()
        {
            if (roarTriggered) return;
            roarTriggered = true;
            Debug.Log($"<color=yellow>[Boss 轉場] {boss.name} 發出怒吼！進入 {duration:F1} 秒無敵與清場階段</color>");
        }

        private void ClearArenaHazards()
        {
            if (arenaCleared) return;
            arenaCleared = true;

            int clearedHazards = BossArenaCleanupUtility.ClearArenaHazards(boss);
            int clearedMinions = BossArenaCleanupUtility.ClearArenaMinions("PhaseTransitionCleanup");
            Debug.Log($"<color=cyan>[Boss 轉場] 清場完成，共清除 {clearedHazards} 個場上投射物／危險物件與 {clearedMinions} 隻小怪</color>");
        }
    }
}