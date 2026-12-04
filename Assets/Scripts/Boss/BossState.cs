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

        // 進入狀態
        public virtual void Enter() { }

        // 每幀更新
        public virtual void LogicUpdate() { }

        // 物理更新 (FixedUpdate)
        public virtual void PhysicsUpdate() { }

        // 離開狀態
        public virtual void Exit() { }
    }

    internal static class BossArenaCleanupUtility
    {
        public static int ClearArenaHazards(BossController boss)
        {
            if (boss == null) return 0;

            int clearedCount = 0;
            HashSet<GameObject> targetsToDestroy = new HashSet<GameObject>();

            if (boss.ProjectilePrefab != null)
            {
                string prefabBaseName = boss.ProjectilePrefab.name;
                MonoBehaviour[] allBehaviours = Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
                for (int i = 0; i < allBehaviours.Length; i++)
                {
                    MonoBehaviour mb = allBehaviours[i];
                    if (mb == null) continue;
                    string goName = mb.gameObject.name;
                    if (goName.StartsWith(prefabBaseName) ||
                        goName.ToLowerInvariant().Contains("projectile") ||
                        goName.ToLowerInvariant().Contains("harpoon"))
                    {
                        targetsToDestroy.Add(mb.gameObject);
                    }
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
                        if (tagged[i] != null)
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
                if (obj != null && obj != boss.gameObject && !obj.transform.IsChildOf(boss.transform))
                {
                    Object.Destroy(obj);
                    clearedCount++;
                }
            }

            return clearedCount;
        }
    }

    /// <summary>
    /// 爆條／破防狀態：清除危險物件、跪下 5 秒、韌性為 0 不累積、結束時起身震退並從下一招繼續
    /// </summary>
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

            int cleared = BossArenaCleanupUtility.ClearArenaHazards(boss);
            Debug.Log($"<color=yellow>[Boss 爆條] 跪下 {duration:F1} 秒！已清除 {cleared} 個危險物件（不造成傷害、韌性不累積）</color>");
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

    /// <summary>
    /// 一階段轉二階段轉場狀態：2.5 秒無敵、怒吼、清場
    /// </summary>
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

            int clearedCount = BossArenaCleanupUtility.ClearArenaHazards(boss);
            Debug.Log($"<color=cyan>[Boss 轉場] 清場完成，共清除 {clearedCount} 個場上投射物／危險物件</color>");
        }
    }
}