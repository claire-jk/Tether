using UnityEngine;

namespace Tether.Boss
{
    [RequireComponent(typeof(OC_SweepDebris))]
    public class BossProjectile : MonoBehaviour
    {
        private OC_SweepDebris sweepDebris;

        public float Damage => sweepDebris != null ? sweepDebris.Damage : 20f;

        private void Awake()
        {
            sweepDebris = GetComponent<OC_SweepDebris>();
        }

        public void Initialize(Vector2 direction, GameObject bossOwner = null)
        {
            if (sweepDebris == null)
            {
                sweepDebris = GetComponent<OC_SweepDebris>();
            }
            sweepDebris?.Initialize(direction, bossOwner);
        }
    }
}