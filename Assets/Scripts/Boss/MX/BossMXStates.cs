using System.Collections;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class BossMXOverchargeState : BossState
    {
        private readonly MX_Overcharge skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXOverchargeState(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_Overcharge>()
                ?? boss.GetComponentInChildren<MX_Overcharge>()
                ?? Object.FindAnyObjectByType<MX_Overcharge>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXOverchargeState] 找不到 MX_Overcharge 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("overcharge_start");
            skill.StartOverchargeSequence();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsSequenceRunning)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopSequence();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_Overcharge");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    public class BossMXDuckState : BossState
    {
        private readonly MX_Duck skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXDuckState(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_Duck>()
                ?? boss.GetComponentInChildren<MX_Duck>()
                ?? Object.FindAnyObjectByType<MX_Duck>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXDuckState] 找不到 MX_Duck 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("operate");
            skill.StartDuckGame();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsRunning)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopDuckGame();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_Duck");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    public class BossMXDuck2State : BossState
    {
        private readonly MX_Duck2 skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXDuck2State(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_Duck2>()
                ?? boss.GetComponentInChildren<MX_Duck2>()
                ?? Object.FindAnyObjectByType<MX_Duck2>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXDuck2State] 找不到 MX_Duck2 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("operate");
            skill.StartDuck2();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsDuck2Active)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopDuck2();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_Duck2");
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_Duck");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    public class BossMXBecomeMaterialState : BossState
    {
        private readonly MX_BecomeMaterial skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXBecomeMaterialState(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_BecomeMaterial>()
                ?? boss.GetComponentInChildren<MX_BecomeMaterial>()
                ?? Object.FindAnyObjectByType<MX_BecomeMaterial>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXBecomeMaterialState] 找不到 MX_BecomeMaterial 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("operate");
            skill.StartBecomeMaterial();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsActive)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopBecomeMaterial();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_BecomeMaterial");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    public class BossMXWholesaleCorpseState : BossState
    {
        private readonly MX_WholesaleCorpse skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXWholesaleCorpseState(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_WholesaleCorpse>()
                ?? boss.GetComponentInChildren<MX_WholesaleCorpse>()
                ?? Object.FindAnyObjectByType<MX_WholesaleCorpse>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXWholesaleCorpseState] 找不到 MX_WholesaleCorpse 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("operate");
            skill.StartWholesaleSettlement();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsSettling)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopWholesaleSettlement();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_WholesaleCorpse");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    public class BossMXWorkshopState : BossState
    {
        private readonly MX_Workshop skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXWorkshopState(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_Workshop>()
                ?? boss.GetComponentInChildren<MX_Workshop>()
                ?? Object.FindAnyObjectByType<MX_Workshop>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXWorkshopState] 找不到 MX_Workshop 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("operate");
            skill.StartFullPowerWorkshop();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsFullPowerActive)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopFullPowerWorkshop();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_Workshop");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    public class BossMXWorkshopCorpseDisposalState : BossState
    {
        private readonly MX_WorkshopCorpseDisposal skill;
        private bool wasRunning;
        private bool completedReported;

        public BossMXWorkshopCorpseDisposalState(BossController boss) : base(boss, BossStateType.Attack)
        {
            skill = boss.GetComponent<MX_WorkshopCorpseDisposal>()
                ?? boss.GetComponentInChildren<MX_WorkshopCorpseDisposal>()
                ?? Object.FindAnyObjectByType<MX_WorkshopCorpseDisposal>();
        }

        public override void Enter()
        {
            base.Enter();
            completedReported = false;
            wasRunning = false;

            if (skill == null)
            {
                Debug.LogWarning("[BossMXWorkshopCorpseDisposalState] 找不到 MX_WorkshopCorpseDisposal 組件，直接完成狀態。");
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                return;
            }

            Cue("operate");
            skill.StartCorpseDisposal();
            wasRunning = true;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (completedReported || skill == null) return;

            if (wasRunning && !skill.IsDisposing)
            {
                wasRunning = false;
                completedReported = true;
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            if (skill != null)
            {
                skill.StopCorpseDisposal();
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_WorkshopCorpseDisposal");
                MXSkillCleanupHelper.CleanupSpawnedObjects(skill, "MX_Workshop");
            }
            wasRunning = false;
            base.Exit();
        }
    }

    internal static class MXSkillCleanupHelper
    {
        private static bool IsPreservedMinion(GameObject go)
        {
            if (go == null) return false;
            if (go.GetComponent<MinionController>() != null || go.GetComponentInParent<MinionController>() != null)
            {
                return true;
            }
            string lowerName = go.name.ToLowerInvariant();
            return lowerName.Contains("minion") || go.name.Contains("小怪");
        }

        /// <summary>老卡爾、佩妮洛普、諾拉本身與底下的所有子物件（外觀、碰撞框）一律不清除。</summary>
        private static bool IsPartOfCharacter(object item)
        {
            GameObject go = item as GameObject;
            if (go == null && item is Component comp && comp != null) go = comp.gameObject;
            if (go == null) return false;
            return go.GetComponentInParent<BossController>(true) != null
                || go.GetComponentInParent<PlayerController>(true) != null
                || go.GetComponentInParent<PartnerController>(true) != null;
        }

        public static void CleanupSpawnedObjects(Component source, string tagPrefix)
        {
            if (source == null) return;

            FieldInfo[] fields = source.GetType().GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            for (int i = 0; i < fields.Length; i++)
            {
                // Inspector 指定的欄位（老卡爾、落點錨點、機台）是場景物件，不是招式生成的
                if (fields[i].IsPublic || fields[i].IsDefined(typeof(SerializeField), true)) continue;

                object val = fields[i].GetValue(source);
                // Transform 也是 IEnumerable，列舉出來的是子物件；不排除的話會把老卡爾的外觀與碰撞框刪掉
                if (val is Transform) continue;
                if (val is IEnumerable enumerable && !(val is string))
                {
                    foreach (object item in enumerable)
                    {
                        if (IsPartOfCharacter(item)) continue;
                        if (item is GameObject go && go != null && !IsPreservedMinion(go))
                        {
                            Object.Destroy(go);
                        }
                        else if (item is Component comp && comp != null && comp.gameObject != source.gameObject && !IsPreservedMinion(comp.gameObject))
                        {
                            Object.Destroy(comp.gameObject);
                        }
                    }
                }
            }

            GameObject[] allObjects = Object.FindObjectsByType<GameObject>();
            for (int i = 0; i < allObjects.Length; i++)
            {
                GameObject go = allObjects[i];
                if (go == null || go == source.gameObject || IsPreservedMinion(go) || IsPartOfCharacter(go)) continue;
                if (go.name.Contains(tagPrefix) && (go.name.Contains("(Clone)") || go.name.Contains("Spawn") || go.name.Contains("Prop") || go.name.Contains("Corpse") || go.name.Contains("Debris") || go.name.Contains("Bag")))
                {
                    Object.Destroy(go);
                }
            }
        }
    }
}