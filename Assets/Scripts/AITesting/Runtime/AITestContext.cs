#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Tether.Boss;
using Tether.Player;
using UnityEngine;

namespace Tether.AITesting
{
    /// <summary>
    /// 測試用例執行時可用的一切：場景物件引用、AI 輸入驅動、沙盒、檢查點與等待工具。
    /// 每個用例都有自己的 Context（場景在用例之間會重新載入）。
    /// </summary>
    public class AITestContext
    {
        public readonly AITestResult Result;
        public readonly AITestScenario Scenario;

        // ── 場景物件 ───────────────────────────────────────
        public PlayerController Player { get; private set; }
        public Rigidbody2D PlayerBody { get; private set; }
        public PlayerShooting Shooting { get; private set; }
        public PartnerController Partner { get; private set; }
        public SwitchManager Switch { get; private set; }
        public HealthSystem Health { get; private set; }
        public BossController Boss { get; private set; }
        public CombatInputBuffer InputBuffer => CombatInputBuffer.Instance;
        public CooldownManager Cooldowns => CooldownManager.Instance;
        public DevToolsGMAndCsvLogger DevTools => DevToolsGMAndCsvLogger.Instance;

        public AIInputDriver Input { get; }
        public AISandbox Sandbox { get; private set; }
        public AIBulletSpawnProbe Bullets { get; private set; }

        public float StartTime { get; private set; }
        public bool IsBlocked => Result.Outcome == AITestOutcome.Blocked;

        public GameControlState Mode => Switch != null ? Switch.currentState : GameControlState.Recalled;

        public AITestContext(AITestScenario scenario, AITestResult result)
        {
            Scenario = scenario;
            Result = result;
            Input = new AIInputDriver(this);
        }

        // ════════════════════════════════════════════════════
        // 初始化
        // ════════════════════════════════════════════════════

        /// <summary>尋找場景中的主要物件。回傳缺少的物件清單（空字串代表齊全）。</summary>
        public string DiscoverSceneObjects()
        {
            Player = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            Shooting = UnityEngine.Object.FindAnyObjectByType<PlayerShooting>();
            Partner = UnityEngine.Object.FindAnyObjectByType<PartnerController>(FindObjectsInactive.Include);
            Switch = UnityEngine.Object.FindAnyObjectByType<SwitchManager>();
            Boss = UnityEngine.Object.FindAnyObjectByType<BossController>(FindObjectsInactive.Include);
            Health = Player != null ? Player.GetComponent<HealthSystem>() : null;
            if (Health == null) Health = UnityEngine.Object.FindAnyObjectByType<HealthSystem>();
            PlayerBody = Player != null ? Player.GetComponent<Rigidbody2D>() : null;

            List<string> missing = new List<string>();
            if (Player == null) missing.Add("PlayerController");
            if (Shooting == null) missing.Add("PlayerShooting");
            if (Partner == null) missing.Add("PartnerController");
            if (Switch == null) missing.Add("SwitchManager");
            if (Health == null) missing.Add("HealthSystem");
            if (CombatInputBuffer.Instance == null) missing.Add("CombatInputBuffer");
            if (CooldownManager.Instance == null) missing.Add("CooldownManager");
            return string.Join(", ", missing);
        }

        internal void MarkStarted()
        {
            StartTime = Time.time;
            Bullets = AIBulletSpawnProbe.Create();
        }

        /// <summary>建立沙盒並把角色移過去（Stage = Sandbox 時由 Runner 呼叫）。</summary>
        internal IEnumerator PrepareSandbox()
        {
            ParkBoss();
            Sandbox = AISandbox.Build(AISandbox.DefaultOrigin);
            Teleport(Sandbox.SpawnPoint);
            Sandbox.TakeOverCamera(Player != null ? Player.transform : null);
            yield return WaitUntil(() => Player != null && Player.IsGrounded, 3f);
            yield return WaitSeconds(0.2f);
        }

        /// <summary>讓 Boss 停機並移到遠處，避免干擾沙盒測試。</summary>
        public void ParkBoss()
        {
            if (Boss == null) return;
            BossBerserkTimeline timeline = Boss.GetComponent<BossBerserkTimeline>();
            if (timeline != null) timeline.enabled = false;
            Rigidbody2D bossRb = Boss.GetComponent<Rigidbody2D>();
            if (bossRb != null)
            {
                bossRb.linearVelocity = Vector2.zero;
                bossRb.simulated = false;
            }
            Boss.transform.position = new Vector3(-5000f, 500f, Boss.transform.position.z);
            Boss.enabled = false;
        }

        // ════════════════════════════════════════════════════
        // 檢查點
        // ════════════════════════════════════════════════════

        public bool Check(string description, bool condition, string expected = "", string actual = "")
        {
            Result.checks.Add(new AITestCheck
            {
                description = description,
                passed = condition,
                expected = expected,
                actual = actual,
                time = Time.time - StartTime
            });
            return condition;
        }

        public bool CheckApprox(string description, float expected, float actual, float tolerance, string unit = "")
        {
            bool ok = Mathf.Abs(expected - actual) <= tolerance;
            return Check(description, ok, $"{F(expected)}{unit} ±{F(tolerance)}", $"{F(actual)}{unit}");
        }

        public bool CheckInRange(string description, float min, float max, float actual, string unit = "")
        {
            bool ok = actual >= min - 0.0001f && actual <= max + 0.0001f;
            return Check(description, ok, $"{F(min)}～{F(max)}{unit}", $"{F(actual)}{unit}");
        }

        public bool CheckEqual<T>(string description, T expected, T actual)
        {
            bool ok = EqualityComparer<T>.Default.Equals(expected, actual);
            return Check(description, ok, Convert.ToString(expected, CultureInfo.InvariantCulture), Convert.ToString(actual, CultureInfo.InvariantCulture));
        }

        public void Note(string message)
        {
            Result.notes.Add($"[{F(Time.time - StartTime)}s] {message}");
        }

        /// <summary>前置條件無法建立：本用例判定為 Blocked（不算失敗，但會列在報告中）。</summary>
        public void Block(string reason)
        {
            if (Result.Outcome == AITestOutcome.Error) return;
            Result.Outcome = AITestOutcome.Blocked;
            Result.reason = reason;
        }

        public bool Require(bool condition, string reasonIfNot)
        {
            if (!condition) Block(reasonIfNot);
            return condition;
        }

        public static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // ════════════════════════════════════════════════════
        // 等待
        // ════════════════════════════════════════════════════

        public IEnumerator WaitSeconds(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        public IEnumerator WaitFrames(int frames)
        {
            for (int i = 0; i < frames; i++) yield return null;
        }

        public IEnumerator WaitFixedFrames(int frames)
        {
            for (int i = 0; i < frames; i++) yield return new WaitForFixedUpdate();
        }

        /// <summary>等到條件成立或逾時。可在 yield 後讀取 <see cref="AIWait.TimedOut"/>。</summary>
        public AIWait WaitUntil(Func<bool> condition, float timeoutSec)
        {
            return new AIWait(condition, timeoutSec);
        }

        /// <summary>每幀取樣，直到經過指定秒數，取樣函式在每一幀被呼叫一次。</summary>
        public IEnumerator Sample(float seconds, Action<float> perFrame)
        {
            float start = Time.time;
            while (Time.time - start < seconds)
            {
                perFrame(Time.time - start);
                yield return null;
            }
        }

        // ════════════════════════════════════════════════════
        // 狀態操作（只用於建立前置條件；判定一律透過真實輸入與真實邏輯）
        // ════════════════════════════════════════════════════

        public void Teleport(Vector2 position)
        {
            if (Player != null)
            {
                Player.transform.position = new Vector3(position.x, position.y, Player.transform.position.z);
                if (PlayerBody != null)
                {
                    PlayerBody.linearVelocity = Vector2.zero;
                    PlayerBody.position = position;
                }
            }
            if (Partner != null)
            {
                Partner.transform.position = new Vector3(position.x - 1f, position.y + 0.5f, Partner.transform.position.z);
                Rigidbody2D prb = Partner.GetComponent<Rigidbody2D>();
                if (prb != null)
                {
                    prb.linearVelocity = Vector2.zero;
                    prb.position = Partner.transform.position;
                }
            }
            Physics2D.SyncTransforms();
        }

        /// <summary>清除所有冷卻（建立前置條件用）。</summary>
        public void ClearAllCooldowns()
        {
            Cooldowns?.ResetAllCooldowns();
        }

        /// <summary>補滿血量與回復次數（休息點規則 1.3）。</summary>
        public void RestoreAtRestPoint()
        {
            if (Health == null) return;
            if (Health.CurrentHealth < Health.MaxHealth) Health.Revive(1f);
            Health.ResetAtRestPoint();
        }

        /// <summary>等待受擊無敵、收回無敵等狀態結束，避免影響下一步。</summary>
        public IEnumerator WaitForPlayerNeutral(float timeout = 3f)
        {
            yield return WaitUntil(() => Player == null || (!Player.IsInvincible && !Player.IsHitStunned && !Player.IsHealing), timeout);
        }

        /// <summary>
        /// 以真實的 E 鍵切換到指定模式，並等到放出流程（飛行、展開）完全結束。
        /// 之後清除切換冷卻，讓用例從乾淨狀態開始。
        /// </summary>
        public IEnumerator EnsureMode(GameControlState target, bool clearCooldownAfter = true)
        {
            if (Switch == null) yield break;
            if (Switch.currentState != target)
            {
                ClearAllCooldowns();
                yield return WaitForPlayerNeutral();
                yield return Input.Tap(KeyCode.E);
                AIWait w = WaitUntil(() => Switch.currentState == target, 1.5f);
                yield return w;
                if (w.TimedOut)
                {
                    Note($"EnsureMode：按 E 後未切換到 {target}（目前 {Switch.currentState}）");
                }
            }

            if (target == GameControlState.Deployed && Partner != null)
            {
                yield return WaitUntil(() => !Partner.IsBallFlying && !Partner.IsExpandingDeploy, 3f);
                yield return WaitSeconds(0.6f);
            }
            else
            {
                yield return WaitSeconds(0.25f);
            }

            if (clearCooldownAfter) ClearAllCooldowns();
        }

        /// <summary>
        /// 對操控角色注入一次敵方攻擊（走 CombatHitUtility.SendHit 的正式路徑）。
        /// 用於驗證受擊、無敵、回復中斷、格擋等規則，不依賴 Boss 招式時機。
        /// </summary>
        public bool HitControlledCharacter(float damage, string attackId = "AI_TEST_HIT", bool canBeParried = true, GameObject attacker = null)
        {
            if (Player == null) return false;
            CombatHitInfo hit = new CombatHitInfo(
                damage: damage,
                poiseDamage: 0f,
                hitStunDuration: 0.2f,
                sourceType: DamageSourceType.EnemyAttack,
                attacker: attacker,
                hitDirection: Vector2.left,
                canBeParried: canBeParried,
                attackId: attackId);
            return CombatHitUtility.SendHit(Player.gameObject, hit);
        }

        /// <summary>在指定位置生成受擊目標（預設 1×2 unit，標記 Enemy）。</summary>
        public AIProbeTarget SpawnTarget(Vector2 position, float hp = 0f, string name = "AI_ProbeTarget", Vector2? size = null)
        {
            GameObject go = new GameObject(name);
            go.transform.position = new Vector3(position.x, position.y, 0f);
            TrySetTag(go, "Enemy");
            BoxCollider2D col = go.AddComponent<BoxCollider2D>();
            col.size = size ?? new Vector2(1f, 2f);
            col.isTrigger = true;
            AISandbox.AddVisual(go, col.size, new Color(1f, 0.35f, 0.35f, 0.85f), 5);
            AIProbeTarget target = go.AddComponent<AIProbeTarget>();
            target.Configure(hp);
            Sandbox?.Track(go);
            return target;
        }

        public static void TrySetTag(GameObject go, string tag)
        {
            try { go.tag = tag; }
            catch (UnityException) { /* Tag 未定義時保持 Untagged */ }
        }

        /// <summary>目前裝備中的普攻彈設定（NB_）。</summary>
        public WeaponConfig EquippedNormalBullet => Shooting != null ? Shooting.NbToolConfig : null;

        /// <summary>
        /// 以休息點規則換裝（走真實的 TrySetToolSlot 流程）。
        /// 若彈藥尚未取得，改用開發版的「隨處換裝／忽略取得」開關建立前置條件，並註記於報告。
        /// </summary>
        public bool EquipAtRestPoint(int slotIndex, WeaponConfig tool)
        {
            if (Player == null || tool == null) return false;
            Player.SetRestPointState(true);
            bool ok = Player.TrySetToolSlot(slotIndex, tool);
            if (!ok)
            {
                Player.SetGmBypassRestPointAndUnlock(true);
                ok = Player.TrySetToolSlot(slotIndex, tool);
                Player.SetGmBypassRestPointAndUnlock(false);
                if (ok) Note($"{tool.weaponId} 尚未取得，以開發版換裝開關建立前置條件");
            }
            Player.SetRestPointState(false);
            return ok;
        }

        public bool EquipRemembranceAtRestPoint(RemembranceConfig rem)
        {
            if (Player == null || rem == null) return false;
            Player.SetRestPointState(true);
            bool ok = Player.TrySetRemembrance(rem);
            if (!ok)
            {
                ok = Player.GmEquipRemembrance(rem);
                if (ok) Note($"追憶 {rem.remembranceId} 尚未取得，以開發版裝備建立前置條件");
            }
            Player.SetRestPointState(false);
            return ok;
        }

        /// <summary>依編碼在專案資源中尋找配置（WeaponConfig / RemembranceConfig）。</summary>
        public static WeaponConfig FindWeapon(string weaponId) => AIConfigLibrary.FindWeapon(weaponId);
        public static RemembranceConfig FindRemembrance(string id) => AIConfigLibrary.FindRemembrance(id);

        // ════════════════════════════════════════════════════
        // 反射工具：讀取 [SerializeField] private 欄位（驗證規格數值用）
        // ════════════════════════════════════════════════════

        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static bool TryGetField<T>(object obj, string fieldName, out T value)
        {
            value = default;
            if (obj == null) return false;
            Type t = obj.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(fieldName, AnyInstance | BindingFlags.DeclaredOnly);
                if (f != null)
                {
                    object raw = f.GetValue(obj);
                    if (raw is T typed)
                    {
                        value = typed;
                        return true;
                    }
                    try
                    {
                        value = (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                }
                PropertyInfo p = t.GetProperty(fieldName, AnyInstance | BindingFlags.DeclaredOnly);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    object raw = p.GetValue(obj);
                    if (raw is T typed)
                    {
                        value = typed;
                        return true;
                    }
                }
                t = t.BaseType;
            }
            return false;
        }

        public static T GetField<T>(object obj, string fieldName, T fallback = default)
        {
            return TryGetField(obj, fieldName, out T v) ? v : fallback;
        }

        public static bool TrySetField(object obj, string fieldName, object value)
        {
            if (obj == null) return false;
            Type t = obj.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(fieldName, AnyInstance | BindingFlags.DeclaredOnly);
                if (f != null)
                {
                    f.SetValue(obj, value);
                    return true;
                }
                t = t.BaseType;
            }
            return false;
        }

        /// <summary>讀取欄位並與規格值比較；欄位不存在時記為失敗並註明。</summary>
        public bool CheckFieldApprox(object obj, string fieldName, float expected, float tolerance, string description, string unit = "")
        {
            if (!TryGetField(obj, fieldName, out float actual))
            {
                return Check(description, false, $"{F(expected)}{unit}", $"找不到欄位 {obj?.GetType().Name}.{fieldName}");
            }
            return CheckApprox(description, expected, actual, tolerance, unit);
        }

        public bool PlayerIsDashing => GetField(Player, "isDashing", false);
        public bool PlayerCanDoubleJump => GetField(Player, "canDoubleJump", false);

        /// <summary>畫面高度（世界單位）。</summary>
        public float ScreenWorldHeight
        {
            get
            {
                Camera cam = Camera.main;
                return cam != null && cam.orthographic ? cam.orthographicSize * 2f : 10f;
            }
        }
    }

    // ════════════════════════════════════════════════════════
    // 等待物件
    // ════════════════════════════════════════════════════════

    /// <summary>可 yield 的條件等待，逾時不會丟例外，而是設定 TimedOut。</summary>
    public class AIWait : IEnumerator
    {
        private readonly Func<bool> condition;
        private readonly float deadline;

        public bool TimedOut { get; private set; }
        public bool Succeeded { get; private set; }
        public float StartedAt { get; }
        public float FinishedAt { get; private set; }
        public float Elapsed => FinishedAt - StartedAt;

        public AIWait(Func<bool> condition, float timeoutSec)
        {
            this.condition = condition;
            StartedAt = Time.time;
            deadline = Time.time + Mathf.Max(0f, timeoutSec);
        }

        public object Current => null;

        public bool MoveNext()
        {
            bool ok;
            try { ok = condition(); }
            catch (MissingReferenceException) { ok = false; }

            if (ok)
            {
                Succeeded = true;
                FinishedAt = Time.time;
                return false;
            }
            if (Time.time >= deadline)
            {
                TimedOut = true;
                FinishedAt = Time.time;
                return false;
            }
            return true;
        }

        public void Reset() { }
    }

    // ════════════════════════════════════════════════════════
    // AI 輸入驅動：所有操作都轉為「按鍵／滑鼠」，經由 TetherInput 進入真實邏輯
    // ════════════════════════════════════════════════════════

    public class AIInputDriver
    {
        private readonly AITestContext ctx;
        private readonly List<string> log = new List<string>();

        public IReadOnlyList<string> Log => log;

        public AIInputDriver(AITestContext ctx)
        {
            this.ctx = ctx;
        }

        private void Record(string action)
        {
            log.Add($"{AITestContext.F(Time.time - ctx.StartTime)}s {action}");
        }

        public void Press(KeyCode key)
        {
            TetherInput.Virtual.Press(key);
            Record($"↓{key}");
        }

        public void Release(KeyCode key)
        {
            TetherInput.Virtual.Release(key);
            Record($"↑{key}");
        }

        public void ReleaseAll()
        {
            TetherInput.Virtual.ReleaseAll();
            Record("↑ALL");
        }

        /// <summary>按下後保持 holdFrames 幀再放開（預設 2 幀，確保 GetKey 系列也能讀到）。</summary>
        public IEnumerator Tap(KeyCode key, int holdFrames = 2)
        {
            Press(key);
            for (int i = 0; i < Mathf.Max(1, holdFrames); i++) yield return null;
            Release(key);
            yield return null;
        }

        /// <summary>同一幀按下多個按鍵（測試 0.4 同幀優先級）。</summary>
        public IEnumerator TapTogether(params KeyCode[] keys)
        {
            foreach (KeyCode k in keys) Press(k);
            yield return null;
            yield return null;
            foreach (KeyCode k in keys) Release(k);
            yield return null;
        }

        public IEnumerator HoldFor(KeyCode key, float seconds)
        {
            Press(key);
            float end = Time.time + seconds;
            yield return null;
            while (Time.time < end) yield return null;
            Release(key);
            yield return null;
        }

        /// <summary>水平移動：dir = -1 左、1 右、0 停止。</summary>
        public void Move(int dir)
        {
            bool left = TetherInput.Virtual.IsHeld(KeyCode.A);
            bool right = TetherInput.Virtual.IsHeld(KeyCode.D);
            if (dir < 0)
            {
                if (right) Release(KeyCode.D);
                if (!left) Press(KeyCode.A);
            }
            else if (dir > 0)
            {
                if (left) Release(KeyCode.A);
                if (!right) Press(KeyCode.D);
            }
            else
            {
                if (left) Release(KeyCode.A);
                if (right) Release(KeyCode.D);
            }
        }

        public IEnumerator MoveFor(int dir, float seconds)
        {
            Move(dir);
            yield return ctx.WaitSeconds(seconds);
            Move(0);
            yield return null;
        }

        /// <summary>Shift + 方向（滑步／衝刺）。</summary>
        public IEnumerator DashTap(int dir)
        {
            KeyCode dirKey = dir < 0 ? KeyCode.A : KeyCode.D;
            Press(dirKey);
            yield return null;
            Press(KeyCode.LeftShift);
            yield return null;
            yield return null;
            Release(KeyCode.LeftShift);
            Release(dirKey);
            yield return null;
        }

        /// <summary>長按 Shift 指定秒數後，在按住方向的情況下放開（蓄力衝刺）。</summary>
        public IEnumerator ChargedDash(int dir, float holdSeconds)
        {
            KeyCode dirKey = dir < 0 ? KeyCode.A : KeyCode.D;
            Press(KeyCode.LeftShift);
            yield return ctx.WaitSeconds(holdSeconds);
            Press(dirKey);
            yield return null;
            Release(KeyCode.LeftShift);
            yield return null;
            yield return null;
            Release(dirKey);
            yield return null;
        }

        public void AimAt(Vector2 worldPos)
        {
            TetherInput.Virtual.SetMouseWorld(worldPos);
        }

        public void AimAt(Transform target)
        {
            TetherInput.Virtual.SetMouseFollow(target);
        }

        public IEnumerator Click(int button = 0)
        {
            yield return Tap(button == 0 ? KeyCode.Mouse0 : KeyCode.Mouse1);
        }

        public void HoldFire() => Press(KeyCode.Mouse0);
        public void ReleaseFire() => Release(KeyCode.Mouse0);
    }

    // ════════════════════════════════════════════════════════
    // 子彈生成探針：記錄每一顆新生成的 Bullet（時間、種類）
    // ════════════════════════════════════════════════════════

    public class AIBulletSpawnProbe : MonoBehaviour
    {
        public struct SpawnRecord
        {
            public float Time;
            public int Frame;
            public string AttackId;
            public Vector2 Position;
            public Bullet Bullet;

            public bool IsNormal => !string.IsNullOrEmpty(AttackId) && AttackId.StartsWith("PLY_NORMAL");
            public bool IsFunctional => !string.IsNullOrEmpty(AttackId) && AttackId.StartsWith("FUNC_");
            public bool IsFormation => string.IsNullOrEmpty(AttackId);

            /// <summary>從攻擊 ID（PLY_NORMAL_{連段計數}_{序號}_{幀}）解析連段計數。</summary>
            public int ComboIndex
            {
                get
                {
                    if (!IsNormal) return -1;
                    string[] parts = AttackId.Split('_');
                    return parts.Length >= 3 && int.TryParse(parts[2], out int c) ? c : -1;
                }
            }
        }

        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly List<SpawnRecord> records = new List<SpawnRecord>();

        public IReadOnlyList<SpawnRecord> Records => records;

        public static AIBulletSpawnProbe Create()
        {
            GameObject go = new GameObject("[AI_BulletSpawnProbe]");
            AIBulletSpawnProbe probe = go.AddComponent<AIBulletSpawnProbe>();
            probe.Scan(); // 既有子彈視為已看過
            probe.records.Clear();
            return probe;
        }

        private void LateUpdate()
        {
            Scan();
        }

        private void Scan()
        {
            Bullet[] all = FindObjectsByType<Bullet>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                Bullet b = all[i];
                if (b == null) continue;
                if (!seen.Add(b.GetInstanceID())) continue;
                records.Add(new SpawnRecord
                {
                    Time = UnityEngine.Time.time,
                    Frame = UnityEngine.Time.frameCount,
                    AttackId = b.AttackId,
                    Position = b.transform.position,
                    Bullet = b
                });
            }
        }

        public void Clear() => records.Clear();

        public List<SpawnRecord> Since(float time, Predicate<SpawnRecord> filter = null)
        {
            List<SpawnRecord> list = new List<SpawnRecord>();
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i].Time >= time && (filter == null || filter(records[i]))) list.Add(records[i]);
            }
            return list;
        }

        public int CountSince(float time, Predicate<SpawnRecord> filter = null) => Since(time, filter).Count;
    }
}
#endif
