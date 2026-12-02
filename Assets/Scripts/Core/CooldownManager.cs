using System.Collections.Generic;
using UnityEngine;

public class CooldownManager : MonoBehaviour
{
    public static CooldownManager Instance { get; private set; }

    private readonly Dictionary<string, float> remainingCooldowns = new Dictionary<string, float>();
    private readonly List<string> keysBuffer = new List<string>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Update()
    {
        // 暫停期間停止計時
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (remainingCooldowns.Count == 0) return;

        keysBuffer.Clear();
        keysBuffer.AddRange(remainingCooldowns.Keys);

        for (int i = 0; i < keysBuffer.Count; i++)
        {
            string key = keysBuffer[i];
            float nextVal = remainingCooldowns[key] - Time.deltaTime;
            if (nextVal <= 0f)
            {
                remainingCooldowns.Remove(key);
            }
            else
            {
                remainingCooldowns[key] = nextVal;
            }
        }
    }

    public void StartCooldown(string key, float duration)
    {
        if (string.IsNullOrEmpty(key) || duration <= 0f) return;
        remainingCooldowns[key] = duration;
        Debug.Log($"<color=cyan>[Cooldown] 啟動冷卻 Key={key}，時長={duration:F2}s</color>");
    }

    public bool IsOnCooldown(string key)
    {
        return remainingCooldowns.TryGetValue(key, out float val) && val > 0f;
    }

    public float GetRemainingCooldown(string key)
    {
        return remainingCooldowns.TryGetValue(key, out float val) ? Mathf.Max(0f, val) : 0f;
    }

    /// <summary>
    /// 回休息點時重置所有冷卻
    /// </summary>
    public void ResetAllCooldowns()
    {
        remainingCooldowns.Clear();
    }
}