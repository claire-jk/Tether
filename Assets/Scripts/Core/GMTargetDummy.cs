using UnityEngine;

public class GMTargetDummy : MonoBehaviour, IDamageable
{
    public float TotalDamage { get; private set; }
    public int HitCount { get; private set; }
    public float CurrentDps { get; private set; }

    private float firstHitTime = -1f;
    private float lastHitTime = -1f;

    public bool IsAlive => true;

    private void Update()
    {
        if (TotalDamage <= 0f || firstHitTime < 0f)
        {
            CurrentDps = 0f;
            return;
        }

        float elapsed = Mathf.Max(0.1f, Time.time - firstHitTime);
        CurrentDps = TotalDamage / elapsed;
    }

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        RecordDamage(hitInfo.Damage);
    }

    public void TakeDamage(float damage)
    {
        RecordDamage(damage);
    }

    private void RecordDamage(float damage)
    {
        if (damage <= 0f) return;

        if (firstHitTime < 0f)
        {
            firstHitTime = Time.time;
        }

        lastHitTime = Time.time;
        TotalDamage += damage;
        HitCount++;
        CurrentDps = TotalDamage / Mathf.Max(0.1f, Time.time - firstHitTime);

        DevToolsGMAndCsvLogger.Instance?.LogInput($"Dummy Hit -{damage:F1} (Total:{TotalDamage:F1}, DPS:{CurrentDps:F1})");
    }

    public void ResetStats()
    {
        TotalDamage = 0f;
        HitCount = 0;
        CurrentDps = 0f;
        firstHitTime = -1f;
        lastHitTime = -1f;
    }
}