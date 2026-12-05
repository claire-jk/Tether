using UnityEngine;

namespace Tether.Boss
{
    public interface IBossStaggerable
    {
        void ApplyStagger(float duration);
    }

    public interface IPostureProvider
    {
        float CurrentPosture { get; }
    }

    public interface IExplodable
    {
        void Explode();
    }

    public interface ISawInitializable
    {
        void Initialize(Vector2 direction, OC_Saw.SawLaneBand laneBand, GameObject owner);
    }

    public interface ISweepDebrisInitializable
    {
        void Initialize(Vector2 direction, GameObject bossOwner);
    }
}