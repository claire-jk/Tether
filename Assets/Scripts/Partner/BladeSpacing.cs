using UnityEngine;

/// <summary>諾拉的站位計算：讓鐮刀刀片（不是握柄）落在目標身上。只處理水平方向。</summary>
public static class BladeSpacing
{
    /// <summary>諾拉在目標的哪一側：1 右側、-1 左側。完全重疊時站在面向的反方向，不必轉身。</summary>
    public static float SideOf(float selfX, float targetX, bool facingRight)
    {
        float dx = selfX - targetX;
        if (Mathf.Abs(dx) > 0.05f) return dx > 0f ? 1f : -1f;
        return facingRight ? -1f : 1f;
    }

    // 牆邊多留的空間：舉刀期間目標還會靠近，沒有餘裕就會被擠在牆上
    private const float WallRoom = 0.8f;

    /// <summary>應該站在哪一側。留在目前這一側；那一側太靠牆時改到另一側。</summary>
    public static float ChooseSide(float targetX, float side, float reach, float minX, float maxX)
    {
        float x = targetX + side * (reach + WallRoom);
        if (x >= minX && x <= maxX) return side;
        float other = targetX - side * reach;
        return other >= minX && other <= maxX ? -side : side;
    }

    /// <summary>站在指定一側時的 x，不會超出場地。</summary>
    public static float StandX(float targetX, float side, float reach, float minX, float maxX) =>
        Mathf.Clamp(targetX + side * reach, minX, maxX);

    /// <summary>朝目標位置移動的水平速度；快到時自動減速，不會衝過頭。</summary>
    public static float VelocityTo(float from, float to, float maxSpeed, float stepTime)
    {
        return Mathf.Clamp((to - from) / Mathf.Max(0.001f, stepTime), -maxSpeed, maxSpeed);
    }
}
