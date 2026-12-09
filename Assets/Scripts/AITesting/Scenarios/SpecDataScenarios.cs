#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using Tether.Boss;
using Tether.Player;
using UnityEngine;

namespace Tether.AITesting.Scenarios
{
    // ════════════════════════════════════════════════════════════
    // 規格數值稽核：逐一比對各規格書「數值需求」表與場景實際載入的數值。
    // 讀的是「場景中元件的序列化值」與 ScriptableObject，因此能抓到 Inspector 覆寫造成的偏差。
    // ════════════════════════════════════════════════════════════

    internal static class DataCheck
    {
        public const float Eps = 0.001f;

        public static void Field(AITestContext ctx, object obj, string field, float expected, string label, string unit = "")
        {
            if (obj == null)
            {
                ctx.Check(label, false, $"{AITestContext.F(expected)}{unit}", "元件不存在");
                return;
            }
            ctx.CheckFieldApprox(obj, field, expected, Eps, label, unit);
        }

        public static void Movement(AITestContext ctx, object owner, string field, float max, float acc, float dec, float turn, string label)
        {
            if (!AITestContext.TryGetField(owner, field, out MovementData data))
            {
                ctx.Check(label, false, $"{max}/{acc}/{dec}/{turn}", $"找不到欄位 {field}");
                return;
            }
            float aMax = AITestContext.GetField(data, "maxSpeed", -1f);
            float aAcc = AITestContext.GetField(data, "acceleration", -1f);
            float aDec = AITestContext.GetField(data, "deceleration", -1f);
            float aTurn = AITestContext.GetField(data, "turnAcceleration", -1f);
            bool ok = Mathf.Approximately(aMax, max) && Mathf.Approximately(aAcc, acc)
                      && Mathf.Approximately(aDec, dec) && Mathf.Approximately(aTurn, turn);
            ctx.Check(label, ok, $"{max}／{acc}／{dec}／{turn}", $"{aMax}／{aAcc}／{aDec}／{aTurn}");
        }
    }

    public class Data00_InputSettings : AITestScenario
    {
        public override string Id => "DATA-00";
        public override string Title => "00 總覽 0.4 輸入參數";
        public override string SpecRef => "00 總覽 0.4 輸入與行動優先級";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            if (!ctx.Require(ctx.InputBuffer != null, "場景沒有 CombatInputBuffer")) yield break;
            ctx.CheckApprox("預輸入時間", 0.15f, ctx.InputBuffer.PreInputDuration, DataCheck.Eps, "s");
            ctx.CheckApprox("冷卻中指令保留時間", 0.15f, ctx.InputBuffer.CooldownBufferDuration, DataCheck.Eps, "s");

            // 同幀優先級：跳躍、滑步／衝刺 ＞ E ＞ R、右鍵、左鍵 ＞ Q
            int jump = CombatInputBuffer.GetCommandPriority(CombatCommandType.Jump);
            int dash = CombatInputBuffer.GetCommandPriority(CombatCommandType.Dash);
            int e = CombatInputBuffer.GetCommandPriority(CombatCommandType.SwitchE);
            int r = CombatInputBuffer.GetCommandPriority(CombatCommandType.FormationR);
            int rmb = CombatInputBuffer.GetCommandPriority(CombatCommandType.RightClick);
            int lmb = CombatInputBuffer.GetCommandPriority(CombatCommandType.LeftClick);
            int q = CombatInputBuffer.GetCommandPriority(CombatCommandType.HealQ);
            ctx.Check("同幀優先級：跳躍＝滑步", jump == dash, "相同", $"跳躍 {jump}、滑步 {dash}");
            ctx.Check("同幀優先級：跳躍/滑步 ＞ E", jump > e && dash > e, "跳躍、滑步高於 E", $"跳躍 {jump}、滑步 {dash}、E {e}");
            ctx.Check("同幀優先級：E ＞ R/右鍵/左鍵", e > r && e > rmb && e > lmb, "E 高於 R、右鍵、左鍵", $"E {e}、R {r}、右 {rmb}、左 {lmb}");
            ctx.Check("同幀優先級：R＝右鍵＝左鍵", r == rmb && rmb == lmb, "相同", $"R {r}、右 {rmb}、左 {lmb}");
            ctx.Check("同幀優先級：R/右鍵/左鍵 ＞ Q", lmb > q && rmb > q && r > q, "高於 Q", $"左 {lmb}、Q {q}");

            // 只有滑步、衝刺、E 在冷卻中會保留
            ctx.Check("冷卻中保留：滑步／衝刺", CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.Dash), "保留", CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.Dash) ? "保留" : "不保留");
            ctx.Check("冷卻中保留：E", CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.SwitchE), "保留", CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.SwitchE) ? "保留" : "不保留");
            ctx.Check("冷卻中保留：右鍵功能彈不保留", !CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.RightClick), "不保留", CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.RightClick) ? "保留" : "不保留");
            ctx.Check("冷卻中保留：R 陣勢彈不保留", !CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.FormationR), "不保留", CombatInputBuffer.CanRetainDuringCooldown(CombatCommandType.FormationR) ? "保留" : "不保留");

            // 按鍵表：防禦模式沒有右鍵、R
            ctx.Check("防禦模式不接受右鍵", !CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.RightClick, GameControlState.Recalled), "不可用", "可用");
            ctx.Check("防禦模式不接受 R", !CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.FormationR, GameControlState.Recalled), "不可用", "可用");
            ctx.Check("防禦模式未解鎖上挑/下壓時不接受左鍵",
                !CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.LeftClick, GameControlState.Recalled, false), "不可用", "可用");
            ctx.Check("攻擊模式接受左鍵、右鍵、R、E、Q、跳躍、滑步",
                CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.LeftClick, GameControlState.Deployed)
                && CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.RightClick, GameControlState.Deployed)
                && CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.FormationR, GameControlState.Deployed)
                && CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.SwitchE, GameControlState.Deployed)
                && CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.HealQ, GameControlState.Deployed)
                && CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.Jump, GameControlState.Deployed)
                && CombatInputBuffer.IsCommandAvailableInMode(CombatCommandType.Dash, GameControlState.Deployed),
                "全部可用", "有指令不可用");
            yield break;
        }
    }

    public class Data01_CombatBasics : AITestScenario
    {
        public override string Id => "DATA-01";
        public override string Title => "01 戰鬥基礎規則數值";
        public override string SpecRef => "01 戰鬥基礎規則 1.1～1.4 數值需求";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            DataCheck.Field(ctx, ctx.Player, "damageInvincibleDuration", 1f, "1.1 受擊無敵時間", "s");
            DataCheck.Field(ctx, ctx.Player, "defaultHitStunDuration", 0.2f, "1.1 受擊硬直時間", "s");
            ctx.CheckApprox("1.2 削韌比（PoiseRatioSettings）", 1.875f, PoiseRatioSettings.CurrentRatio, DataCheck.Eps);
            ctx.CheckApprox("1.2 削韌換算：1875 傷害 → 1000 韌性", 1000f, PoiseRatioSettings.CalculatePoise(1875f), 0.01f);
            if (ctx.Health != null)
            {
                ctx.CheckApprox("1.3 最大血量", 100f, ctx.Health.MaxHealth, DataCheck.Eps);
                ctx.CheckEqual("1.3 回復次數上限", 3, ctx.Health.MaxHealCharges);
                DataCheck.Field(ctx, ctx.Health, "healPercentOfMax", 0.4f, "1.3 回復量（最大血量比例）");
            }
            DataCheck.Field(ctx, ctx.Player, "healDuration", 2f, "1.3 回復讀條時間", "s");

            StatusEffectDefinition mourning = new StatusEffectDefinition();
            ctx.CheckApprox("1.4 tick 間隔（報喪彈預設定義）", 1f, mourning.TickInterval, DataCheck.Eps, "s");
            ctx.CheckApprox("3.4 報喪彈持續時間", 25f, mourning.Duration, DataCheck.Eps, "s");
            ctx.CheckEqual("3.4 報喪彈層數上限", 5, mourning.MaxStacks);
            ctx.CheckApprox("3.4 報喪彈每層每秒傷害", 20f, mourning.DamagePerStackPerTick, DataCheck.Eps);
            ctx.CheckEqual("1.4 報喪彈疊加規則：疊層並刷新", StatusStackRule.StackAndRefresh, mourning.StackRule);
            yield break;
        }
    }

    public class Data02_Switch : AITestScenario
    {
        public override string Id => "DATA-02";
        public override string Title => "02 模式切換數值";
        public override string SpecRef => "02 模式切換 2.1、2.3 數值需求";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            DataCheck.Field(ctx, ctx.Switch, "deployFlySpeed", 25f, "2.1 夥伴球速度", "u/s");
            DataCheck.Field(ctx, ctx.Switch, "deployFlyDuration", 0.5f, "2.1 夥伴球飛行時間", "s");
            DataCheck.Field(ctx, ctx.Partner, "deployAttackStartDelay", 0.5f, "2.1 展開後攻擊延遲", "s");
            DataCheck.Field(ctx, ctx.Switch, "switchCooldown", 1.5f, "2.3 切換冷卻", "s");
            DataCheck.Field(ctx, ctx.Switch, "switchStunDuration", 0.1f, "2.3 切換硬直", "s");
            DataCheck.Field(ctx, ctx.Partner, "terrainCheckRadiusMultiplier", 0.5f, "2.1 夥伴球地形判定倍率（同 3.2）");
            yield break;
        }
    }

    public class Data03_Penelope : AITestScenario
    {
        public override string Id => "DATA-03";
        public override string Title => "03 佩妮洛普數值與彈藥配置表";
        public override string SpecRef => "03 佩妮洛普 3.1～3.5 數值需求、NB_／AB_／FB_ 配置表";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            // 3.1 移動
            DataCheck.Movement(ctx, ctx.Player, "playerGroundMove", 5f, 60f, 80f, 120f, "3.1 地面 最高速度／加速／減速／轉向");
            DataCheck.Movement(ctx, ctx.Player, "playerAirMove", 5f, 30f, 10f, 60f, "3.1 空中 最高速度／加速／減速／轉向");
            DataCheck.Field(ctx, ctx.Player, "screenHeightJumpRatio", 0.2f, "3.1 跳躍高度（畫面高比例）");
            DataCheck.Field(ctx, ctx.Player, "coyoteTime", 0.1f, "3.1 土狼時間", "s");
            DataCheck.Field(ctx, ctx.Player, "jumpBufferTime", 0.15f, "3.1 跳躍緩衝", "s");
            DataCheck.Field(ctx, ctx.Player, "slideDistance", 3.2f, "3.1 滑步距離", "u");
            DataCheck.Field(ctx, ctx.Player, "dashCooldown", 0.8f, "3.1 滑步冷卻", "s");
            DataCheck.Field(ctx, ctx.Player, "comboStepDistance", 0.5f, "3.1 連段位移距離", "u");

            // 3.3 普攻彈基準
            DataCheck.Field(ctx, ctx.Shooting, "shotInterval", 0.3f, "3.3 射擊間隔基準", "s");
            DataCheck.Field(ctx, ctx.Shooting, "comboCooldownDuration", 0.7f, "3.3 連段冷卻基準", "s");
            DataCheck.Field(ctx, ctx.Shooting, "comboRetentionDuration", 0.5f, "3.3 連段保留時間", "s");
            DataCheck.Field(ctx, ctx.Shooting, "homingTurnSpeedDegPerSec", 360f, "3.2 追蹤轉向速度", "°/s");

            // 3.2 子彈判定（讀普攻彈 Prefab）
            GameObject bulletPrefab = AITestContext.GetField<GameObject>(ctx.Shooting, "projectileBulletPrefab");
            Bullet b = bulletPrefab != null ? bulletPrefab.GetComponent<Bullet>() : null;
            if (b != null)
            {
                DataCheck.Field(ctx, b, "speed", 15f, "3.2 子彈速度", "u/s");
                DataCheck.Field(ctx, b, "lifeTime", 3f, "3.2 子彈存活時間", "s");
                ctx.CheckApprox("3.2 子彈本體半徑（含 bulletSize 縮放）", 0.2f, b.GetEffectiveBaseRadius(), DataCheck.Eps, "u");
                DataCheck.Field(ctx, b, "enemyHitRadiusMultiplier", 1.5f, "3.2 敵人判定倍率");
                DataCheck.Field(ctx, b, "terrainHitRadiusMultiplier", 0.5f, "3.2 地形判定倍率");
            }
            else
            {
                ctx.Check("3.2 普攻彈 Prefab 掛有 Bullet", false, "有", "無");
            }

            // NB_ 普攻彈表
            CheckNB(ctx, "NB_Normal", 25, 35, 1f, 3, 1f);
            CheckNB(ctx, "NB_Heavy", 81, 89, -1f, 1, 1.5f);
            CheckNB(ctx, "NB_Light", 10, 14, 2f, 8, 0.5f);

            // AB_ 功能彈表（冷卻、效果參數）
            CheckAB(ctx, "AB_Tranq", FunctionalBulletType.Suppression, 30f, 170f);
            CheckAB(ctx, "AB_Mark", FunctionalBulletType.Mark, 15f, 10f);
            CheckAB(ctx, "AB_Combo", FunctionalBulletType.Pursuit, 20f, -1f);
            CheckAB(ctx, "AB_Target", FunctionalBulletType.Homing, 15f, 5f);
            CheckAB(ctx, "AB_Wither", FunctionalBulletType.Mourning, 15f, -1f);
            CheckAB(ctx, "AB_Break", FunctionalBulletType.Explosive, 20f, -1f);
            DataCheck.Field(ctx, ctx.Shooting, "markDamageBonus", 5f, "3.4 標記彈加傷");

            // 未裝備對應配置時的後備冷卻（場景 Inspector 的 functionalBulletCooldowns）
            if (ctx.Shooting != null)
            {
                CheckFallbackCooldown(ctx, FunctionalBulletType.Suppression, 30f);
                CheckFallbackCooldown(ctx, FunctionalBulletType.Mark, 15f);
                CheckFallbackCooldown(ctx, FunctionalBulletType.Pursuit, 20f);
                CheckFallbackCooldown(ctx, FunctionalBulletType.Homing, 15f);
                CheckFallbackCooldown(ctx, FunctionalBulletType.Mourning, 15f);
                CheckFallbackCooldown(ctx, FunctionalBulletType.Explosive, 20f);
            }

            // FB_ 陣勢彈表
            CheckFB(ctx, "FB_Normal", FormationEffectType.FB_Normal, 5f, 10f, 10f);
            CheckFB(ctx, "FB_Haste", FormationEffectType.FB_Haste, 2.5f, 10f, 30f);
            CheckFB(ctx, "FB_Heal", FormationEffectType.FB_Heal, 2.5f, 10f, 60f);
            WeaponConfig fbNormal = AITestContext.FindWeapon("FB_Normal");
            if (fbNormal != null) ctx.CheckApprox("FB_Normal 每秒傷害", 15f, fbNormal.formationDamagePerSec, DataCheck.Eps);
            WeaponConfig fbHaste = AITestContext.FindWeapon("FB_Haste");
            if (fbHaste != null) ctx.CheckApprox("FB_Haste 射擊間隔／連段冷卻除數", 1.2f, fbHaste.formationHasteMultiplier, DataCheck.Eps);
            WeaponConfig fbHeal = AITestContext.FindWeapon("FB_Heal");
            if (fbHeal != null) ctx.CheckApprox("FB_Heal 每秒回復（最大血量比例）", 0.02f, fbHeal.formationHealPercentPerSec, DataCheck.Eps);
            yield break;
        }

        private static void CheckNB(AITestContext ctx, string id, int min, int max, float fireRate, int combo, float comboCd)
        {
            WeaponConfig w = AITestContext.FindWeapon(id);
            if (w == null)
            {
                ctx.Check($"{id} 配置存在", false, "存在", "找不到");
                return;
            }
            ctx.Check($"{id} 傷害區間", w.minDamage == min && w.maxDamage == max, $"{min}～{max}", $"{w.minDamage}～{w.maxDamage}");
            if (fireRate > 0f) ctx.CheckApprox($"{id} 射速倍率", fireRate, w.fireRateMultiplier, DataCheck.Eps);
            ctx.CheckEqual($"{id} 連段數", combo, w.comboHits);
            ctx.CheckApprox($"{id} 連段冷卻倍率", comboCd, w.comboCooldownMultiplier, DataCheck.Eps);
        }

        private static void CheckAB(AITestContext ctx, string id, FunctionalBulletType type, float cd, float param)
        {
            WeaponConfig w = AITestContext.FindWeapon(id);
            if (w == null)
            {
                ctx.Check($"{id} 配置存在", false, "存在", "找不到");
                return;
            }
            ctx.CheckEqual($"{id} 效果類型", type, w.functionalBulletType);
            ctx.CheckApprox($"{id} 冷卻", cd, w.functionalCooldown, DataCheck.Eps, "s");
            if (param > 0f) ctx.CheckApprox($"{id} 效果參數", param, w.functionalParam, DataCheck.Eps);
        }

        private static void CheckFallbackCooldown(AITestContext ctx, FunctionalBulletType type, float expected)
        {
            // 暫時清空裝備中的 AB 配置，讀取「未裝備對應配置」時實際會使用的冷卻
            WeaponConfig equipped = ctx.Shooting.AbToolConfig;
            AITestContext.TrySetField(ctx.Shooting, "abToolConfig", null);
            float actual = ctx.Shooting.GetFunctionalBulletCooldownDuration(type);
            AITestContext.TrySetField(ctx.Shooting, "abToolConfig", equipped);
            ctx.CheckApprox($"{type} 後備冷卻（未由 AB_ 配置提供時）", expected, actual, DataCheck.Eps, "s");
        }

        private static void CheckFB(AITestContext ctx, string id, FormationEffectType type, float radius, float duration, float cd)
        {
            WeaponConfig w = AITestContext.FindWeapon(id);
            if (w == null)
            {
                ctx.Check($"{id} 配置存在", false, "存在", "找不到");
                return;
            }
            ctx.CheckEqual($"{id} 效果類型", type, w.formationEffectType);
            ctx.CheckApprox($"{id} 半徑", radius, w.formationRadius, DataCheck.Eps, "m");
            ctx.CheckApprox($"{id} 持續時間", duration, w.formationDuration, DataCheck.Eps, "s");
            ctx.CheckApprox($"{id} 冷卻", cd, w.formationCooldown, DataCheck.Eps, "s");
        }
    }

    public class Data04_Nora : AITestScenario
    {
        public override string Id => "DATA-04";
        public override string Title => "04 諾拉數值";
        public override string SpecRef => "04 諾拉 4.1～4.4 數值需求";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            DataCheck.Field(ctx, ctx.Partner, "detectionRadius", 8f, "4.1 搜尋半徑", "u");
            DataCheck.Field(ctx, ctx.Partner, "maxUnreachableTime", 3f, "4.1 無法到達判定時間", "s");
            DataCheck.Field(ctx, ctx.Partner, "baseAttackInterval", 1.3f, "4.2 普攻間隔基準", "s");
            DataCheck.Field(ctx, ctx.Partner, "attackRange", 1.5f, "4.2 攻擊距離", "u");
            DataCheck.Field(ctx, ctx.Partner, "aiMoveSpeed", 5f, "4.2 追蹤移動速度", "u/s");
            DataCheck.Field(ctx, ctx.Partner, "pursuitDashDuration", 0.12f, "4.3 追擊動作時間", "s");
            DataCheck.Field(ctx, ctx.Partner, "pursuitDashSpeed", 25f, "4.3 追擊衝刺速度", "u/s");
            DataCheck.Movement(ctx, ctx.Partner, "partnerMechGroundMove", 12f, 70f, 90f, 140f, "4.4 地面 最高速度／加速／減速／轉向");
            DataCheck.Movement(ctx, ctx.Partner, "partnerMechAirMove", 12f, 35f, 15f, 70f, "4.4 空中 最高速度／加速／減速／轉向");
            yield break;
        }
    }

    public class Data05_MovementSkills : AITestScenario
    {
        public override string Id => "DATA-05";
        public override string Title => "05 移動技能數值";
        public override string SpecRef => "05 移動技能與機制破壞 5.1 數值需求";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            DataCheck.Field(ctx, ctx.Player, "normalDashSpeed", 16f, "5.1 衝刺速度", "u/s");
            DataCheck.Field(ctx, ctx.Player, "dashDuration", 0.2f, "5.1 衝刺時間（＝3.1 滑步時間）", "s");
            DataCheck.Field(ctx, ctx.Player, "dashCooldown", 0.8f, "5.1 衝刺冷卻", "s");
            DataCheck.Field(ctx, ctx.Player, "chargeThreshold", 0.4f, "5.1 蓄力門檻", "s");
            DataCheck.Field(ctx, ctx.Player, "chargeDashSpeed", 24f, "5.1 蓄力衝刺速度", "u/s");
            DataCheck.Field(ctx, ctx.Player, "chargeDashDuration", 0.35f, "5.1 蓄力衝刺時間", "s");
            DataCheck.Field(ctx, ctx.Player, "dashImpactDamage", 5f, "5.1 移動技能傷害");
            DataCheck.Field(ctx, ctx.Player, "dashImpactPoiseDamage", 0f, "1.2 移動技能不削韌");
            yield break;
        }
    }

    public class Data06_Loadout : AITestScenario
    {
        public override string Id => "DATA-06";
        public override string Title => "06 配置系統：預設裝備與追憶配置表";
        public override string SpecRef => "06 配置系統 6.1、6.2 數值需求與 NM_ 配置表";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            LoadoutConfig loadout = ctx.Player != null ? ctx.Player.ActiveLoadout : null;
            if (loadout != null)
            {
                ctx.CheckEqual("6.1 預設普攻彈", "NB_Normal", loadout.nbTool != null ? loadout.nbTool.weaponId : "無");
                ctx.CheckEqual("6.1 預設功能彈", "AB_Tranq", loadout.abTool != null ? loadout.abTool.weaponId : "無");
                ctx.CheckEqual("6.1 預設陣勢彈", "FB_Normal", loadout.fbTool != null ? loadout.fbTool.weaponId : "無");
                RemembranceConfig rem = loadout.GetEquippedRemembrance();
                ctx.CheckEqual("6.2 預設追憶", "NM_Normal", rem != null ? rem.remembranceId : "無");
            }
            else
            {
                ctx.Check("PlayerController 有 ActiveLoadout", false, "有", "無");
            }

            // 實際生效的諾拉追憶（Partner 讀到的）需與玩家配置一致
            if (ctx.Partner != null)
            {
                RemembranceConfig active = ctx.Partner.ActiveRemembrance;
                ctx.CheckEqual("6.2 諾拉實際套用的追憶與配置一致", "NM_Normal", active != null ? active.remembranceId : "無");
            }

            CheckNM(ctx, "NM_Normal", RemembranceRecallEffectType.None, 0.2f, 76, 84, 147, 163, 1f, 0f, 0f);
            CheckNM(ctx, "NM_Attack", RemembranceRecallEffectType.FireChunks, 0f, 36, 44, 164, 176, 0.5f, 60f, 10f);
            CheckNM(ctx, "NM_Parry", RemembranceRecallEffectType.Parry, 0.2f, 36, 44, 195, 203, 1f, 0f, 0f);

            RemembranceConfig attack = AITestContext.FindRemembrance("NM_Attack");
            if (attack != null) ctx.CheckEqual("6.2 屍塊數量", 5, attack.chunkCount);
            RemembranceConfig parry = AITestContext.FindRemembrance("NM_Parry");
            if (parry != null) ctx.CheckApprox("6.2 格擋判定時間", 0.3f, parry.parryWindow, DataCheck.Eps, "s");
            yield break;
        }

        private static void CheckNM(AITestContext ctx, string id, RemembranceRecallEffectType effect, float invuln,
            int atkMin, int atkMax, int purMin, int purMax, float intervalMult, float chunkDmg, float innerCd)
        {
            RemembranceConfig r = AITestContext.FindRemembrance(id);
            if (r == null)
            {
                ctx.Check($"{id} 配置存在", false, "存在", "找不到");
                return;
            }
            ctx.CheckEqual($"{id} 收回效果", effect, r.recallEffect);
            ctx.CheckApprox($"{id} 收回無敵", invuln, r.recallInvincibleTime, DataCheck.Eps, "s");
            ctx.Check($"{id} 諾拉普攻傷害", r.noraAttackMin == atkMin && r.noraAttackMax == atkMax, $"{atkMin}～{atkMax}", $"{r.noraAttackMin}～{r.noraAttackMax}");
            ctx.Check($"{id} 追擊傷害", r.pursuitMin == purMin && r.pursuitMax == purMax, $"{purMin}～{purMax}", $"{r.pursuitMin}～{r.pursuitMax}");
            ctx.CheckApprox($"{id} 普攻間隔倍率", intervalMult, r.attackIntervalMultiplier, DataCheck.Eps);
            if (effect == RemembranceRecallEffectType.FireChunks)
            {
                ctx.CheckApprox($"{id} 每塊屍塊傷害", chunkDmg, r.recallEffectParam, DataCheck.Eps);
                ctx.CheckApprox($"{id} 收回效果內部冷卻", innerCd, r.recallEffectCooldown, DataCheck.Eps, "s");
            }
        }
    }

    public class DataB1_OldCarl : AITestScenario
    {
        public override string Id => "DATA-B1";
        public override string Title => "B1 縫合者老卡爾基本數值";
        public override string SpecRef => "Boss 規格書 01 B1.1、B1.2、B1.5、B1.7、B1.8";
        public override AITestStage Stage => AITestStage.DataOnly;

        public override IEnumerator Run(AITestContext ctx)
        {
            BossController boss = ctx.Boss;
            if (!ctx.Require(boss != null, "場景沒有 BossController")) yield break;
            ctx.CheckApprox("B1.1 最大血量", 15000f, boss.MaxHealth, DataCheck.Eps);
            DataCheck.Field(ctx, boss, "phase1HealthLock", 7500f, "B1.1 階段轉換血量");
            ctx.CheckApprox("B1.1 韌性上限", 1000f, boss.MaxPoise, DataCheck.Eps);
            DataCheck.Field(ctx, boss, "calmPoiseRegenPerSec", 200f, "B1.1 平靜韌性回復速度", "/s");
            DataCheck.Field(ctx, boss, "calmDurationSec", 10f, "B1.2 平靜時間", "s");
            DataCheck.Field(ctx, boss, "breakdownDurationSec", 5f, "B1.2 爆條時間", "s");
            DataCheck.Field(ctx, boss, "phaseTransitionDuration", 2.5f, "B1.2 轉場時間", "s");
            ctx.CheckApprox("B1.5 步行速度", 2f, boss.ChaseMoveSpeed, DataCheck.Eps, "u/s");
            ctx.CheckApprox("B1.5 普攻觸發距離", 2f, boss.SwingTriggerRange, DataCheck.Eps, "u");
            ctx.CheckApprox("B1.7 招式間隔", 1f, boss.AngrySkillIntervalSec, DataCheck.Eps, "s");
            DataCheck.Field(ctx, boss, "breakdownShockwaveRadius", 3f, "B1.8 起身震退半徑", "u");
            DataCheck.Field(ctx, boss, "breakdownShockwavePush", 4f, "B1.8 起身震退距離", "u");

            Camera cam = Camera.main;
            if (cam != null && cam.orthographic)
            {
                ctx.CheckApprox("B1.1 場地高度（鏡頭正交尺寸 ×2）", 10f, cam.orthographicSize * 2f, 0.01f, "u");
            }
            yield break;
        }
    }
}
#endif
